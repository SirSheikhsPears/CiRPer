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

    private static readonly Color Canvas = ColorTranslator.FromHtml("#131415");
    private static readonly Color Surface = ColorTranslator.FromHtml("#222527");
    private static readonly Color Headings = ColorTranslator.FromHtml("#2C2F31");
    private static readonly Color Accent = ColorTranslator.FromHtml("#87DFCF");
    private static readonly Color Primary = ColorTranslator.FromHtml("#EEEEEE");
    private static readonly Color Secondary = ColorTranslator.FromHtml("#AAAAAA");
    private static readonly Color ZipAccent = ColorTranslator.FromHtml("#8DDFCF");
    private static readonly Color ZipMuted = ColorTranslator.FromHtml("#B0BAC1");
    private static readonly Color ZipWhite = ColorTranslator.FromHtml("#F1F4F5");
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
    private readonly Button export = ActionButton("Export Selected to ZIP", Accent);
    private readonly Button expand = ActionButton("Expand All", Headings);
    private readonly ExportOption obj = new() { Text = "ADD OBJ" };
    private readonly ExportOption json = new() { Text = "ADD MATERIAL INFO (JSON)" };
    private readonly ExportOption maps = new() { Text = "ADD PNG TEXTURES" };
    private readonly ExportOption constant = new() { Round = true, Checked = true, Text = "normal map: Z=255" };
    private readonly Button zipTab = ActionButton("ZIP Contents   (0)", Surface);
    private readonly ListBox contents = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawVariable,
        IntegralHeight = false, BackColor = Surface, ForeColor = Primary, BorderStyle = BorderStyle.None,
        AccessibleName = "ZIP contents", AccessibleDescription = "Press Enter on an excluded file to allow automatic inclusion." };
    private readonly Label zipName = new() { Dock = DockStyle.Top, Height = 40, AutoEllipsis = true,
        TextAlign = ContentAlignment.BottomLeft, UseMnemonic = false };
    private readonly Label planned = new() { Dock = DockStyle.Bottom, Height = 64, ForeColor = ZipWhite,
        Text = "Planned files", TextAlign = ContentAlignment.MiddleLeft };
    private Package.ZipPlan plan;
    private readonly Button file = ActionButton("File preview", Surface);
    private readonly TableLayoutPanel start = new() { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 1, BackColor = Surface };
    private readonly Button detailTab = ActionButton("Details", Surface);
    private readonly Panel zip = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel preview = new() { Dock = DockStyle.Fill, Visible = false, AutoScroll = true };
    private readonly PictureBox picture = new() { Dock = DockStyle.Top, Height = 216, SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Label totals = new() { Dock = DockStyle.Top, Height = 33, ForeColor = ZipMuted,
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly FlowLayoutPanel tools = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
    private readonly HashSet<Resource> selected = new(), manual = new(), excluded = new();
    private readonly HashSet<int> expandable = new(), expanded = new();
    private List<Resource> matches = new(), shown = new();
    private Package package;
    private readonly Panel sample = new() { Dock = DockStyle.Top, Visible = false, AccessibleName = "Resource preview" };
    private Bitmap thumbnail;
    private Resource picked, wanted;
    private bool busy, listing, decoding;

    private static RichTextBox Readout() => new()
    {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true, BackColor = Surface,
        BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical, WordWrap = true, ForeColor = Primary,
        DetectUrls = false, EnableAutoDragDrop = false
    };

    private static Button ActionButton(string caption, Color color)
    {
        var button = new Button
        {
            Text = caption, AutoSize = true, FlatStyle = FlatStyle.Flat,
            BackColor = color, ForeColor = Primary, Padding = new Padding(8, 2, 8, 2),
            FlatAppearance = { BorderSize = 0 }, UseVisualStyleBackColor = false, Cursor = Cursors.Hand
        };
        button.Paint += (_, e) =>
        {
            if (button.Enabled) return;
            e.Graphics.Clear(color);
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, button.ClientRectangle,
                color == Accent ? Canvas : Secondary, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        return button;
    }

    private sealed class ExportOption : CheckBox
    {
        internal bool Round;
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Canvas);
            float scale = g.DpiX / 96f;
            int side = (int)Math.Round((Round ? 17 : 16) * scale);
            var box = new Rectangle(1, (Height - side) / 2, side, side);
            bool filled = Checked && (Enabled || Round);
            Color ink = Enabled ? Primary : Color.FromArgb(149, 156, 159);
            if (filled)
            {
                using var brush = new SolidBrush(!Round ? Accent : Enabled ? Color.FromArgb(128, 128, 255) :
                    Color.FromArgb(79, 79, 150));
                if (Round) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(brush, box); }
                else g.FillRectangle(brush, box);
            }
            else
            {
                using var pen = new Pen(Enabled ? ZipMuted : Color.FromArgb(100, 107, 112), 1.5f * scale);
                if (Round) { g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawEllipse(pen, box); }
                else g.DrawRectangle(pen, box);
            }
            int x = box.Right + (int)Math.Round(9 * scale);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Math.Max(0, Width - x), Height), ink,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, Primary, Canvas);
        }
    }

    private Panel ExportOptions(Control host)
    {
        var bar = new Panel { Dock = DockStyle.Top, BackColor = Canvas, AutoScroll = true };
        var fbx = new ExportOption { Text = "ADD FBX", Enabled = false };
        export.ForeColor = Canvas;
        export.AutoSize = false;
        bar.Controls.AddRange(new Control[] { obj, json, export, fbx, maps, constant });
        void Arrange()
        {
            int Px(int n) => (int)Math.Round(n * bar.DeviceDpi / 96.0);
            int TextWidth(string text) => TextRenderer.MeasureText(text, Font).Width;
            int row = Math.Max(Px(34), Font.Height + Px(8)), dy = row + Px(6);
            int a = Math.Max(Px(88), Px(25) + TextWidth(obj.Text));
            int b = Math.Max(Px(185), Px(25) + TextWidth(json.Text));
            int c = Math.Max(Px(172), Math.Max(TextWidth(export.Text) + Px(20), TextWidth("normal map: Z calculated") + Px(26)));
            int w = host.DisplayRectangle.Width;
            bool wide = w >= Px(62) + Math.Max(a, Px(104)) + Math.Max(b, Px(227)) + c;
            int x = wide ? Px(19) : Px(8), gap = wide ? Px(12) : Px(8), y = wide ? Px(18) : Px(6);
            if (wide) { a = Math.Max(a, Px(104)); b = Math.Max(b, Px(227)); }
            int mid = x + a + gap, end = wide ? mid + b + gap : x;
            int span = wide ? w - x - end : Math.Max(w - 2 * x, a + gap + b);
            int bottom = wide ? y : y + 2 * dy;
            bar.SuspendLayout();
            bar.AutoScrollPosition = Point.Empty;
            obj.SetBounds(x, y, a, row);
            fbx.SetBounds(x, y + dy, a, row);
            json.SetBounds(mid, y, b, row);
            maps.SetBounds(mid, y + dy, b, row);
            export.SetBounds(end, bottom, span, row);
            int cw = wide ? span : Math.Min(span, c);
            constant.SetBounds(end + (span - cw) / 2, bottom + dy, cw, row);
            int height = bottom + dy + row + y + (end + span > w ? SystemInformation.HorizontalScrollBarHeight : 0);
            bar.Height = Math.Min(height, Math.Max(row + Px(20), host.ClientSize.Height / 2));
            bar.ResumeLayout();
        }
        host.SizeChanged += (_, _) => Arrange();
        bar.DpiChangedAfterParent += (_, _) => Arrange();
        maps.CheckedChanged += (_, _) =>
        {
            constant.Enabled = maps.Checked && maps.Enabled;
            Replan();
        };
        constant.CheckedChanged += (_, _) =>
        {
            constant.Text = constant.Checked ? "normal map: Z=255" : "normal map: Z calculated";
            if (maps.Checked) Replan();
        };
        bar.HandleCreated += (_, _) => Arrange();
        return bar;
    }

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
        ClientSize = new Size(1560, 830);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 14, 8),
            ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 80, 116, 0, 32 })
            layout.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        var title = new TableLayoutPanel { ColumnCount = 4, RowCount = 1, Dock = DockStyle.Fill,
            Margin = new Padding(3, 0, 3, 0) };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var parts = new (string Text, string Ink)[]
        {
            ("Cities: Skylines", "#B0BAC1"), ("CRP", "#C4C4C4"),
            ("inspector", "#FF656A"), ("·", "#829398"),
            ("extractor", "#4FD1AB"), ("·", "#829398"), ("reader", "#72B6EF")
        };
        string subtitle = string.Join(" ", parts.Select(p => p.Text));
        var brand = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 0),
            AccessibleRole = AccessibleRole.StaticText, AccessibleName = Text + " " + subtitle };

        var wordmark = new Bitmap(typeof(CiRPer), "CiRPer.Logo.png");
        // Build the regular text once. All runs share a baseline and scale independently of the bitmap.
        using var inter = new Font("Inter", Font.Size, FontStyle.Regular);
        var family = inter.Name == "Inter" ? inter.FontFamily : Font.FontFamily;
        using var format = StringFormat.GenericTypographic;
        float em = family.GetEmHeight(FontStyle.Regular), pen = 0;
        var runs = parts.Select(part =>
        {
            var path = new GraphicsPath();
            path.AddString(part.Text, family, (int)FontStyle.Regular, em, new PointF(pen, 0), format);
            var bounds = path.GetBounds();
            pen = bounds.Right + em / 4;
            return (Path: path, Bounds: bounds, Brush: new SolidBrush(ColorTranslator.FromHtml(part.Ink)));
        }).ToArray();
        const int breakAt = 2; // After CRP.
        var mainInk = RectangleF.Union(runs[0].Bounds, runs[1].Bounds);
        var roles = runs.Skip(breakAt).Select(r => r.Bounds).Aggregate(RectangleF.Union);
        float baseline = family.GetCellAscent(FontStyle.Regular);
        float mainScale = 37 / mainInk.Height, roleScale = 22 / roles.Height;
        float mainWidth = mainInk.Width * mainScale, roleWidth = roles.Width * roleScale;
        float fullWidth = mainWidth + 12 + roleWidth, stackedWidth = Math.Max(mainWidth, roleWidth);
        Icon logo = null;
        uint frame = 0;
        brand.Disposed += (_, _) =>
        {
            logo?.Dispose();
            wordmark.Dispose();
            foreach (var run in runs) { run.Path.Dispose(); run.Brush.Dispose(); }
        };
        brand.Resize += (_, _) => brand.Invalidate();
        brand.Paint += (_, e) =>
        {
            var g = e.Graphics;
            float scale = g.DpiY / 96f;
            int side = Math.Min((int)Math.Round(64 * scale), Math.Min(brand.Width, brand.Height));
            if (side <= 0) return;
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
            int y = (brand.Height - side) / 2;
            g.DrawIcon(logo, new Rectangle(0, y, side, side));
            float gap = 12 * scale;
            float width = brand.ClientSize.Width - side - 2 * gap - 1;
            if (width <= 0) return;
            float logoWidth = side * (float)wordmark.Width / wordmark.Height;
            float unit = side / 64f;
            bool wrap = logoWidth + fullWidth * unit > width;
            if (wrap) logoWidth *= Math.Min(1f, width / (logoWidth + stackedWidth * unit * 0.6f));
            float logoHeight = logoWidth * wordmark.Height / wordmark.Width;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(wordmark, side + gap, y + (side - logoHeight) / 2, logoWidth, logoHeight);

            float x = side + 2 * gap + logoWidth;
            float k = Math.Min(unit, (width - logoWidth) / (wrap ? stackedWidth : fullWidth));
            float top = y + side - (wrap ? 63 : 37) * k;
            void Draw(int from, int to, RectangleF ink, float factor, float left, float at)
            {
                var state = g.Save();
                g.TranslateTransform(left - k * factor * ink.Left, at - k * factor * ink.Top);
                g.ScaleTransform(k * factor, k * factor);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = from; i < to; i++) g.FillPath(runs[i].Brush, runs[i].Path);
                g.Restore(state);
            }
            Draw(0, breakAt, mainInk, mainScale, x, top);
            Draw(breakAt, runs.Length, roles, roleScale, wrap ? x : x + k * (mainWidth + 12),
                top + k * (wrap ? 41 : (baseline - mainInk.Top) * mainScale - (baseline - roles.Top) * roleScale));
        };
        title.Controls.Add(brand, 0, 0);
        open.Anchor = AnchorStyles.Left;
        title.Controls.Add(open, 1, 0);
        foreach (string caption in new[] { "Open Asset Folder", "Open ZIP" })
        {
            var input = ActionButton(caption, Headings);
            input.Anchor = AnchorStyles.Left;
            input.Enabled = false;
            title.Controls.Add(input, title.Controls.Count, 0);
        }
        layout.Controls.Add(title, 0, 0);
        header.AccessibleName = "Package information";
        header.Text = "No CRP open";
        AllowDrop = true;
        string DropPath(DragEventArgs e)
        {
            if (busy || (e.AllowedEffect & DragDropEffects.Copy) == 0 ||
                e.Data?.GetDataPresent(DataFormats.FileDrop, false) != true) return null;
            return e.Data.GetData(DataFormats.FileDrop, false) is string[] files && files.Length == 1 &&
                files[0]?.EndsWith(".crp", StringComparison.OrdinalIgnoreCase) == true ? files[0] : null;
        }
        void DragCrp(object sender, DragEventArgs e) =>
            e.Effect = DropPath(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        DragEnter += DragCrp;
        DragOver += DragCrp;
        DragDrop += async (_, e) =>
        {
            string path = DropPath(e);
            e.Effect = DragDropEffects.None;
            if (path != null) await LoadFile(path);
        };
        file.Dock = DockStyle.Right;
        var summaryBar = new Panel { Dock = DockStyle.Fill };
        summaryBar.Controls.Add(header);
        summaryBar.Controls.Add(file);
        layout.Controls.Add(summaryBar, 0, 1);
        void FitHeader() => layout.RowStyles[1].Height = 6 * header.Font.Height +
            summaryBar.Margin.Vertical + 8 * header.DeviceDpi / 96;
        header.DpiChangedAfterParent += (_, _) => FitHeader();
        Shown += (_, _) => FitHeader();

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
            Margin = new Padding(8, 7, 0, 0) }, search, expand, all, none, counter });
        tools.Dock = DockStyle.Top;
        tools.Height = 58;
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1500, 530),
            SplitterWidth = 6, SplitterDistance = 900, Panel1MinSize = 350, Panel2MinSize = 320, BackColor = Canvas };
        var options = ExportOptions(split.Panel2);
        BuildGrid();
        foreach (var control in new Control[] { header, details, search, filter, tools, contents, options }.Concat(grid.Controls.OfType<ScrollBar>()))
            control.HandleCreated += (_, _) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        split.Panel1.Controls.Add(grid);
        split.Panel1.Controls.Add(tools);
        tools.Visible = false;
        var invite = new FlowLayoutPanel { Anchor = AnchorStyles.None, AutoSize = true, FlowDirection = FlowDirection.TopDown };
        invite.Controls.Add(new Label { Text = "Drop a CRP here", AutoSize = true, Anchor = AnchorStyles.None });
        var browse = ActionButton("Open CRP", Accent);
        browse.ForeColor = Canvas;
        browse.Anchor = AnchorStyles.None;
        browse.Click += async (_, _) => { if (!busy) await LoadFile(); };
        invite.Controls.Add(browse);
        start.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        start.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        start.Controls.Add(invite);
        split.Panel1.Controls.Add(start);
        start.BringToFront();
        split.Panel2.Padding = new Padding(11, 0, 5, 6);
        split.Panel2.BackColor = Surface;
        details.AccessibleName = "Resource details";
        details.Text = "Select a record to see its content, relationships and export options.";
        var review = ActionButton("Review ZIP contents", Accent);
        review.ForeColor = Canvas;
        review.Dock = DockStyle.Bottom;
        var detailPage = new Panel { Dock = DockStyle.Fill };
        detailPage.Controls.Add(details);
        detailPage.Controls.Add(sample);
        detailPage.SizeChanged += (_, _) => sample.Height = Math.Min(256,
            Math.Max(0, (detailPage.ClientSize.Height - review.Height) / 2));
        sample.Paint += (_, e) =>
        {
            if (thumbnail == null || sample.Width <= 0 || sample.Height <= 0) return;
            float zoom = Math.Min((float)sample.Width / thumbnail.Width, (float)sample.Height / thumbnail.Height);
            int w = Math.Max(1, (int)(zoom * thumbnail.Width)), h = Math.Max(1, (int)(zoom * thumbnail.Height));
            var area = new Rectangle((sample.Width - w) / 2, (sample.Height - h) / 2, w, h);
            using var checks = new HatchBrush(HatchStyle.LargeCheckerBoard, Headings, Secondary);
            e.Graphics.FillRectangle(checks, area);
            e.Graphics.InterpolationMode = zoom > 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(thumbnail, area);
        };
        sample.Disposed += (_, _) => { wanted = null; thumbnail?.Dispose(); };
        detailPage.Controls.Add(review);
        var tabs = new TableLayoutPanel { Dock = DockStyle.Top, Height = 49, ColumnCount = 2, RowCount = 1 };
        tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        tabs.Padding = zip.Padding = new Padding(20, 0, 31, 0);
        var tabFont = new Font(family.IsStyleAvailable(FontStyle.Bold) ? family : Font.FontFamily, 12, FontStyle.Bold);
        tabs.Font = planned.Font = tabFont;
        tabs.Disposed += (_, _) => tabFont.Dispose();
        foreach (var tab in new[] { detailTab, zipTab })
        {
            tab.Dock = DockStyle.Fill;
            tab.AutoSize = false;
            tab.AutoEllipsis = true;
            tab.Padding = tab.Margin = System.Windows.Forms.Padding.Empty;
            tab.TextAlign = ContentAlignment.MiddleLeft;
            tab.Paint += (_, e) =>
            {
                if (tab.ForeColor != ZipAccent) return;
                int h = Math.Max(1, 3 * tab.DeviceDpi / 96);
                using var brush = new SolidBrush(ZipAccent);
                e.Graphics.FillRectangle(brush, 0, tab.Height - h, Math.Min(tab.Width, 180 * tab.DeviceDpi / 96), h);
            };
            tabs.Controls.Add(tab);
        }
        ConfigureZip(family, tabs.Font.FontFamily);
        var info = new Label { Dock = DockStyle.Top, Height = 62, AutoEllipsis = true, UseMnemonic = false };
        var inspect = ActionButton("Inspect CRP", Accent);
        inspect.ForeColor = Canvas;
        inspect.Dock = DockStyle.Top;
        preview.Controls.Add(inspect);
        preview.Controls.Add(picture);
        preview.Controls.Add(info);
        split.Panel2.Controls.AddRange(new Control[] { detailPage, zip, preview, tabs, options });
        layout.Controls.Add(split, 0, 2);
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);

        detailTab.Click += (_, _) => View(details);
        review.Click += (_, _) => View(zip);
        zipTab.Click += (_, _) => View(zip);
        file.Click += (_, _) =>
        {
            if (package == null || busy || preview.Visible) return;
            View(preview);
            picture.Image = package.Thumbnail();
            info.Text = $"{Clean(package.FileName)}\n{Clean(package.Main)} · CRP v{package.Version} · {package.Records.Count} records" +
                (picture.Image == null ? "\nNo verified preview available" : "");
        };
        picture.Disposed += (_, _) => picture.Image?.Dispose();
        inspect.Click += (_, _) => { View(details); grid.Focus(); };
        View(details);
        obj.CheckedChanged += (_, _) => Replan();
        json.CheckedChanged += (_, _) => Replan();
        DpiChanged += (_, _) => FitColumns();
        open.Click += async (_, _) => await LoadFile();
        export.Click += async (_, _) => await SaveZip();
        FormClosing += (_, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        filter.SelectedIndexChanged += (_, _) => ShowRows();
        search.TextChanged += (_, _) => ShowRows();
        expand.Click += (_, _) =>
        {
            if (busy || package == null || expandable.Count == 0) return;
            var anchor = CurrentRow;
            if (expandable.IsSubsetOf(expanded))
            {
                expanded.ExceptWith(expandable);
                if (anchor?.Index is int id && expandable.Contains(id)) anchor = package.Records[id];
            }
            else expanded.UnionWith(expandable);
            ShowRows(anchor);
        };
        void SelectMatches(bool models)
        {
            if (busy || package == null) return;
            foreach (var item in matches)
                if ((!models || (item.Layer == "record" && item.Type == 4)) && item.CanExport && !excluded.Contains(item))
                    manual.Add(item);
            RebuildSelection();
        }
        var choices = new ContextMenuStrip { BackColor = Surface, ForeColor = Primary, ShowImageMargin = false };
        choices.Items.Add("Select All Models", null, (_, _) => SelectMatches(true));
        choices.Items.Add("Select All Resources", null, (_, _) => SelectMatches(false));
        all.Disposed += (_, _) => choices.Dispose();
        all.Click += (_, _) =>
        {
            if (filter.SelectedItem is "All" && string.IsNullOrWhiteSpace(search.Text))
                choices.Show(all, 0, all.Height);
            else SelectMatches(false);
        };
        none.Click += (_, _) => { ClearSelection(); RebuildSelection(); ShowImage(picked = null); };
        ResumeLayout(true);
        FitColumns();
        UpdateCount();
        Message("Offline   ·   Read-only CRP inspection   ·   Maximum file size 256 MiB");
    }

    private void View(Control page)
    {
        details.Parent.Visible = page == details;
        zip.Visible = page == zip;
        preview.Visible = page == preview;
        detailTab.ForeColor = page == details ? ZipAccent : ZipMuted;
        zipTab.ForeColor = page == zip ? ZipAccent : ZipMuted;
        if (page == zip) ShowPlan();
        if (page != preview) { picture.Image?.Dispose(); picture.Image = null; }
        ShowImage(page == details ? picked : null);
    }

    private Resource CurrentRow => grid.CurrentCell?.RowIndex is int i && i >= 0 && i < shown.Count ? shown[i] : null;

    // One decoder in flight. Moving through the grid replaces the pending request.
    private async void ShowImage(Resource row)
    {
        var image = row?.Layer == "record" && row.Type == 3 ? package?.TextureImage(row) : row;
        if (image?.Layer != "file" || image.Kind is not ("DDS" or "PNG" or "JPEG") ||
            package?.ImageSuffix(image) == null) image = null;
        if (wanted == image) return;
        wanted = image;
        sample.Visible = false;
        thumbnail?.Dispose();
        thumbnail = null;
        if (decoding || image == null) return;
        decoding = true;
        try
        {
            while (wanted != null)
            {
                var request = wanted;
                var source = package;
                Bitmap result = null;
                try { result = await Task.Run(() => source.PreviewImage(request)); }
                catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException or
                    System.IO.IOException or System.IO.InvalidDataException or NotSupportedException or
                    ExternalException or OverflowException or OutOfMemoryException) { }
                if (IsDisposed || Disposing || source != package || request != wanted)
                {
                    result?.Dispose();
                    if (IsDisposed || Disposing) return;
                    continue;
                }
                thumbnail = result;
                sample.Visible = thumbnail != null;
                if (thumbnail == null) Message("Preview unavailable for this format, size or image data.");
                break;
            }
        }
        finally { decoding = false; }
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
        grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "ZIP", ThreeState = false,
            FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (string column in new[] { "Name", "Type", "Used by", "Bytes" })
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = column, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns[4].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        grid.CellValueNeeded += (_, e) =>
        {
            if (package == null || e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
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
            if (package == null || e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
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
        void Pick()
        {
            if (listing || busy || package == null) return;
            picked = grid.CurrentCell?.Selected == true ? CurrentRow : null;
            ShowImage(details.Visible ? picked : null);
        }
        grid.CurrentCellChanged += (_, _) => { if (!listing) { Describe(); Pick(); } };
        grid.CellClick += (_, e) => { if (e.RowIndex >= 0) Pick(); };
        grid.SelectionChanged += (_, _) =>
        {
            if (listing || busy) return;
            if (grid.SelectedRows.Count == 0) ShowImage(picked = null);
            else if (grid.Focused) Pick();
        };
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

    private void FitColumns()
    {
        grid.Columns[0].MinimumWidth = 18 * grid.DeviceDpi / 96 + 8;
        grid.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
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
        "object" when r.Kind == "COMPONENT" && r.Info.ContainsKey("aiAssembly") => "External AI (declared)",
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

    private string DefaultZipName => package == null ? "" : System.IO.Path.ChangeExtension(package.FileName, ".zip");

    private void UpdateCount()
    {
        tools.Enabled = package != null && !busy;
        open.Enabled = grid.Enabled = start.Enabled = !busy;
        file.Enabled = obj.Enabled = json.Enabled = maps.Enabled = package != null && !busy;
        constant.Enabled = maps.Enabled && maps.Checked;
        contents.Enabled = !busy;
        export.Enabled = selected.Count > 0 && !busy;
        int hidden = selected.Count == 0 ? 0 : selected.Count - shown.Count(selected.Contains);
        counter.Text = $"Results  {matches.Count:N0}     Selected resources  {selected.Count:N0}" +
            (hidden == 0 ? "" : $"  ({hidden:N0} hidden)") +
            $"\nMaterials  {selected.Count(r => r.Type == 2)}     DDS  {selected.Count(r => r.Kind == "DDS" && r.Layer == "file")}";
        grid.Invalidate();
    }

    private void ClearSelection()
    {
        manual.Clear();
        excluded.Clear();
        selected.Clear();
    }

    private void RebuildSelection()
    {
        selected.Clear();
        selected.UnionWith(manual);
        package.IncludeLinks(manual, selected, excluded);
        Replan();
        UpdateCount();
        Describe();
    }

    private void Replan()
    {
        if (package == null) return;
        plan = new Package.ZipPlan(package, selected, manual, excluded, obj.Checked, json.Checked,
            maps.Checked, !constant.Checked);
        zipTab.Text = $"ZIP Contents   ({plan.Count:N0})";
        ShowPlan();
    }

    private sealed class ZipLine(string name, string kind, string note = null, Resource omitted = null)
    {
        internal readonly string Name = name, Kind = kind, Note = note;
        internal readonly Resource Omitted = omitted;
        public override string ToString() => Name + "  " + Kind;
    }

    private void ConfigureZip(FontFamily family, FontFamily headingFamily)
    {
        zip.Controls.AddRange(new Control[] { contents, planned, totals, zipName });
        var nameFont = new Font(headingFamily, 14.25f, FontStyle.Bold);
        var countFont = new Font(family, 11.25f);
        var listFont = new Font(family, 11);
        zipName.Font = nameFont;
        zipName.ForeColor = ZipWhite;
        totals.Font = countFont;
        contents.Font = listFont;
        var bold = new Font(headingFamily, 11, FontStyle.Bold);
        var small = new Font(family, 10.5f);
        var tip = new ToolTip();
        var text = ColorTranslator.FromHtml("#D6DCDF");
        var amber = ColorTranslator.FromHtml("#EFD3A0");
        var background = new SolidBrush(Surface);
        var rule = new Pen(ColorTranslator.FromHtml("#3C4346"));
        var edge = new Pen(ColorTranslator.FromHtml("#4A5054"));
        var button = new SolidBrush(ColorTranslator.FromHtml("#303437"));
        zip.Disposed += (_, _) =>
        {
            nameFont.Dispose(); countFont.Dispose(); listFont.Dispose();
            bold.Dispose(); small.Dispose(); tip.Dispose();
            background.Dispose(); rule.Dispose(); edge.Dispose(); button.Dispose();
        };
        int Px(int n) => n * contents.DeviceDpi / 96;
        planned.Paint += (_, e) =>
        {
            if (plan != null) TextRenderer.DrawText(e.Graphics, plan.Count.ToString("N0"), planned.Font,
                planned.ClientRectangle, ZipAccent, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        };
        contents.MeasureItem += (_, e) =>
        {
            var line = e.Index >= 0 && e.Index < contents.Items.Count ? (ZipLine)contents.Items[e.Index] : null;
            e.ItemHeight = Math.Min(255, Px(line?.Omitted != null ? 36 : line != null && line.Kind == null && e.Index > 0 ? 64 : 30));
        };
        contents.DpiChangedAfterParent += (_, _) => ShowPlan();
        Rectangle RestoreBox(Rectangle r) => new(r.Right - Px(118), r.Top + 1, Px(115), r.Height - 3);
        contents.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= contents.Items.Count) return;
            var line = (ZipLine)contents.Items[e.Index];
            var r = e.Bounds;
            var g = e.Graphics;
            g.FillRectangle(background, r);
            bool section = line.Name is "resources/" or "derived/";
            bool heading = line.Kind == null;
            bool indent = !section && !heading && line.Kind != "Generated" && line.Omitted == null;
            if (heading) r = Rectangle.FromLTRB(r.Left, r.Bottom - Px(30), r.Right, r.Bottom);
            if (section) g.DrawLine(rule, r.Left, r.Top, r.Right, r.Top);
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            int right = r.Right;
            if (line.Omitted != null)
            {
                var box = RestoreBox(r);
                g.FillRectangle(button, box);
                g.DrawRectangle(edge, box);
                TextRenderer.DrawText(g, line.Kind, contents.Font, box, ZipWhite, flags | TextFormatFlags.HorizontalCenter);
                right = box.Left - Px(8);
            }
            else if (!heading)
            {
                TextRenderer.DrawText(g, line.Kind, small, r, ZipMuted, flags | TextFormatFlags.Right);
                right -= TextRenderer.MeasureText(g, line.Kind, small).Width + Px(6);
            }
            int left = r.Left + Px(indent ? 22 : 2);
            if (right > left)
                TextRenderer.DrawText(g, line.Name, section || heading ? bold : contents.Font,
                    Rectangle.FromLTRB(left, r.Top, right, r.Bottom),
                    section ? ZipAccent : heading ? amber : indent || line.Omitted != null ? text : ZipWhite, flags);
            e.DrawFocusRectangle();
        };
        contents.MouseMove += (_, e) =>
        {
            int i = contents.IndexFromPoint(e.Location);
            var line = i < 0 ? null : (ZipLine)contents.Items[i];
            string help = line?.Note ?? "";
            if (tip.GetToolTip(contents) != help) tip.SetToolTip(contents, help);
            contents.Cursor = line?.Omitted != null && RestoreBox(contents.GetItemRectangle(i)).Contains(e.Location)
                ? Cursors.Hand : Cursors.Default;
        };
        void Restore(int index)
        {
            if (busy || index < 0 || index >= contents.Items.Count ||
                contents.Items[index] is not ZipLine { Omitted: Resource row } || !excluded.Remove(row)) return;
            RebuildSelection();
            if (!selected.Contains(row)) Message("Exclusion removed. Select the file directly to include it on its own.");
        }
        contents.MouseUp += (_, e) =>
        {
            int i = contents.IndexFromPoint(e.Location);
            if (e.Button == MouseButtons.Left && i >= 0 && RestoreBox(contents.GetItemRectangle(i)).Contains(e.Location))
                Restore(i);
        };
        contents.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Space)) return;
            e.SuppressKeyPress = true;
            Restore(contents.SelectedIndex);
        };
    }

    private void ShowPlan()
    {
        if (!contents.Visible) return;
        contents.BeginUpdate();
        try
        {
            contents.Items.Clear();
            zipName.Text = Clean(DefaultZipName);
            planned.Visible = plan != null && plan.Count > 0 && plan.Excluded.Length == 0;
            planned.Invalidate();
            string originals = plan?.Originals.Length == 1 ? "1 original" : $"{plan?.Originals.Length:N0} originals";
            totals.Text = plan == null || plan.Count == 0 ? "No resources selected" :
                $"{originals}    ·    {plan.DerivedCount:N0} derived    ·    " +
                (plan.Guide == null ? "1 support file" : "2 support files");
            if (plan == null) return;
            void Add(string name, string kind, string note = null, Resource omitted = null) =>
                contents.Items.Add(new ZipLine(name, kind, note, omitted));
            if (plan.Count != 0)
            {
                Add("resources/", originals);
                foreach (var row in plan.Originals)
                {
                    string path = plan.Paths[row];
                    string kind = row.Type == 4 ? "Mesh" : row.Type == 2 ? "Material" :
                        row.Layer == "file" && row.Kind is ("DDS" or "PNG" or "JPEG") && package.ImageSuffix(row) == null
                            ? "BIN only" : LabelOf(row);
                    Add(System.IO.Path.GetFileName(path), kind, path + (plan.Manual.Contains(row) ? " · Selected" : " · Linked"));
                }
                if (plan.DerivedCount != 0)
                    Add("derived/", plan.DerivedCount == 1 ? "1 file" : $"{plan.DerivedCount:N0} files");
                foreach (var item in plan.Derived)
                    Add(System.IO.Path.GetFileName(item.Name), item.Row.Type == 4 ? "OBJ" : "JSON",
                        item.Name + " · Planned if supported");
                foreach (var map in plan.Maps)
                    Add(System.IO.Path.GetFileName(map.Name), "Generated PNG", map.Name + " · " + map.Property +
                        (map.Channel == 'n' ? " · " + plan.Blue : ""));
                foreach (string note in plan.MapNotes) Add(note, "Map note", note);
                Add(Package.ZipPlan.ManifestName, "Generated");
                if (plan.Guide != null) Add(plan.Guide, "Generated");
            }
            if (plan.Excluded.Length != 0) Add("Excluded by you", null);
            foreach (var row in plan.Excluded)
                Add(Clean(package.DisplayName(row, file: true)) + (row.Kind == "DDS" ? ".dds" : ".bin"), "Restore",
                    $"#{row.Index} · Remove exclusion. Include this file when a selected model or material needs it.", row);
        }
        finally { contents.EndUpdate(); }
    }

    private void Toggle(int i)
    {
        if (busy || i < 0 || i >= shown.Count) return;
        var item = shown[i];
        if (!item.CanExport) { Message("No valid byte range to export.", true); return; }
        if (selected.Contains(item))
        {
            manual.Remove(item);
            if (item.Type == 2 || (item.Layer == "file" && item.Kind == "DDS")) excluded.Add(item);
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
        var first = top >= 0 && top < shown.Count ? shown[top] : null;
        if (anchor == null || picked != anchor) ShowImage(picked = null);
        matches = package.Rows.Where(r => Include(r) && (query.Length == 0 || Match(package.DisplayName(r)) ||
            Match(package.UsedBy(r)) || package.RelationshipDetails(r, false).Any(Match) || Match(r.Name) || Match(r.Kind) ||
            Match(TableType(r)) || Match(r.Sha256) || Match(r.PE?.Mvid) || Match(r.PE?.ModuleName) ||
            Match(r.Value("stored")) || Match(r.Value("context")) || Match(r.Value("path")) ||
            Match(r.Value("aiAssembly")) || Match(r.Value("aiVersion")) ||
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
        expand.Enabled = expandable.Count != 0;
        expand.Text = expandable.Count != 0 && expandable.IsSubsetOf(expanded) ? "Collapse All" : "Expand All";
        listing = true;
        try
        {
            grid.RowCount = 0;
            grid.RowCount = shown.Count;
            FitColumns();
            if (shown.Count > 0)
            {
                grid.CurrentCell = grid[1, anchor == null ? 0 : Math.Max(0, shown.IndexOf(anchor))];
                if (first != null)
                {
                    top = shown.IndexOf(first);
                    if (top < 0 && RecordOf(first) is Resource parentRow) top = shown.IndexOf(parentRow);
                    if (top >= 0) grid.FirstDisplayedScrollingRowIndex = top;
                }
            }
        }
        finally { listing = false; }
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
        r.Info.ContainsKey("content") || r.Info.ContainsKey("aiAssembly") ? Primary : Normal;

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
            _ when r.Info.ContainsKey("aiAssembly") => "External AI component",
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
            _ when r.Info.ContainsKey("aiAssembly") => "The GameObject declares this component. Its fields were read from the CRP.",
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
            Section("Linked resources");
            Put("Selecting a mesh includes confirmed materials and DDS across all uses. " +
                "Uncheck resources to exclude them from the ZIP.\n", Secondary);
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
        string resourceWarning = r.Warning ?? (partial != null && r != record && r.Layer == "object" && r.Kind == "UNRESOLVED"
            ? null : r.Value("warning"));
        Line("Warning", resourceWarning, true);
        if (record != null && record != r)
        {
            Line("Record error", record.Error, true);
            if (partial == null && record.Warning != resourceWarning) Line("Record warning", record.Warning, true);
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
            output += r.Type == 4 ? " + optional OBJ if supported" : " + optional material info (JSON) if supported";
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
        if (r.Value("aiAssembly") is string aiAssembly)
        {
            Line("Component type", r.Name);
            Line("Declared assembly", aiAssembly);
            Line("Declared version", r.Value("aiVersion"));
        }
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
                "aiAssembly" or "aiVersion" or "partialObject" or "unsupportedField" or "assetAddress") && !(description && pair.Key == "target") &&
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
            Package next;
            try { next = await Task.Run(() => Package.Open(path)); }
            catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or
                UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or
                OverflowException or System.Security.SecurityException)
            {
                Message("Could not open CRP. " + e.Message, true);
                return;
            }
            ShowImage(picked = null);
            grid.RowCount = 0;
            package = null;
            matches.Clear();
            shown.Clear();
            expanded.Clear();
            ClearSelection();
            plan = null;
            contents.Items.Clear();
            zipTab.Text = "ZIP Contents   (0)";
            View(details);
            start.Visible = false;
            tools.Visible = true;
            obj.Checked = json.Checked = maps.Checked = false;
            constant.Checked = true;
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
