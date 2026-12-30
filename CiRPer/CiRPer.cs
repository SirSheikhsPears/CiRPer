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
        ScrollBars = RichTextBoxScrollBars.Both
    };
    private readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 158, Cursor = Cursors.Hand,
        FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Primary, DrawMode = DrawMode.OwnerDrawFixed };
    private readonly TextBox search = new() { Width = 190, MaxLength = 256, AccessibleName = "Search",
        BorderStyle = BorderStyle.FixedSingle, BackColor = Surface, ForeColor = Primary };
    private readonly Label status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
        AutoEllipsis = true, UseMnemonic = false };
    private readonly Label counter = new() { AutoSize = true, ForeColor = Secondary, Margin = new Padding(6, 3, 0, 0) };
    private readonly FolderView folder;
    private readonly Button back = ActionButton("‹ Folder", Headings);
    private readonly Button saveBin = ActionButton("Export sample as BIN", Attention);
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
        ForeColor = Primary, Cursor = Cursors.Hand, AccessibleName = "Select material" };
    private Resource detailOwner;
    private readonly HashSet<string> uncheckedFiles = new();
    private readonly HashSet<Resource> dismissed = new();
    private readonly HashSet<Resource> markedDds = new(), markedPng = new(), visibleImages = new();
    private string[] gallery;
    private string pendingOutput;
    private int outputIndex;
    private bool terrainFrame;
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
        else saveBin.Visible = false;
        if (page != preview) { picture.Image?.Dispose(); picture.Image = null; }
        ShowImage(page == details ? picked : null);
    }

    private void ShowImage(Resource row)
    {
        if (row?.Protected == true) row = null;
        var image = row?.Layer == "record" && (row.Type == 3 || row.Value("root") == "ColossalFramework.UI.UITextureAtlas") ? package?.TextureImage(row) :
            row?.Type is (100 or 101) && row.Name == package?.Main ? package?.Snapshot() : row;
        if (image?.Layer != "terrain" && (image?.Layer != "file" || image.Kind is not ("DDS" or "PNG" or "JPEG") ||
            package?.ImageSuffix(image) == null)) image = null;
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
            while (pendingOutput != null || pending != null || (wanted != null && thumbnail == null))
            {
                string output = pendingOutput;
                var snapshot = plan;
                var window = pending == null && output == null ? null : viewer;
                var request = pending ?? wanted;
                var source = package;
                Bitmap result = null;
                var png = output == null && request.Layer == "terrain" ? source.world.Files[request.Name] : null;
                try { result = await Task.Run(() => output == null ? source.PreviewImage(request, window != null, png) :
                    source.PreviewOutput(snapshot, output)); }
                catch (Exception e) when (Package.ImageError(e) || e is OutOfMemoryException) { }
                if (IsDisposed || Disposing || source != package ||
                    (output != null ? window != viewer || output != pendingOutput || snapshot != plan :
                    window != null ? window != viewer || request != pending : request != wanted))
                {
                    result?.Dispose();
                    if (IsDisposed || Disposing) return;
                    continue;
                }
                if (output != null)
                {
                    pendingOutput = null;
                    bool terrain = output.StartsWith(Package.WorldPath, StringComparison.Ordinal);
                    window.Display(result, output, outputIndex > 0, outputIndex + 1 < gallery.Length,
                        terrain && terrainFrame);
                    if (result != null) terrainFrame = terrain;
                }
                else if (window != null)
                {
                    pending = null;
                    window.Display(result, Clean(source.DisplayName(request)), AdjacentTexture(-1) != null,
                        AdjacentTexture(1) != null);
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

    private void MoveOutput(int step)
    {
        if (outputIndex + step < 0 || outputIndex + step >= gallery.Length) return;
        outputIndex += step;
        pendingOutput = gallery[outputIndex];
        viewer.BeginImage();
        DecodePreview();
    }

    private void OpenTexture(string[] outputs = null, int index = 0)
    {
        if (busy || outputs == null && thumbnail == null) return;
        if (outputs == null && wanted.Layer == "terrain") { PreviewWorld(wanted.Name); return; }
        if (gallery != null || outputs != null) viewer?.Close();
        gallery = outputs;
        terrainFrame = false;
        outputIndex = index;
        if (viewer == null)
        {
            // The main form is system-aware. Use physical pixels only for the viewer.
            int build = Environment.OSVersion.Version.Build;
            IntPtr previous = build < 14393 ? IntPtr.Zero :
                SetThreadDpiAwarenessContext(new IntPtr(build >= 15063 ? -4 : -3));
            try
            {
                viewer = new TexturePreview(Icon, gallery == null ? (Size)thumbnail.Tag : new Size(1, 1),
                    step => { if (gallery != null) MoveOutput(step); else RequestTexture(AdjacentTexture(step)); });
                viewer.Disposed += (_, _) => { viewer = null; pending = null; gallery = null; pendingOutput = null; };
                viewer.Show();
            }
            finally
            {
                if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
            }
        }
        if (viewer.WindowState == FormWindowState.Minimized) viewer.WindowState = FormWindowState.Normal;
        viewer.Activate();
        if (gallery != null) MoveOutput(0);
        else RequestTexture(wanted);
    }

    private void RequestTexture(Resource row)
    {
        if (row == null || pending == row || (viewer.HasImage && package.Rows[imageIndex] == row)) return;
        imageIndex = package.Rows.IndexOf(row);
        pending = row;
        viewer.BeginImage();
        DecodePreview();
    }

    private Resource AdjacentTexture(int step)
    {
        var rows = package.Rows;
        for (int i = imageIndex + step; i >= 0 && i < rows.Count; i += step)
            if (rows[i].Layer == "file" && rows[i].Kind is ("DDS" or "PNG" or "JPEG") &&
                package.ImageSuffix(rows[i]) != null)
                return rows[i];
        return null;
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
        folder.Enabled = back.Enabled = saveBin.Enabled = !busy;
        tools.Enabled = package != null && !busy;
        open.Enabled = grid.Enabled = start.Enabled = !busy;
        file.Enabled = obj.Enabled = json.Enabled = maps.Enabled = package != null && !busy;
        constant.Enabled = calculated.Enabled = maps.Enabled && maps.Checked;
        materialChoice.Enabled = zip.Enabled = !folder.Visible && !busy;
        export.Enabled = plan?.Count > 0 && !busy;
        int hidden = selected.Count == 0 ? 0 : selected.Count - shown.Count(selected.Contains);
        int terrain = package?.world?.Included.Count(UsesLayer) ?? 0;
        if (terrain > 0) terrain -= shown.Count(r => r.Layer == "terrain" && UsesLayer(r.Name));
        counter.Text = $"Results  {matches.Count:N0}     Inputs  {selected.Count:N0}" +
            (hidden == 0 ? "" : $"  ({hidden:N0} hidden)") +
            (terrain > 0 ? $"  ({terrain} terrain PNG hidden)" : "") +
            $"\nMaterials  {selected.Count(r => r.Type == 2)}     DDS  {selected.Count(r => r.Kind == "DDS" && r.Layer == "file")}";
        grid.Invalidate();
    }

    private void Replan(Resource added = null, int? choice = null, string focus = null)
    {
        if (package == null) return;
        var previous = plan;
        plan = new Package.ZipPlan(package, selected, manual, excluded, obj.Checked, json.Checked,
            maps.Checked, constant.Checked, calculated.Checked, previous, choice, uncheckedFiles);
        if (previous?.Choices != plan.Choices)
        {
            materialChoice.Items.Clear();
            if (plan.Choices != null)
            {
                materialChoice.Items.Add("Select material");
                foreach (var b in plan.Choices)
                    materialChoice.Items.Add((plan.Decisions.TryGetValue(b.Image, out var saved) && saved.Equals(b) ? "✓ " : "") +
                        (b.Material == null ? $"Image #{b.Image.Index} · Full image" : Clean(
                        $"Image #{b.Image.Index} · #{b.Material.Index} · {b.Property} · Mesh {b.Mesh?.Index.ToString() ?? "—"} {b.Role} · " +
                        $"Slot {b.Slot?.ToString() ?? "—"} · {b.Material.Value("shader")} · {package.DisplayName(b.Material)}")));
                materialChoice.SelectedIndex = plan.Choice + 1;
            }
        }
        materialChoice.Visible = plan.Choices != null;
        UpdateOutputs(added: added, focus: focus);
    }

    private void MarkOutputs()
    {
        markedDds.Clear();
        markedPng.Clear();
        if (plan == null) return;
        Resource At(Resource file) => visibleImages.Contains(file) ? file : RecordOf(file) ?? file;
        foreach (var item in plan.Saved)
            if (item.Value.EndsWith(".dds", StringComparison.Ordinal)) markedDds.Add(At(item.Key));
            else if (item.Value.EndsWith(".png", StringComparison.Ordinal)) markedPng.Add(At(item.Key));
        foreach (var map in plan.Maps)
            if (!plan.Omitted.Contains(map.Name)) markedPng.Add(At(map.Image));
    }

    private void UpdateOutputs(string path = null, Resource original = null, Resource added = null, string focus = null)
    {
        if (gallery != null) viewer?.Close();
        bool oneFile = path != null;
        bool png = oneFile && path.EndsWith(".png", StringComparison.Ordinal);
        if (!oneFile || png || original?.Kind == "DDS") MarkOutputs();
        zipTab.Text = $"ZIP Contents   ({plan.Count:N0})";
        if (!oneFile || png)
        {
            if (plan.Conflicts?.Count > 0)
            {
                Message("Conflicting PNG choices. Resolve the merged files in ZIP Contents before saving.", true);
                status.Tag = true;
            }
            else if (plan.Gaps.Count == 0)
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
        if (oneFile && (png || original?.Kind == "DDS")) grid.Invalidate();
        ShowPlan(oneFile && !png);
        if (details.Visible && (focus != null || hasLinks || world?.Included.Count > 0 || toggled.Contains("technical"))) Describe(focus);
        if (oneFile && !path.StartsWith(Package.WorldPath, StringComparison.Ordinal)) export.Enabled = plan.Count > 0;
        else UpdateCount();
    }

    private void ShowPlan(bool oneFile = false) =>
        zip.ShowPlan(plan, package, zip.Visible && !oneFile ? DefaultZipName : "", oneFile);

    private void ToggleOutput(string key, string path, Resource original)
    {
        plan.ToggleOutput(uncheckedFiles, key, path, original);
        UpdateOutputs(path, original);
    }

    private void FolderMode(bool show)
    {
        if (show)
        {
            viewer?.Close();
            ShowImage(null);
            Message("Select a file for evidence. Choose a CRP when several targets are listed.");
        }
        file.Visible = header.Visible = !show;
        tools.Visible = grid.Visible = detailTab.Parent.Visible = export.Parent.Visible = !show;
        details.Parent.Enabled = zip.Enabled = preview.Enabled = !show;
        materialChoice.Visible = !show && plan?.Choices != null;
        back.Visible = !show && package?.Origin.Owner.Single == false;
        folder.Visible = show;
        if (!show) SampleButton();
    }

    private void SampleButton() => saveBin.Visible = folder.Visible ? folder.Focused?.Sample == true :
        details.Visible && CurrentRow?.CanSample == true;

    private async Task LoadFile(bool archive = false)
    {
        using var dialog = new OpenFileDialog { Filter = archive ? "ZIP archive (*.zip)|*.zip" : "Cities: Skylines (*.crp)|*.crp",
            CheckFileExists = true, RestoreDirectory = true, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await LoadFile(dialog.FileName);
    }

    private async Task LoadFile(string path, Workshop.Item target = null)
    {
        if (busy) return;
        busy = true;
        UpdateCount();
        Message("Reading the source and checking hashes…");
        try
        {
            Package next;
            Workshop set;
            try
            {
                if (target == null) (set, next) = await Task.Run(() => Workshop.Open(path));
                else
                {
                    set = target.Owner;
                    var from = folder.Focused;
                    var current = package;
                    next = await Task.Run(() => target.Inspect(from, current));
                }
            }
            catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or
                UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or
                OverflowException or System.Security.SecurityException)
            {
                Message("Could not open source. " + e.Message, true);
                return;
            }
            if (IsDisposed || Disposing) return;
            if (target != null && next == package)
            {
                FolderMode(false);
                ShowImage(details.Visible ? picked : null);
                if (plan?.Gaps.Count > 0) UpdateOutputs();
                else Message("CRP inspector · read-only");
                return;
            }
            viewer?.Close();
            detailOwner = null;
            materialChoice.Items.Clear();
            materialChoice.Visible = false;
            ShowImage(picked = null);
            listing = true;
            package = null;
            grid.RowCount = 0;
            listing = false;
            matches.Clear();
            shown.Clear();
            expanded.Clear();
            expandable.Clear();
            hiddenIssues.Clear();
            visibleImages.Clear();
            ClearSelection();
            plan = null;
            ShowPlan();
            zipTab.Text = "ZIP Contents   (0)";
            View(details);
            start.Visible = false;
            obj.Checked = json.Checked = maps.Checked = false;
            constant.Checked = true;
            calculated.Checked = false;
            search.Clear();
            filter.SelectedItem = "All";
            if (target == null) folder.SetSource(set);
            package = next;
            FolderMode(next == null);
            if (next == null) return;
            int images = 0, issues = 0, high = 0, findings = 0, calls = 0, partial = 0, operations = 0;
            foreach (var row in next.Rows)
            {
                set.Assess(next.Origin, row);
                if (row.Type is 100 or 101 && row.Name == next.Main) next.WorldOf(row);
                if (row.Priority != 0) issues++;
                if (row.Priority == 2) high++;
                if (row.PE == null) continue;
                images++;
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
            string summary = $"PE images: {images}   ·   " + ReviewCount(issues, high);
            if (images != 0)
                summary += $"\n.NET assemblies with findings: {findings}   ·   Matching call sites: {calls}   ·   Incomplete IL analyses (incl. unresolved CLI): {partial}";
            if (operations != 0) summary += "\nOperations found · " + CodeInspection.Describe(operations);
            summary += "\n" + ScopeNote;
            string prefix = $"{Clean(next.FileName)}   ·   CRAP v{next.Version}   ·   {next.Size:N0} B   ·   Data at {next.DataStart}   ·   MD5 {next.Matched}/{next.Records.Count}\n" +
                $"Package  {Clean(next.Name)}   ·   Version {next.PackageVersion}   ·   Main asset  {Clean(next.Main)}\n" +
                "SHA-256  " + next.Sha256 + "\n";
            header.Text = summary + "\n" + prefix + warnings;
            header.SelectAll();
            header.SelectionFont = Font;
            header.SelectionColor = Primary;
            header.Select(0, summary.Length);
            header.SelectionColor = high != 0 ? Warning :
                issues != 0 || warnings.Length > 0 ? Attention : Primary;
            if (warnings.Length > 0)
            {
                header.Select(prefix.Length + summary.Length + 1, warnings.Length);
                header.SelectionColor = Attention;
            }
            header.Select(0, 0);
            header.ScrollToCaret();
            ShowRows();
            if (warnings.Length > 0 || issues != 0)
            {
                Message((findings == 0 && partial == 0 ? "" :
                    $"IL findings in {findings} assemblies · Incomplete IL analyses (incl. unresolved CLI): {partial}. ") +
                    (issues != 0 ? "See Needs review. " : "") + warnings);
                status.ForeColor = high != 0 ? Warning : Attention;
            }
            else Message("ZIP includes hidden selections. Deselect All clears all selections.");
        }
        finally { busy = false; UpdateCount(); }
    }

    internal const string ScopeNote = "Priority is not a malware verdict. Static links do not verify code safety.";
    internal static string ReviewCount(int total, int high) => $"Needs review {total} ({high} high risk)";

    private async Task SaveSample()
    {
        var item = folder.Visible ? folder.Focused : package?.Origin;
        var row = folder.Visible ? null : CurrentRow;
        if (busy || item == null || !saveBin.Visible) return;
        string range = row == null ? $"Whole file [0, {item.Size})" :
            $"CRP {row.Index?.ToString() ?? "gap"} · {row.Layer} · {Clean(row.Name)} [{row.Offset}, {row.End})\n" +
            (row.Value("boundary") ?? "Complete selected range. May contain additional data.");
        string prompt = $"{Clean(item.Owner.Title)} · entry #{item.Id}\n{Clean(item.Name)}\n{range}\n" +
            Clean(Workshop.Reason(item, row)) + "\n\nsample.bin + manifest.json\n" +
            "Original bytes may be harmful. BIN does not neutralize code. Save a separate local analysis ZIP?";
        if (MessageBox.Show(this, prompt, "Export sample as BIN", MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
        using var dialog = new SaveFileDialog { DefaultExt = "zip", Filter = "Analysis ZIP (*.zip)|*.zip",
            FileName = "analysis.zip", RestoreDirectory = true, OverwritePrompt = false, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.FileName;
        busy = true;
        UpdateCount();
        try
        {
            await Task.Run(() => Workshop.SaveSample(path, item, row));
            Message("Analysis ZIP saved. sample.bin SHA-256 verified. Treat the original bytes as untrusted.");
        }
        catch (Exception e) { Message("Sample export failed. " + e.Message, true); }
        finally { busy = false; UpdateCount(); }
    }

    private async Task SaveZip()
    {
        if (busy || plan == null || plan.Count == 0) return;
        if (plan.Conflicts?.Count > 0)
        {
            View(zip);
            Message("Select each conflicting PNG to include it. Uncheck it again to omit it for all uses.", true);
            status.Tag = true;
            return;
        }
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
