using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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
    private readonly Label counter = new() { AutoSize = true, ForeColor = Secondary, Margin = new Padding(6, 3, 0, 0) };
    private readonly Button open = ActionButton("Open CRP", Headings);
    private readonly Button export = ActionButton("Export Selected to ZIP", Teal);
    private readonly FlowLayoutPanel tools = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
    private readonly HashSet<Resource> selected = new(), manual = new(), excluded = new(), linked = new();
    private readonly HashSet<int> expandable = new(), expanded = new();
    private List<Resource> matches = new(), shown = new();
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

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHDefExtractIconW(string file, int index, uint flags, out IntPtr large, IntPtr small, uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyIcon(IntPtr icon);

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
        foreach (int height in new[] { 80, 84, 55, 0, 32 })
            layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        var title = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Dock = DockStyle.Fill,
            Margin = new Padding(3, 0, 3, 0) };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        const string subtitle = "— Cities: Skylines CRP inspector & extractor";
        var brand = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 0),
            AccessibleRole = AccessibleRole.StaticText, AccessibleName = Text + " " + subtitle };

        // Place both outlines on baseline zero. Size by visible bounds, not point size.
        GraphicsPath Outline(string text, FontStyle style)
        {
            using var format = StringFormat.GenericTypographic;
            var family = Font.FontFamily;
            var path = new GraphicsPath();
            path.AddString(text, family, (int)style, family.GetEmHeight(style),
                new PointF(0, -family.GetCellAscent(style)), format);
            return path;
        }
        var word = Outline(Text, FontStyle.Bold);
        var caption = Outline(subtitle, FontStyle.Regular);
        var a = word.GetBounds();
        var b = caption.GetBounds();
        Icon logo = null;
        uint frame = 0;
        brand.Disposed += (_, _) => { logo?.Dispose(); word.Dispose(); caption.Dispose(); };
        brand.Resize += (_, _) => brand.Invalidate();
        brand.Paint += (_, e) =>
        {
            var g = e.Graphics;
            float scale = g.DpiY / 96f;
            int side = (int)Math.Round(64 * scale);
            uint size = side <= 64 ? 64u : side <= 128 ? 128u : 256u;
            if (frame != size)
            {
                logo?.Dispose();
                if (SHDefExtractIconW(Application.ExecutablePath, 0, 0, out var h, IntPtr.Zero, size) == 0 && h != IntPtr.Zero)
                {
                    try
                    {
                        using var image = System.Drawing.Icon.FromHandle(h);
                        logo = (Icon)image.Clone();
                    }
                    finally { DestroyIcon(h); }
                }
                else logo = (Icon)Icon.Clone();
                frame = size;
            }
            g.DrawIcon(logo, new Rectangle(0, 0, side, side));
            float gap = 12 * scale;
            float width = brand.ClientSize.Width - side - 2 * gap - 1;
            if (width <= 0) return;
            float fit = Math.Min(1f, width / (side * a.Width / a.Height + side * 0.5f * b.Width / b.Height));
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float x = side + gap;
            void Draw(GraphicsPath path, RectangleF bounds, float height, Color color)
            {
                float k = fit * height / bounds.Height;
                using var transform = new Matrix(k, 0, 0, k, x - k * bounds.Left, side);
                using var brush = new SolidBrush(color);
                g.Transform = transform;
                g.FillPath(brush, path);
                x += k * bounds.Width + gap;
            }
            Draw(word, a, side, Color.FromArgb(198, 198, 198));
            Draw(caption, b, side * 0.5f, Secondary);
            g.Restore(state);
        };
        title.Controls.Add(brand, 0, 0);
        open.Anchor = export.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        open.Margin = export.Margin = new Padding(3, 0, 3, 0);
        title.Controls.Add(open, 1, 0);
        title.Controls.Add(export, 2, 0);
        layout.Controls.Add(title, 0, 0);
        header.AccessibleName = "Package information";
        const string prompt = "Drop a local CRP file here or use the Open CRP button.";
        header.Text = prompt + "\nInspection does not run the game or asset code. " +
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
        all.Click += (_, _) =>
        {
            foreach (var item in matches.Where(x => x.CanExport))
            {
                manual.Add(item);
                excluded.Remove(item);
            }
            RebuildSelection();
        };
        none.Click += (_, _) => { ClearSelection(); UpdateCount(); Describe(); };
        ResumeLayout(true);
        header.Select(0, prompt.Length);
        using (var large = new Font(Font.FontFamily, 19f)) header.SelectionFont = large;
        header.Select(0, 0);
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
        grid.DefaultCellStyle.SelectionBackColor = ColorTranslator.FromHtml("#053330");
        grid.DefaultCellStyle.SelectionForeColor = Primary;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "ZIP", Width = 44, ThreeState = false, FlatStyle = FlatStyle.Flat });
        foreach (var column in new[] { ("Name", 220), ("Type", 158), ("Used by", 240), ("Bytes", 105) })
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
                1 => Prefix(row) + Clean(package.DisplayName(row)),
                2 => (HasIssue(row) ? "! " : "") + TableType(row),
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
        grid.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0) return;
            var cell = e.CellBounds;
            int size = Math.Min((int)Math.Round(18 * e.Graphics.DpiY / 96f), Math.Min(cell.Width, cell.Height) - 4);
            if (size < 4) return;
            var box = new Rectangle(cell.X + (cell.Width - size) / 2, cell.Y + (cell.Height - size) / 2, size, size);
            e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
            if ((e.State & DataGridViewElementStates.Selected) != 0)
                using (var mark = new SolidBrush(Primary)) e.Graphics.FillRectangle(mark, cell.X, cell.Y, 3, cell.Height - 1);
            if (e.Value is true)
                ControlPaint.DrawMenuGlyph(e.Graphics, box, MenuGlyph.Checkmark, Canvas, Primary);
            else
                ControlPaint.DrawBorder(e.Graphics, box, Primary, ButtonBorderStyle.Solid);
            e.Handled = true;
        };
        grid.CurrentCellChanged += (_, _) => Describe();
        grid.CellMouseClick += (_, e) =>
        {
            if (busy || e.Button != MouseButtons.Left || e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            if (e.ColumnIndex == 0) Toggle(e.RowIndex);
            if (e.ColumnIndex != 1 || e.X < 0 || e.X >= 26 * grid.DeviceDpi / 96) return;
            var row = shown[e.RowIndex];
            if (row.Layer != "record" || row.Index is not int id || !expandable.Contains(id)) return;
            if (!expanded.Remove(id)) expanded.Add(id);
            ShowRows(row);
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

    private string Prefix(Resource r)
    {
        if (r.Index is not int id) return "";
        if (r.Layer != "record") return "    ↳ ";
        if (!expandable.Contains(id)) return "";
        return expanded.Contains(id) ? "↳ − " : "↳ + ";
    }

    private string TableType(Resource r) => r.Layer switch
    {
        "record" when r.Value("partialObject") is string identity => identity,
        "record" when r.Kind == "ColossalFramework.Importers.Image" => "Image (serialized)",
        "record" when r.Kind is "Mesh" or "Material" or "Texture2D" => LabelOf(r) + " (serialized)",
        "file" when r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP" =>
            r.Kind + " (image)" + (!r.CanExport ? " · No valid range" : package.ImageSuffix(r) == null ? " · BIN only" : ""),
        _ => LabelOf(r)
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
        counter.Text = $"Results  {matches.Count:N0}     Selected resources  {selected.Count:N0}" +
            (hidden == 0 ? "" : $"  ({hidden:N0} hidden)") +
            $"\nDDS linked to selected meshes  {linked.Count:N0}     Select All includes collapsed results.";
        grid.Invalidate();
    }

    private void ClearSelection()
    {
        manual.Clear();
        excluded.Clear();
        selected.Clear();
        linked.Clear();
    }

    private void RebuildSelection()
    {
        selected.Clear();
        selected.UnionWith(manual);
        linked.Clear();
        foreach (var mesh in manual.Where(r => r.Type == 4))
            foreach (var link in package.LinkedDds(mesh))
                if (!excluded.Contains(link.Image)) linked.Add(link.Image);
        selected.UnionWith(linked);
        UpdateCount();
        Describe();
    }

    private void Toggle(int i)
    {
        if (busy || i < 0 || i >= shown.Count) return;
        var item = shown[i];
        if (!item.CanExport) { Message("No valid byte range to export.", true); return; }
        if (selected.Contains(item))
        {
            manual.Remove(item);
            if (item.Layer == "file" && item.Kind == "DDS") excluded.Add(item);
        }
        else
        {
            manual.Add(item);
            excluded.Remove(item);
        }
        RebuildSelection();
    }

    private void ShowRows(Resource anchor = null)
    {
        if (package == null) return;
        string query = search.Text.Trim();
        bool Match(string s) => s?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        bool Include(Resource r) => filter.SelectedItem switch
        {
            "Needs review" => HasIssue(r),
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
        int top = anchor == null ? -1 : grid.FirstDisplayedScrollingRowIndex;
        grid.RowCount = 0;
        matches = package.Rows.Where(r => Include(r) && (query.Length == 0 || Match(package.DisplayName(r)) ||
            Match(package.UsedBy(r)) || package.RelationshipDetails(r, false).Any(Match) || Match(r.Name) || Match(r.Kind) ||
            Match(TableType(r)) || Match(r.Sha256) || Match(r.PE?.Mvid) || Match(r.PE?.ModuleName) ||
            Match(r.Value("stored")) || Match(r.Value("context")) || Match(r.Value("path")) ||
            Match(r.Value("key")) || (r.Value("roadBuilderNames") == "True" && Match("Road Builder")))).ToList();
        // Keep direct search hits and safety filters flat, even when their parent is absent.
        shown = matches;
        expandable.Clear();
        if (query.Length == 0 && filter.SelectedItem is "All" or "Textures" or "Metadata")
        {
            int? parent = null;
            shown = new List<Resource>(matches);
            shown.RemoveAll(r =>
            {
                if (r.Layer == "record") { parent = r.Index; return false; }
                if (!parent.HasValue || r.Index != parent) return false;
                expandable.Add(parent.Value);
                return !expanded.Contains(parent.Value);
            });
        }
        grid.RowCount = shown.Count;
        if (shown.Count > 0)
        {
            grid.CurrentCell = grid[1, anchor == null ? 0 : Math.Max(0, shown.IndexOf(anchor))];
            if (top >= 0 && top < shown.Count) grid.FirstDisplayedScrollingRowIndex = top;
        }
        Describe();
        UpdateCount();
    }

    private Resource RecordOf(Resource r) => r.Index.HasValue ? package?.Records[r.Index.Value] : null;

    private static bool ConfirmedMetadata(string structure) =>
        structure?.StartsWith("Confirmed asset metadata / ", StringComparison.Ordinal) == true;

    private static bool NeedsAttention(Resource r) => r.Info.ContainsKey("review") || r.Info.ContainsKey("scan") ||
        r.Info.ContainsKey("resourceReferencesPartial") || r.Layer == "gap" ||
        r.PE?.Code?.ApiIssue != null ||
        r.PE is { Kind: "DOTNET", Code: null } || r.PE?.Code?.Incomplete == true;

    private bool HasIssue(Resource r) => HasRedIssue(r) || NeedsAttention(r);

    private bool HasRedIssue(Resource r)
    {
        var record = RecordOf(r);
        bool inherited = r != record && record?.Info.ContainsKey("partialObject") == true;
        return r.Error != null || r.Warning != null ||
            (r.Info.ContainsKey("warning") && !(inherited && r.Layer == "object" && r.Kind == "UNRESOLVED")) ||
            r.AssetIssue != null || r.Entry?.Warning != null || r.PE?.Code is { Calls: > 0 } ||
            r.Info.ContainsKey("linkIssue") || r.Info.ContainsKey("partialPE") ||
            r.Value("classification") is "Unexpected executable content" or "Invalid structure" ||
            r.Kind == "PE_CLI" || record?.Error != null || (!inherited && record?.Warning != null) ||
            record?.Info.ContainsKey("linkIssue") == true;
    }

    private Color AssessmentColor(Resource r) => HasRedIssue(r) ? Warning : NeedsAttention(r) ? Attention :
        r.Info.ContainsKey("assessment") || r.Value("classification") == "Unresolved content" ||
        r.Info.ContainsKey("content") ? Primary : Normal;

    private void Describe()
    {
        int i = grid.CurrentCell?.RowIndex ?? -1;
        if (package == null || i < 0 || i >= shown.Count) { details.Text = "No resource selected."; return; }
        var r = shown[i];
        var record = RecordOf(r);
        string partial = record?.Value("partialObject");
        bool description = r.Type == 103 && r.IsDescription && r.Error == null;
        var pe = r.PE;
        string category = r.Value("classification"), structure = r.Value("structure");
        bool metadata = ConfirmedMetadata(structure);
        string fileType = pe == null ? null : pe.Dll ? "DLL" : "EXE";
        string context = structure switch
        {
            "Unresolved context" when partial != null && pe == null => "Partial GameObject",
            "Unresolved context" => "Unresolved",
            _ when r.Info.ContainsKey("linkIssue") => "Unresolved",
            _ when r.Info.ContainsKey("linkedBy") => "Linked user data record",
            _ when r.Info.ContainsKey("target") => "Linked metadata source",
            _ when metadata => "Confirmed",
            _ => "Not confirmed"
        };
        string type = pe != null ? (pe.Kind == "DOTNET" ? ".NET assembly" : "PE executable") + "   ·   " + fileType :
            r.Kind switch
            {
                "UNKNOWN" or "UNRESOLVED" => "Unknown data",
                "Data" => "Raw binary", "NRBF" => "Metadata block", _ => LabelOf(r)
            };
        string heading = category switch
        {
            "Executable metadata" => "Code in asset metadata",
            "Unexpected executable content" => "Unidentified executable file",
            "Standalone assembly" => "Separate .NET assembly",
            "Invalid structure" => "Invalid resource structure",
            null or "Unresolved content" when description => "CS1 asset description",
            "Unresolved content" when partial != null => r == record ? "Partial GameObject" :
                r.Kind == "COMPONENT" ? "Component read" : r.Layer == "file" ? "Embedded file signature" : "Unresolved data",
            "Unresolved content" => "Unidentified content",
            "Uninspected content" => "Contents not fully inspected",
            "Contains PE" => "Contains executable code",
            "Asset metadata" => "Asset metadata",
            _ when r.Value("content") != null => "Unidentified content",
            _ => "Standard resource"
        };
        string explanation = category switch
        {
            "Executable metadata" => "Executable data was found inside a confirmed asset metadata value. This identifies its location only.",
            "Unexpected executable content" => "An executable file was found inside this CRP, but CiRPer could not establish its relationship to the asset or its metadata.",
            "Standalone assembly" => "A .NET assembly occupies the entire assembly record.",
            "Invalid structure" => "The record failed a range or integrity check. See the error below.",
            null or "Unresolved content" when description => "CustomAssetMetaData recognized. Asset and user data links are checked separately.",
            "Unresolved content" when partial != null => r == record ? $"Reading stopped in record #{r.Index}." :
                r.Kind == "UNRESOLVED" ? $"This range includes the interrupted component. See record #{record.Index}." :
                $"The parent record #{record.Index} was read only in part.",
            "Unresolved content" => "The content or its context could not be fully resolved. Check the details below.",
            "Uninspected content" => "Inspection was incomplete. Some content may remain unidentified.",
            "Contains PE" => "This resource contains executable data. Use PE / .NET to inspect each file.",
            "Asset metadata" => "Asset metadata was identified. This does not rule out scripts or other code.",
            _ => r.Value("content") ?? (r.Layer == "file" ? "This file is stored inside a larger block. Export it separately to keep just its bytes." :
                r.Kind == "Texture2D" ? "This BIN includes the full texture record and its settings." :
                r.Kind == "Mesh" ? "This record stores model geometry, including vertices and triangles." :
                r.Kind == "ColossalFramework.Importers.Image" ? "This BIN includes the full serialized image record." :
                r.Kind == "Material" ? "This record describes a shader, its settings and any texture references." :
                "CiRPer lists this resource by its format or package type.")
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
        string displayType = pe == null ? TableType(r) : type;
        Put(displayType + (r.CanExport ? $"   ·   {r.Size:N0} B" : "") + "\n", Secondary);
        if (r.Type == 4)
        {
            Section("Linked textures");
            Put("Selecting a mesh includes all its uses, including DETAIL and LOD. Uncheck any DDS you want to leave out. " +
                "In ZIP means selected for the next export.\n", Secondary);
            foreach (string link in package.LinkedTextures(r, selected, excluded)) Put(Clean(link) + "\n", Primary);
        }
        Section("Assessment");
        var entry = r.Entry ?? r;
        var bytes = r.Bytes;
        if (pe == null) Put(heading + "\n", AssessmentColor(r), bold);
        else if (metadata || category == "Standalone assembly") Line("Context", heading);
        var api = metadata ? pe?.Code?.Api : null;
        if (api != null && pe.Code.ApiCount > api.Count)
            Line("API relationships", $"Showing first {api.Count} of {(pe.Code.ApiIssue == null ? "" : "at least ")}{pe.Code.ApiCount}");
        if (api != null)
            foreach (var link in api)
            {
                string basis = link.Interface ? "Interface reference · " + link.Target : "Base class reference";
                Line("API relationship", $"{bytes.Library} · {basis}");
                if (!link.Interface) Line("Base class", link.Target);
            }
        void Declarations(string label)
        {
            if (bytes is { Ambiguous: false, Owner: { Length: > 0 } owner, Field: { Length: > 0 } })
                Line(label, (bytes.Reachable ? "Field · " : "Declared field · ") +
                    owner.Substring(owner.LastIndexOf('.') + 1) + "." + bytes.Field);
            if (bytes?.Ambiguous == true) Line(label, "Multiple field declarations");
            string library = bytes == null ? entry.Library : bytes.Ambiguous ? null : bytes.Library;
            if (!string.IsNullOrEmpty(library)) Line(label, "Library · " + library);
        }
        if (metadata) Declarations("Metadata");
        if (pe?.Name != null) Line("Assembly", $"{pe.Name} · {r.Size:N0} B");
        if (category == "Unexpected executable content")
            Line("Review", "Image location unresolved · No confirmed metadata link", true);
        if (pe?.Code is CodeInspection inspection)
            Put(Clean(inspection.Summary) + "\n", inspection.Calls > 0 ? Warning : inspection.Incomplete ? Attention : Primary, bold);
        Put("\n", Primary, gap);
        text.Append(Clean(explanation)).Append('\n');
        Line("Error", r.Error, true);
        Line("Warning", r.Warning ?? (partial != null && r != record && r.Layer == "object" && r.Kind == "UNRESOLVED"
            ? null : r.Value("warning")), true);
        if (record != null && record != r)
        {
            Line("Record error", record.Error, true);
            if (partial == null) Line("Record warning", record.Warning, true);
            Line("Record link", record.Value("linkIssue"), true);
        }
        Line("Link issue", r.Value("linkIssue"), true);
        Line("Scan", r.Value("scan"), true);
        Line("Review", r.Value("review"), true);

        if (pe != null)
        {
            Section("Code inspection");
            if (pe.Code is CodeInspection code)
            {
                Put(Clean(code.Coverage) + "\n", Secondary);
                foreach (string line in code.Details) Put(Clean(line) + "\n", Primary);
            }
            else if (pe.Kind == "NATIVE_PE")
                Put("Native executable. .NET code inspection does not apply.\n", Secondary);
            else Put("Code inspection incomplete. CLI metadata could not be resolved.\n", Attention);
        }

        if (r.Layer == "record" && r.Type == 3 && r.Index is int id)
        {
            string hint = package.TextureImage(r) is not Resource image ? "No separate image confirmed." :
                !image.CanExport ? "The image has no valid byte range." :
                !expandable.Contains(id) ? "Clear Search and use Files to select the image separately." :
                expanded.Contains(id) ? "Select the image row below for the image alone." :
                "Use the arrow to reveal the separate image row.";
            Put(hint + "\n", Secondary);
        }

        Section("Resource information");
        Line("Resource", r.Layer == "record" ? "Package record" : r.Layer == "file" ? "Embedded file" : type);
        Line("Format", displayType);
        string output = package.ImageSuffix(r) is string suffix ? $"Original {suffix}" :
            "Original bytes (.bin)";
        if (r.Layer == "record" && r.Type is 2 or 4 && !r.NeedsReview)
            output += r.Type == 4 ? " + optional OBJ if supported" : " + optional JSON if supported";
        Line("ZIP output", r.CanExport ? output : "No valid byte range");

        var relationships = package.RelationshipDetails(r).ToArray();
        if (relationships.Length > 0)
        {
            Section("Resource relationships");
            foreach (string relationship in relationships) Put(Clean(relationship) + "\n", Primary);
        }
        Section("Technical information");
        Line("Content type", pe == null ? type : (pe.Kind == "DOTNET" ? ".NET " : "PE ") + fileType);
        Line("Metadata context", context, context == "Unresolved");
        if (!metadata) Declarations("NRBF");
        if (api != null)
            foreach (var link in api)
                Line(link.Interface ? "Interface link" : "Base class link", $"{link.Source} → {link.Target}");
        if (description)
        {
            if (r.Prefab == null) Line("Asset link", r.AssetIssue ?? r.Value("assetAddress") ?? "No named assetRef", r.AssetIssue != null);
            if (!r.Info.ContainsKey("linkIssue")) Line("User data", r.Value("target") ?? "No named userDataRef");
        }
        if (r.Value("dictionary") != null) Line("Dictionary entries", r.Value("keys"));
        if (record?.SourceCount > 1) Line("Metadata sources", record.SourceCount);
        else if (record?.Prefab is Resource prefab)
            Line("Prefab", $"#{prefab.Index} · {prefab.Value("name")}");
        if (r.Info.ContainsKey("valueRange"))
        {
            Line("Key", entry.Value("sourceBlock") ?? entry.Name);
            string extent = pe == null ? "" :
                r.Offset == entry.Offset && r.End == entry.End ? " · Full value" : " · Part of value";
            Line("Value", $"{r.Value("valueRange")} · {entry.Size:N0} B" + extent);
        }
        if (bytes != null)
        {
            int start = entry.Offset + bytes.Offset;
            Line("Byte array", $"#{bytes.Id} · [{start}, {start + bytes.Size}) · {bytes.Size:N0} B");
        }
        Line("Source block warning", r.Entry?.Warning, true);
        if (r.Layer == "gap") Line("Review", "Range outside the index", true);
        if (r.Info.ContainsKey("resourceReferencesPartial"))
            Line("Review", "Resource references incomplete", true);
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
        Line("Review", pe?.Code?.ApiIssue, true);
        Line("PE candidate at", r.Value("partialPE"), true);

        Section("Identification");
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
            Line("Path label", r.Value("roadBuilderNames") == "True" ? "Road Builder name set" : "ExpressionWrapper");
        foreach (var pair in r.Info)
            if (pair.Key == "resourceReferences" && pair.Value is List<string[]> references)
            {
                foreach (var reference in references) Line("Reference", string.Join(" · ", reference));
            }
            else if (pair.Key is not ("assessment" or "warning" or "review" or "linkIssue" or "scan" or "partialPE" or
                "partialObject" or "unsupportedField" or "assetAddress") && !(description && pair.Key == "target") &&
                !(pair.Key == "keys" && r.Value("dictionary") != null))
                Line(pair.Key, pair.Value ?? "—");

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
            matches.Clear();
            shown.Clear();
            expanded.Clear();
            ClearSelection();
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
        catch (Exception e) { Message("Could not open CRP. " + e.Message, true); }
        finally { busy = false; UpdateCount(); }
    }

    private async Task SaveZip()
    {
        using var dialog = new SaveFileDialog { DefaultExt = "zip",
            Filter = "Original resources (*.zip)|*.zip|Originals plus OBJ and material JSON (*.zip)|*.zip",
            FileName = "CRP-resources.zip", RestoreDirectory = true, OverwritePrompt = false, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.FileName;
        bool models = dialog.FilterIndex == 2;
        var chosen = package.Rows.Where(selected.Contains).ToArray();
        busy = true;
        UpdateCount();
        Message("Checking the source and writing the ZIP archive…");
        try
        {
            var result = await Task.Run(() => package.Export(path, chosen, models));
            string extra = models ? $" Generated {result.Generated} files. Skipped {result.Skipped} conversions." : "";
            string guide = chosen.Any(r => r.Type == 4) ? " and README.txt" : "";
            Message($"Exported {chosen.Length} resources, manifest.json{guide}.{extra}  {path}", result.Skipped > 0);
        }
        catch (Exception e)
        {
            Message("ZIP not completed. " + e.Message + " An empty or partial file may remain. Choose a new filename.", true);
        }
        finally { busy = false; UpdateCount(); }
    }
}
