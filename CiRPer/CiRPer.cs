using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CrpInspector;

internal sealed class CiRPer : Form
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Application.Run(new CiRPer { Icon = icon });
    }

    private static readonly Color Canvas = ColorTranslator.FromHtml("#181818");
    private static readonly Color Surface = ColorTranslator.FromHtml("#252525");
    private static readonly Color Headings = ColorTranslator.FromHtml("#303030");
    private static readonly Color Primary = ColorTranslator.FromHtml("#EEEEEE");
    private static readonly Color Secondary = ColorTranslator.FromHtml("#AAAAAA");
    private static readonly Color Teal = ColorTranslator.FromHtml("#21665F");
    private static readonly Color Warning = ColorTranslator.FromHtml("#F07860");
    private static readonly Color Normal = ColorTranslator.FromHtml("#79C784");
    private static readonly Color Attention = ColorTranslator.FromHtml("#E5B567");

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
    private readonly Label counter = new() { AutoSize = true, ForeColor = Secondary, Margin = new Padding(6, 8, 0, 0) };
    private readonly Button open = ActionButton("Open CRP", Headings);
    private readonly Button export = ActionButton("Export Selected to ZIP", Teal);
    private readonly FlowLayoutPanel tools = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
    private readonly HashSet<Resource> selected = new();
    private List<Resource> shown = new();
    private Package package;
    private bool busy;

    private static RichTextBox Readout() => new()
    {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true, BackColor = Surface,
        BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical, WordWrap = true, ForeColor = Primary,
        DetectUrls = false, EnableAutoDragDrop = false
    };

    private static Button ActionButton(string caption, Color color) => new()
    {
        Text = caption, AutoSize = true, FlatStyle = FlatStyle.Flat,
        BackColor = color, ForeColor = Primary, Padding = new Padding(8, 2, 8, 2),
        FlatAppearance = { BorderSize = 0 }, UseVisualStyleBackColor = false, Cursor = Cursors.Hand
    };

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetWindowTheme(IntPtr hwnd, string app, string classes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("uxtheme.dll", ExactSpelling = true)]
    private static extern int SetWindowThemeAttribute(IntPtr hwnd, int attribute, [In] uint[] options, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Suppress only the caption icon, keeping the window icon for the taskbar.
        const int WTA_NONCLIENT = 1;
        const uint WTNCA_NODRAWICON = 2;
        SetWindowThemeAttribute(Handle, WTA_NONCLIENT, new[] { WTNCA_NODRAWICON, WTNCA_NODRAWICON }, 2 * sizeof(uint));
        // Unsupported attributes leave the system frame unchanged.
        int dark = 1, caption = ColorTranslator.ToWin32(Canvas), text = ColorTranslator.ToWin32(Primary);
        if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int)); // Older Windows 10
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
        DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
    }

    private CiRPer()
    {
        SuspendLayout();
        Text = "CiRPer";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Canvas;
        ForeColor = Primary;
        MinimumSize = new Size(850, 530);
        ClientSize = new Size(1180, 730);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 14, 8),
            ColumnCount = 1, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 48, 84, 55, 0, 32 })
            layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        var title = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Dock = DockStyle.Fill,
            Margin = new Padding(3, 0, 3, 0) };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        const string subtitle = "— Cities: Skylines CRP inspector & extractor";
        var brand = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 0),
            Font = new Font(Font.FontFamily, 17, FontStyle.Bold),
            AccessibleRole = AccessibleRole.StaticText, AccessibleName = Text + " " + subtitle };
        brand.Paint += (_, e) =>
        {
            var g = e.Graphics;
            float scale = g.DpiY / 96f;
            int side = (int)Math.Round(42 * scale);
            g.DrawIcon(Icon, new Rectangle(0, 0, side, side));

            // Both text runs share the baseline at the bottom of the icon.
            float TextTop(Font f) => side - f.GetHeight(g) * f.FontFamily.GetCellAscent(f.Style)
                / f.FontFamily.GetLineSpacing(f.Style);
            using var format = StringFormat.GenericTypographic;
            using var nameBrush = new SolidBrush(Primary);
            using var subtitleBrush = new SolidBrush(Secondary);
            float x = side + 9 * scale;
            g.DrawString(Text, brand.Font, nameBrush, x, TextTop(brand.Font), format);
            x += g.MeasureString(Text, brand.Font, PointF.Empty, format).Width + 5 * scale;
            g.DrawString(subtitle, Font, subtitleBrush, x, TextTop(Font), format);
        };
        title.Controls.Add(brand, 0, 0);
        open.Anchor = export.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        open.Margin = export.Margin = new Padding(3, 0, 3, 0);
        title.Controls.Add(open, 1, 0);
        title.Controls.Add(export, 2, 0);
        layout.Controls.Add(title, 0, 0);
        header.AccessibleName = "Package information";
        header.Text = "Drop a local CRP file here or use Open CRP. Inspection does not run the game or asset code.\r\n" +
            "Click a name to see details. Use the checkboxes or the Space key to select resources for export.";
        header.AllowDrop = true;
        string DropPath(DragEventArgs e)
        {
            if (busy || (e.AllowedEffect & DragDropEffects.Copy) == 0 ||
                e.Data?.GetDataPresent(DataFormats.FileDrop, false) != true) return null;
            return e.Data.GetData(DataFormats.FileDrop, false) is string[] files && files.Length == 1 &&
                files[0]?.EndsWith(".crp", StringComparison.OrdinalIgnoreCase) == true ? files[0] : null;
        }
        void DragCrp(object sender, DragEventArgs e) =>
            e.Effect = DropPath(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        header.DragEnter += DragCrp;
        header.DragOver += DragCrp;
        header.DragDrop += async (_, e) =>
        {
            string path = DropPath(e);
            e.Effect = DragDropEffects.None; // Do not insert dropped data into the RichTextBox.
            if (path != null) await LoadFile(path);
        };
        layout.Controls.Add(header, 0, 1);
        filter.Items.AddRange(new[] { "All", "Needs review", "Meshes", "Textures", "Materials",
            "Index", "Objects", "Metadata", "Files", "PE / .NET" });
        filter.SelectedItem = "All";
        filter.AccessibleName = "Content filter";
        filter.ItemHeight = Font.Height + 2;
        filter.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= filter.Items.Count) return;
            Color background = (e.State & DrawItemState.Selected) != 0 ? Teal : Surface;
            using var brush = new SolidBrush(background);
            e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, filter.Items[e.Index].ToString(), e.Font, e.Bounds,
                filter.Enabled ? Primary : Secondary, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            e.DrawFocusRectangle();
        };
        var all = ActionButton("Select All", Headings);
        var none = ActionButton("Deselect All", Headings);
        tools.Controls.AddRange(new Control[] { filter, new Label { Text = "Search", ForeColor = Secondary, AutoSize = true,
            Margin = new Padding(8, 7, 0, 0) }, search, all, none, counter });
        layout.Controls.Add(tools, 0, 2);
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1100, 450),
            SplitterWidth = 6, SplitterDistance = 747, Panel1MinSize = 350, Panel2MinSize = 210, BackColor = Canvas };
        BuildGrid();
        foreach (var control in new Control[] { header, details, search, filter, tools }.Concat(grid.Controls.OfType<ScrollBar>()))
            control.HandleCreated += (_, _) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        split.Panel1.Controls.Add(grid);
        split.Panel2.Padding = new Padding(11, 6, 5, 6);
        split.Panel2.BackColor = Surface;
        details.AccessibleName = "Resource details";
        details.Text = "Resource details";
        split.Panel2.Controls.Add(details);
        layout.Controls.Add(split, 0, 3);
        layout.Controls.Add(status, 0, 4);
        Controls.Add(layout);

        open.Click += async (_, _) => await LoadFile();
        export.Click += async (_, _) => await SaveZip();
        FormClosing += (_, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        filter.SelectedIndexChanged += (_, _) => ShowRows();
        search.TextChanged += (_, _) => ShowRows();
        all.Click += (_, _) => { selected.UnionWith(shown.Where(x => x.CanExport)); UpdateCount(); };
        none.Click += (_, _) => { selected.Clear(); UpdateCount(); };
        ResumeLayout(true);
        UpdateCount();
        Message("Offline   ·   Read-only CRP inspection   ·   Maximum file size 256 MiB");
    }

    private void BuildGrid()
    {
        grid.Dock = DockStyle.Fill;
        grid.AccessibleName = "Resources";
        grid.VirtualMode = true;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
        grid.MultiSelect = grid.RowHeadersVisible = grid.EnableHeadersVisualStyles = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.BackgroundColor = Surface;
        grid.DefaultCellStyle.BackColor = Surface;
        grid.DefaultCellStyle.ForeColor = Primary;
        grid.BorderStyle = BorderStyle.None;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.GridColor = Headings;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Headings;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Primary;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Headings;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Primary;
        grid.ColumnHeadersHeight = 32;
        grid.RowTemplate.Height = 27;
        grid.DefaultCellStyle.SelectionBackColor = Teal;
        grid.DefaultCellStyle.SelectionForeColor = Primary;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "ZIP", Width = 44, ThreeState = false, FlatStyle = FlatStyle.Flat });
        foreach (var column in new[] { ("Name", 220), ("Type", 120), ("Used by", 240), ("Bytes", 105) })
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = column.Item1, Width = column.Item2,
                SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        grid.Columns[1].MinimumWidth = 100;
        grid.Columns[4].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        grid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            var row = shown[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => selected.Contains(row),
                1 => Clean(package.DisplayName(row)),
                2 => (HasIssue(row) ? "! " : "") + LabelOf(row),
                3 => Clean(package.UsedBy(row)),
                4 => row.CanExport ? row.Size.ToString("N0") : "—",
                _ => null
            };
        };
        grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            var row = shown[e.RowIndex];
            Color ink = AssessmentColor(row);
            e.CellStyle.ForeColor = ink;
            e.CellStyle.SelectionForeColor = ink;
            e.CellStyle.BackColor = row.Layer == "record" ? Surface : Canvas;
        };
        grid.CurrentCellChanged += (_, _) => Describe();
        grid.CellMouseClick += (_, e) =>
        {
            if (e.ColumnIndex == 0 && e.Button == MouseButtons.Left) Toggle(e.RowIndex);
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space) return;
            e.SuppressKeyPress = true;
            Toggle(grid.CurrentCell?.RowIndex ?? -1);
        };
    }

    private static string Clean(string s)
    {
        if (s == null) return "—";
        var text = new StringBuilder(s.Length);
        foreach (char c in s)
            text.Append(char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ||
                c == '\u2028' || c == '\u2029' ? '�' : c);
        return text.ToString();
    }

    private static string LabelOf(Resource r) => r.Kind switch
    {
        "DOTNET" => ".NET", "NATIVE_PE" => "Native PE", "PE_CLI" => "PE / CLI",
        "Assembly" => "Assembly (index)", _ => Clean(r.Kind)
    };

    private void Message(string value, bool error = false)
    {
        status.ForeColor = error ? Warning : Secondary;
        status.Text = Clean(value);
    }

    private void UpdateCount()
    {
        tools.Enabled = package != null && !busy;
        open.Enabled = grid.Enabled = !busy;
        export.Enabled = selected.Count > 0 && !busy;
        int hidden = selected.Count == 0 ? 0 : selected.Count - shown.Count(selected.Contains);
        counter.Text = $"Results  {shown.Count:N0}     ZIP  {selected.Count:N0}" +
            (hidden == 0 ? "" : $"  ({hidden:N0} hidden)");
        grid.Invalidate();
    }

    private void Toggle(int i)
    {
        if (busy || i < 0 || i >= shown.Count) return;
        var item = shown[i];
        if (!item.CanExport) { Message("No valid byte range to export.", true); return; }
        if (!selected.Remove(item)) selected.Add(item);
        UpdateCount();
    }

    private void ShowRows()
    {
        if (package == null) return;
        string query = search.Text.Trim();
        bool Match(string s) => s?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        bool Include(Resource r) => filter.SelectedItem switch
        {
            "Needs review" => r.NeedsReview,
            "Meshes" => r.Layer == "record" && r.Type == 4,
            "Materials" => r.Layer == "record" && r.Type == 2,
            "Textures" => (r.Layer == "record" && r.Type == 3) ||
                (r.Layer == "file" && RecordOf(r)?.Type == 3 &&
                    r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP"),
            "Index" => r.Layer == "record",
            "Objects" => r.Layer == "object",
            "Metadata" => r.Layer == "metadata" || r.Kind.EndsWith("MetaData", StringComparison.Ordinal) ||
                r.Kind == "UserAssetData" || r.Value("context")?.Contains("m_AssetData") == true,
            "Files" => r.Layer == "file",
            "PE / .NET" => r.PE != null,
            _ => true
        };
        grid.RowCount = 0;
        shown = package.Rows.Where(r => Include(r) && (query.Length == 0 || Match(package.DisplayName(r)) ||
            Match(package.UsedBy(r)) || package.RelationshipDetails(r, false).Any(Match) || Match(r.Name) || Match(r.Kind) ||
            Match(LabelOf(r)) || Match(r.Sha256) || Match(r.PE?.Mvid) || Match(r.PE?.ModuleName) ||
            Match(r.Value("stored")) || Match(r.Value("context")) || Match(r.Value("path")) ||
            Match(r.Value("key")) || (r.Value("roadBuilderNames") == "True" && Match("Road Builder")))).ToList();
        grid.RowCount = shown.Count;
        if (shown.Count > 0) grid.CurrentCell = grid[1, 0];
        Describe();
        UpdateCount();
    }

    private Resource RecordOf(Resource r) => r.Index.HasValue ? package?.Records[r.Index.Value] : null;

    // Preserve the existing issue counter and warning marker.
    private bool HasIssue(Resource r) => HasRedIssue(r) ||
        r.Value("classification") == "Unresolved content" || r.Kind == "UNRESOLVED";

    private bool HasRedIssue(Resource r)
    {
        var record = RecordOf(r);
        return r.Error != null || r.Warning != null || r.Info.ContainsKey("warning") ||
            r.Info.ContainsKey("linkIssue") || r.Info.ContainsKey("partialPE") || r.Info.ContainsKey("scan") ||
            r.Value("classification") is "Unexpected executable content" or "Invalid structure" ||
            r.Kind == "PE_CLI" || record?.Error != null || record?.Warning != null ||
            record?.Info.ContainsKey("linkIssue") == true;
    }

    private Color AssessmentColor(Resource r) => HasRedIssue(r) ? Warning :
        (r.Value("classification") is "Standalone assembly" or "Contains PE" or "Uninspected content" or "Unresolved content" ||
            r.Kind == "UNRESOLVED") ? Attention : Normal;

    private void Describe()
    {
        int i = grid.CurrentCell?.RowIndex ?? -1;
        if (package == null || i < 0 || i >= shown.Count) { details.Text = "No resource selected."; return; }
        var r = shown[i];
        var record = RecordOf(r);
        var pe = r.PE;
        string category = r.Value("classification"), structure = r.Value("structure");
        string fileType = pe == null ? null : pe.Dll ? "DLL" : "EXE";
        string context = structure switch
        {
            "Unresolved context" => "Unresolved",
            _ when r.Info.ContainsKey("linkIssue") => "Unresolved",
            _ when r.Info.ContainsKey("linkedBy") => "Linked user data record",
            _ when r.Info.ContainsKey("target") => "Linked metadata source",
            _ when structure?.StartsWith("Confirmed asset metadata / ", StringComparison.Ordinal) == true => "Confirmed",
            _ => "Not confirmed"
        };
        string type = pe != null ? (pe.Kind == "DOTNET" ? ".NET assembly" : "PE executable") + "   ·   " + fileType :
            r.Kind switch
            {
                "UNKNOWN" or "UNRESOLVED" => "Unknown data",
                "Data" => "Raw binary", "NRBF" => "Metadata block", _ => LabelOf(r)
            };
        string explanation = category switch
        {
            "Executable metadata" => "Executable data was found inside a confirmed asset metadata value. This identifies its location only.",
            "Unexpected executable content" => "No asset metadata context was confirmed. This does not mean the code is malicious. Review it further.",
            "Standalone assembly" => "A .NET assembly occupies the entire assembly record. Its behavior has not been checked.",
            "Invalid structure" => "The record failed a range or integrity check. See the error below.",
            "Unresolved content" => "The content or its context could not be fully resolved. Check the details below.",
            "Uninspected content" => "Inspection was incomplete. Some content may remain unidentified.",
            "Contains PE" => "This resource contains executable data. Select the individual image to check its context.",
            "Asset metadata" => "Asset metadata was identified. This does not rule out scripts or other code.",
            _ => r.Value("content") ?? "The resource is listed by its format or package type. Its behavior has not been assessed."
        };

        using var title = new Font(Font.FontFamily, 12, FontStyle.Bold);
        using var bold = new Font(Font.FontFamily, 10, FontStyle.Bold);
        using var rule = new Font(Font.FontFamily, 8, FontStyle.Strikeout);
        using var small = new Font(Font.FontFamily, 8);
        using var gap = new Font(Font.FontFamily, 3);
        var text = new StringBuilder();
        var styles = new List<(int Start, int Length, Color Ink, Font Face, bool Label)>();
        void Put(string value, Color ink, Font face = null, bool label = false)
        {
            if (value.Length != 0) styles.Add((text.Length, value.Length, ink, face, label));
            text.Append(value);
        }
        void Section(string name)
        {
            Put("\t\t\n", Headings, rule);
            Put(name + "\n", Primary, bold);
            Put("\n", Primary, gap);
        }
        void Line(string label, object value, bool warning = false, Font face = null)
        {
            if (value == null) return;
            Put(Clean(label) + "\t", warning ? Warning : Secondary, label: true);
            Put(Clean(value.ToString()) + "\n", warning ? Warning : Primary, face);
        }

        string name = Clean(package.DisplayName(r));
        Put((name.Length > 42 ? Reader.Clip(name, 42) + "…" : name) + "\n", Primary, title);
        Put(Clean(type) + "\n", Secondary);
        Section("Assessment");
        Put(Clean(category ?? "Resource information") + "\n", AssessmentColor(r), bold);
        Put("\n", Primary, gap);
        text.Append(Clean(explanation)).Append('\n');
        if (r.Value("assessment") is string safety)
        {
            Put("\n", Primary, gap);
            Put(Clean(safety) + "\n", Warning, bold);
        }

        var relationships = package.RelationshipDetails(r).ToArray();
        if (relationships.Length > 0)
        {
            Section("Resource relationships");
            foreach (string relationship in relationships) Put(Clean(relationship) + "\n", Primary);
        }
        Section("Technical information");
        Line("Content type", pe == null ? type : (pe.Kind == "DOTNET" ? ".NET " : "PE ") + fileType);
        Line("Metadata context", context, context == "Unresolved");
        Line("PE / CLI structure", pe?.Kind switch
        {
            "DOTNET" => "PE and CLI recognized", "PE_CLI" => "PE recognized, CLI unresolved",
            "NATIVE_PE" => "PE recognized, no CLI declared",
            _ => r.Info.ContainsKey("partialPE") ? "Unconfirmed PE signature" :
                r.Info.ContainsKey("containsPE") ? "See embedded images" : "—"
        }, pe?.Kind == "PE_CLI" || r.Info.ContainsKey("partialPE"));
        Line(record == r ? "Record" : "Parent record", record == null ? "Outside the index" : $"#{r.Index} {record.Name}");
        string md5 = record?.Value("md5"), stored = record?.Value("stored");
        bool compared = md5 != null && stored != null;
        bool mismatch = compared && !string.Equals(md5, stored, StringComparison.OrdinalIgnoreCase);
        Line("Record MD5", !compared ? "Not checked" : mismatch ? "Mismatch" : "Matches", mismatch);
        Line("Format", pe == null ? r.Kind : $"{pe.Format} · 0x{pe.Machine:X4} · {fileType}");
        Line("Size", r.CanExport ? $"{r.Size:N0} B" : "Unavailable");
        Line("Byte range", r.CanExport ? $"[{r.Offset}, {r.End})" : "Unavailable");
        Line("Error", r.Error, true);
        Line("Warning", r.Warning ?? r.Value("warning"), true);
        if (record != null && record != r)
        {
            Line("Record error", record.Error, true);
            Line("Record warning", record.Warning, true);
            Line("Record link", record.Value("linkIssue"), true);
        }
        Line("Review", r.Value("review"), true);
        Line("Link issue", r.Value("linkIssue"), true);
        Line("Scan", r.Value("scan"), true);
        Line("PE candidate at", r.Value("partialPE"), true);

        Section("Identification");
        Line("Assembly name", pe?.Name);
        Line("Module", pe?.ModuleName);
        Line("Version", pe?.Version);
        Line("SHA-256", r.Sha256, face: small);
        Line("Record MD5", md5, mismatch, small);
        Line("Stored MD5", stored, mismatch, small);
        Line("MVID", pe?.Mvid, face: small);
        if (pe?.References.Length > 0)
        {
            Put($"References ({pe.References.Length})\n", Secondary, bold);
            foreach (var reference in pe.References) text.Append(Clean(reference)).Append('\n');
        }

        Section("Additional diagnostics");
        if (name.Length > 42) Line("Display name", name);
        Line("Original resource name", r.Name);
        Line("Record index", r.Index);
        Line("Original object name", record?.Value("name"));
        Line("Kind / layer", r.Kind + " · " + r.Layer);
        if (pe != null && r.Value("scripted") == "True")
            Line("AN Scripted Flags", r.Value("roadBuilderNames") == "True" ? "Road Builder name set" : "ExpressionWrapper");
        foreach (var pair in r.Info)
            if (pair.Key == "resourceReferences" && pair.Value is List<string[]> references)
            {
                foreach (var reference in references) Line("Reference", string.Join(" · ", reference));
            }
            else Line(pair.Key, pair.Value ?? "—", pair.Key is "warning" or "review" or "linkIssue" or "scan" or "partialPE");

        // Insert plain text once. Only the application supplies the formatting.
        details.Text = text.ToString();
        details.SelectAll();
        details.SelectionFont = Font;
        details.SelectionColor = Primary;
        details.SelectionHangingIndent = 0;
        int column = 142 * details.DeviceDpi / 96;
        details.SelectionTabs = new[] { column, Math.Max(column + 1, details.ClientSize.Width - 6) };
        foreach (var style in styles)
        {
            details.Select(style.Start, style.Length);
            if (style.Label) details.SelectionHangingIndent = column;
            details.SelectionColor = style.Ink;
            if (style.Face != null) details.SelectionFont = style.Face;
        }
        details.Select(0, 0);
        details.ScrollToCaret();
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
            var next = await Task.Run(() => Package.Open(path));
            package = null;
            grid.RowCount = 0;
            shown.Clear();
            selected.Clear();
            search.Clear();
            filter.SelectedItem = "All";
            package = next;
            int images = 0, issues = 0;
            foreach (var row in next.Rows)
            {
                if (row.PE == null) continue;
                images++;
                if (HasIssue(row)) issues++;
            }
            string summary = $"{images} executable image{(images == 1 ? "" : "s")} detected   ·   " +
                $"{issues} require{(issues == 1 ? "s" : "")} additional structural or contextual review";
            string warnings = string.Join("   ", next.Warnings.Select(Clean));
            string prefix = $"{Clean(next.FileName)}   ·   CRAP v{next.Version}   ·   {next.Size:N0} B   ·   Data at {next.DataStart}   ·   MD5 {next.Matched}/{next.Records.Count}\n" +
                $"Package  {Clean(next.Name)}   ·   Version {next.PackageVersion}   ·   Main asset  {Clean(next.Main)}\n" +
                "SHA-256  " + next.Sha256 + "\n";
            header.Text = prefix + summary + (warnings.Length == 0 ? "" : "\n" + warnings);
            header.SelectAll();
            header.SelectionColor = Primary;
            header.Select(prefix.Length, summary.Length);
            header.SelectionColor = images > 0 ? Warning :
                (warnings.Length > 0 || next.Rows.Any(r => r.NeedsReview || HasIssue(r))) ? Attention : Normal;
            if (warnings.Length > 0)
            {
                header.Select(prefix.Length + summary.Length + 1, warnings.Length);
                header.SelectionColor = Warning;
            }
            header.Select(0, 0);
            header.ScrollToCaret();
            ShowRows();
            if (images > 0)
                Message("Executable content requires review. Code safety has not been verified.   " + warnings, true);
            else if (warnings.Length > 0) Message(warnings, true);
            else if (next.Rows.Any(HasIssue)) Message("Some resources need further inspection. See Needs review.", true);
            else Message("Select All selects visible rows. ZIP includes hidden selections. Deselect All clears all selections.");
        }
        catch (Exception e) { Message("Could not open CRP. " + e.Message, true); }
        finally { busy = false; UpdateCount(); }
    }

    private async Task SaveZip()
    {
        using var dialog = new SaveFileDialog { Filter = "ZIP archive (*.zip)|*.zip", DefaultExt = "zip",
            FileName = "CRP-resources.zip", RestoreDirectory = true, OverwritePrompt = false, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.FileName;
        var chosen = package.Rows.Where(selected.Contains).ToArray();
        busy = true;
        UpdateCount();
        Message("Checking the source and writing the ZIP archive…");
        try
        {
            await Task.Run(() => package.Export(path, chosen));
            Message($"Exported {chosen.Length} resources and the manifest.  {path}");
        }
        catch (Exception e) { Message("Export failed. Choose a new ZIP filename. " + e.Message, true); }
        finally { busy = false; UpdateCount(); }
    }
}
