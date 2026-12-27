using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CrpInspector;

internal sealed partial class CiRPer : Form
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Application.Run(new CiRPer { Icon = icon });
    }

    private readonly DataGridView grid = new();
    private readonly RichTextBox header = Readout();
    private readonly RichTextBox details = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, EnableAutoDragDrop = false,
        BackColor = Surface, ForeColor = Primary, BorderStyle = BorderStyle.None,
        ScrollBars = RichTextBoxScrollBars.Vertical, WordWrap = true
    };
    private readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 158,
        FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Primary, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly TextBox search = new() { Width = 190, MaxLength = 256, AccessibleName = "Search",
        BorderStyle = BorderStyle.FixedSingle, BackColor = Surface, ForeColor = Primary };
    private readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, UseMnemonic = false };
    private readonly Label counter = new() { AutoSize = true, ForeColor = Secondary, Margin = new Padding(6, 3, 0, 0) };
    private readonly Button open = ActionButton("Open CRP", ReaderBlue);
    private readonly Button export = ActionButton("Export Selected to ZIP", ReaderBlue);
    private readonly Button expand = ActionButton("Expand All", Headings);
    private readonly ExportOption obj = new() { Text = "ADD OBJ" };
    private readonly ExportOption json = new() { Text = "ADD MATERIAL INFO (JSON)" };
    private readonly ExportOption maps = new() { Text = "ADD PNG TEXTURES" };
    private readonly ExportOption constant = new() { Round = true, Checked = true, Text = "Z = 1" };
    private readonly ExportOption calculated = new() { Round = true, Text = "Z = f(X,Y)" };
    private readonly ComboBox materialChoice = new() { Dock = DockStyle.Top, Visible = false,
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Canvas,
        ForeColor = Primary, AccessibleName = "Select material" };
    private readonly Button technical = ActionButton("Technical details", Headings);
    private Resource expandedDetails;
    private bool compactLinks;
    private readonly HashSet<string> uncheckedFiles = new();
    private readonly HashSet<Resource> dismissed = new();
    private readonly HashSet<int> markedDds = new();
    private TexturePreview viewer;
    private Resource pending;
    private int imageIndex;
    private readonly Button zipTab = ActionButton("ZIP Contents   (0)", Surface);
    private Package.ZipPlan plan;
    private readonly Button file = ActionButton("File preview", Surface);
    private readonly TableLayoutPanel start = new() { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 1, BackColor = Surface };
    private readonly Button detailTab = ActionButton("Details", Surface);
    private readonly ZipContents zip = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel preview = new() { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };
    private readonly PictureBox picture = new() { Dock = DockStyle.Top, Height = 216, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly FlowLayoutPanel tools = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
    private readonly HashSet<Resource> selected = new(), manual = new(), excluded = new();
    private readonly HashSet<int> expandable = new(), expanded = new();
    private List<Resource> matches = new(), shown = new();
    private Package package;
    private readonly Panel sample = new() { Dock = DockStyle.Top, Visible = false, AccessibleName = "Resource preview" };
    private Bitmap thumbnail;
    private Resource picked, wanted;
    private bool busy, listing, decoding;

    private void View(Control page)
    {
        details.Parent.Visible = page == details;
        zip.Visible = page == zip;
        preview.Visible = page == preview;
        detailTab.ForeColor = page == details ? ZipAccent : ZipMuted;
        zipTab.ForeColor = page == zip ? ZipAccent : ZipMuted;
        if (page == zip) ShowPlan();
        if (page == details) Describe();
        if (page != preview) { picture.Image?.Dispose(); picture.Image = null; }
        ShowImage(page == details ? picked : null);
    }

    private void ShowImage(Resource row)
    {
        var image = row?.Layer == "record" && row.Type == 3 ? package?.TextureImage(row) : row;
        if (image?.Layer != "file" || image.Kind is not ("DDS" or "PNG" or "JPEG") ||
            package?.ImageSuffix(image) == null) image = null;
        if (wanted == image) return;
        wanted = image;
        sample.Visible = false;
        thumbnail?.Dispose();
        thumbnail = null;
        if (image != null) DecodePreview();
    }

    // One decoder for both windows. Keep only the latest request for each.
    private async void DecodePreview()
    {
        if (decoding) return;
        decoding = true;
        try
        {
            while (pending != null || (wanted != null && thumbnail == null))
            {
                var window = pending == null ? null : viewer;
                var request = pending ?? wanted;
                var source = package;
                Bitmap result = null;
                try { result = await Task.Run(() => source.PreviewImage(request, window != null)); }
                catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException or
                    System.IO.IOException or System.IO.InvalidDataException or NotSupportedException or
                    ExternalException or OverflowException or OutOfMemoryException) { }
                if (IsDisposed || Disposing || source != package ||
                    (window != null ? window != viewer || request != pending : request != wanted))
                {
                    result?.Dispose();
                    if (IsDisposed || Disposing) return;
                    continue;
                }
                if (window != null)
                {
                    pending = null;
                    window.Display(result);
                }
                else
                {
                    thumbnail = result;
                    sample.Visible = thumbnail != null;
                    if (result == null) wanted = null;
                }
                if (result == null) Message("Preview unavailable for this format, size or image data.");
            }
        }
        finally { decoding = false; }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    private void OpenTexture()
    {
        if (thumbnail == null || busy) return;
        if (viewer == null)
        {
            // The main form is system-aware. Use physical pixels only for the viewer.
            int build = Environment.OSVersion.Version.Build;
            IntPtr previous = build < 14393 ? IntPtr.Zero :
                SetThreadDpiAwarenessContext(new IntPtr(build >= 15063 ? -4 : -3));
            try
            {
                viewer = new TexturePreview(Icon, (Size)thumbnail.Tag, NavigateTexture);
                viewer.Disposed += (_, _) => { viewer = null; pending = null; };
                viewer.Show();
            }
            finally
            {
                if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
            }
        }
        if (viewer.WindowState == FormWindowState.Minimized) viewer.WindowState = FormWindowState.Normal;
        viewer.Activate();
        RequestTexture(wanted);
    }

    private void RequestTexture(Resource row)
    {
        if (pending == row || (viewer.HasImage && package.Rows[imageIndex] == row)) return;
        imageIndex = package.Rows.IndexOf(row);
        pending = row;
        viewer.BeginImage();
        DecodePreview();
    }

    private void NavigateTexture(int step)
    {
        var rows = package.Rows;
        for (int i = imageIndex + step; i >= 0 && i < rows.Count; i += step)
            if (rows[i].Layer == "file" && rows[i].Kind is ("DDS" or "PNG" or "JPEG") &&
                package.ImageSuffix(rows[i]) != null)
            {
                RequestTexture(rows[i]);
                break;
            }
    }

    private void Message(string value, bool error = false)
    {
        status.Tag = null;
        status.ForeColor = error ? Warning : Secondary;
        status.Text = Clean(value);
    }

    private string DefaultZipName => package == null ? "" : System.IO.Path.ChangeExtension(package.FileName, ".zip");

    private void UpdateCount()
    {
        tools.Enabled = package != null && !busy;
        open.Enabled = grid.Enabled = start.Enabled = !busy;
        file.Enabled = obj.Enabled = json.Enabled = maps.Enabled = package != null && !busy;
        constant.Enabled = calculated.Enabled = maps.Enabled && maps.Checked;
        materialChoice.Enabled = zip.Enabled = !busy;
        export.Enabled = plan?.Count > 0 && !busy;
        int hidden = selected.Count == 0 ? 0 : selected.Count - shown.Count(selected.Contains);
        counter.Text = $"Results  {matches.Count:N0}     Inputs  {selected.Count:N0}" +
            (hidden == 0 ? "" : $"  ({hidden:N0} hidden)") +
            $"\nMaterials  {selected.Count(r => r.Type == 2)}     DDS  {selected.Count(r => r.Kind == "DDS" && r.Layer == "file")}";
        grid.Invalidate();
    }

    private void Replan(Resource added = null)
    {
        if (package == null) return;
        var previous = plan;
        plan = new Package.ZipPlan(package, selected, manual, excluded, obj.Checked, json.Checked,
            maps.Checked, constant.Checked, calculated.Checked, previous, materialChoice.SelectedIndex - 1, uncheckedFiles);
        if (previous?.Choices != plan.Choices)
        {
            materialChoice.Items.Clear();
            if (plan.Choices != null)
            {
                materialChoice.Items.Add("Select material");
                foreach (var b in plan.Choices)
                    materialChoice.Items.Add(Clean(
                        $"#{b.Material.Index} · {b.Property} · Mesh {b.Mesh?.Index.ToString() ?? "—"} {b.Role} · " +
                        $"Slot {b.Slot?.ToString() ?? "—"} · {b.Material.Value("shader")} · {package.DisplayName(b.Material)}"));
                materialChoice.SelectedIndex = plan.Choice + 1;
            }
        }
        materialChoice.Visible = plan.Choices != null;
        UpdateOutputs(added: added);
    }

    private void UpdateOutputs(string path = null, Resource original = null, Resource added = null)
    {
        bool oneFile = path != null;
        bool png = oneFile && original == null && path.EndsWith(".png", StringComparison.Ordinal);
        if (!oneFile || original?.Kind == "DDS")
        {
            markedDds.Clear();
            foreach (var row in plan.Saved.Keys)
                if (row.Layer == "file" && row.Kind == "DDS" && row.Index is int id) markedDds.Add(id);
            if (oneFile) grid.Invalidate();
        }
        zipTab.Text = $"ZIP Contents   ({plan.Count:N0})";
        if (!oneFile || png)
        {
            if (plan.Gaps.Count == 0)
            {
                if (status.Tag != null) Message("");
            }
            else
            {
                var gap = added == null ? default : plan.Gaps.FirstOrDefault(g => g.Value.Contains(added));
                string notice = "Incomplete texture set";
                if (gap.Value != null)
                {
                    string name = Clean(package.DisplayName(added));
                    if (name.Length > 32) name = name.Substring(0, 32) + "…";
                    string map = gap.Key.Map;
                    if (gap.Key.Dds == null) map = map.Substring(map.LastIndexOf('_'), 2) + " · " + map;
                    else map += $" (DDS #{gap.Key.Dds.Index})";
                    notice = $"#{added.Index} {name} · Missing {map}";
                }
                Message(notice + " · See ZIP Contents.");
                status.Tag = true;
                status.ForeColor = Attention;
            }
        }
        ShowPlan(oneFile && !png);
        if (oneFile) export.Enabled = plan.Count > 0;
        else UpdateCount();
    }

    private void ShowPlan(bool oneFile = false) =>
        zip.ShowPlan(plan, package, zip.Visible && !oneFile ? DefaultZipName : "", oneFile);

    private void ToggleOutput(string key, string path, Resource original)
    {
        plan.ToggleOutput(uncheckedFiles, key, path, original);
        UpdateOutputs(path, original);
    }

    private async Task LoadFile()
    {
        using var dialog = new OpenFileDialog { Filter = "Cities: Skylines (*.crp)|*.crp",
            CheckFileExists = true, RestoreDirectory = true, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await LoadFile(dialog.FileName);
    }

    private async Task LoadFile(string path)
    {
        if (busy) return;
        busy = true;
        UpdateCount();
        Message("Reading the index and data, checking hashes…");
        try
        {
            Package next;
            try { next = await Task.Run(() => Package.Open(path)); }
            catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or
                UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or
                OverflowException or System.Security.SecurityException)
            {
                Message("Could not open CRP. " + e.Message, true);
                return;
            }
            viewer?.Close();
            expandedDetails = null;
            materialChoice.Items.Clear();
            materialChoice.Visible = false;
            ShowImage(picked = null);
            grid.RowCount = 0;
            package = null;
            matches.Clear();
            shown.Clear();
            expanded.Clear();
            ClearSelection();
            plan = null;
            ShowPlan();
            zipTab.Text = "ZIP Contents   (0)";
            View(details);
            start.Visible = false;
            tools.Visible = true;
            obj.Checked = json.Checked = maps.Checked = false;
            constant.Checked = true;
            calculated.Checked = false;
            search.Clear();
            filter.SelectedItem = "All";
            package = next;
            int images = 0, issues = 0, findings = 0, calls = 0, partial = 0, operations = 0;
            foreach (var row in next.Rows)
            {
                if (row.PE == null) continue;
                images++;
                if (HasIssue(row)) issues++;
                if (row.PE.Code is CodeInspection code)
                {
                    if (code.Calls > 0) findings++;
                    calls += code.Calls;
                    operations |= code.Operations;
                    if (code.Incomplete) partial++;
                }
                else if (row.PE.Kind != "NATIVE_PE") partial++;
            }
            string warnings = string.Join("   ", next.Warnings.Select(Clean));
            bool invalid = next.Records.Any(r => r.Error != null);
            bool review = issues != 0 || next.Rows.Any(r => r.PE == null && HasIssue(r) &&
                (r.Value("review") != "Container interior not inspected" || !ConfirmedMetadata(r.Value("structure"))));
            string summary = images == 0 ? "No PE detected in inspected data." :
                $"PE images: {images}   ·   Images needing review: {issues}\n" +
                $".NET assemblies with findings: {findings}   ·   Matching call sites: {calls}   ·   Incomplete IL analyses (incl. unresolved CLI): {partial}";
            if (operations != 0) summary += "\nOperations found · " + CodeInspection.Describe(operations);
            string guidance = review ? "See Needs review." : "";
            if (review) summary += " " + guidance;
            string prefix = $"{Clean(next.FileName)}   ·   CRAP v{next.Version}   ·   {next.Size:N0} B   ·   Data at {next.DataStart}   ·   MD5 {next.Matched}/{next.Records.Count}\n" +
                $"Package  {Clean(next.Name)}   ·   Version {next.PackageVersion}   ·   Main asset  {Clean(next.Main)}\n" +
                "SHA-256  " + next.Sha256 + "\n";
            header.Text = summary + "\n" + prefix + warnings;
            header.SelectAll();
            header.SelectionFont = Font;
            header.SelectionColor = Primary;
            header.Select(0, summary.Length);
            header.SelectionColor = invalid || findings != 0 ? Warning :
                review || warnings.Length > 0 ? Attention : Primary;
            if (warnings.Length > 0)
            {
                header.Select(prefix.Length + summary.Length + 1, warnings.Length);
                header.SelectionColor = invalid ? Warning : Attention;
            }
            header.Select(0, 0);
            header.ScrollToCaret();
            ShowRows();
            if (warnings.Length > 0 || findings != 0 || partial != 0)
            {
                Message((findings == 0 && partial == 0 ? "" :
                    $"IL findings in {findings} assemblies · Incomplete IL analyses (incl. unresolved CLI): {partial}. ") +
                    guidance + " " + warnings);
                status.ForeColor = invalid ? Warning : Attention;
            }
            else Message("ZIP includes hidden selections. Deselect All clears all selections.");
        }
        finally { busy = false; UpdateCount(); }
    }

    private async Task SaveZip()
    {
        if (busy || plan == null || plan.Count == 0) return;
        using var dialog = new SaveFileDialog { DefaultExt = "zip", Filter = "ZIP archive (*.zip)|*.zip",
            FileName = DefaultZipName, RestoreDirectory = true, OverwritePrompt = false, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.FileName;
        var snapshot = plan;
        var source = package;
        busy = true;
        UpdateCount();
        Message("Checking the source and writing the ZIP archive…");
        try
        {
            var result = await Task.Run(() => source.Export(path, snapshot));
            int written = snapshot.Count - result.Skipped;
            Message($"ZIP written: {written} of {snapshot.Count} entries. Generated: {result.Generated}. " +
                $"Skipped conversions: {result.Skipped}.  {path}", result.Skipped > 0);
        }
        catch (Exception e)
        {
            Message("ZIP not completed. " + e.Message + " An empty or partial file may remain. Choose a new filename.", true);
        }
        finally { busy = false; UpdateCount(); }
    }
}
