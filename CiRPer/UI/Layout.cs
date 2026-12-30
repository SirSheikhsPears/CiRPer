using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CrpInspector;

internal sealed partial class CiRPer
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHDefExtractIconW(string file, int index, uint flags, out IntPtr large, IntPtr small, uint size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyIcon(IntPtr icon);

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
            input.Click += async (_, _) =>
            {
                if (busy) return;
                if (caption == "Open ZIP") await LoadFile(true);
                else
                {
                    using var chooser = new FolderBrowserDialog { ShowNewFolderButton = false };
                    if (chooser.ShowDialog(this) == DialogResult.OK) await LoadFile(chooser.SelectedPath);
                }
            };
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
                files[0]?.Length > 3 && files[0][1] == ':' && files[0][2] == '\\' ? files[0] : null;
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
        var body = new Font(Font.FontFamily, 10);
        grid.Font = details.Font = results.Font = recordedSearch.Font = body;
        grid.ColumnHeadersDefaultCellStyle.Font = Font;
        Disposed += (_, _) => body.Dispose();
        BuildGrid();
        foreach (var control in new Control[] { header, details, search, filter, tools, options }.Concat(grid.Controls.OfType<ScrollBar>()))
            control.HandleCreated += (_, _) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        split.Panel1.Controls.Add(grid);
        split.Panel1.Controls.Add(tools);
        tools.Visible = false;
        var invite = new FlowLayoutPanel { Anchor = AnchorStyles.None, AutoSize = true, FlowDirection = FlowDirection.TopDown };
        invite.Controls.Add(new Label { Text = "Drop a CRP, ZIP or asset folder here", AutoSize = true, Anchor = AnchorStyles.None });
        var browse = ActionButton("Open CRP", ReaderBlue);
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
        var review = ActionButton("Review ZIP contents", ReaderBlue);
        review.Dock = DockStyle.Bottom;
        var detailPage = new Panel { Dock = DockStyle.Fill };
        detailPage.Controls.Add(details);
        detailPage.Controls.Add(recordedSearch);
        detailPage.Controls.Add(results);
        recordedSearch.TextChanged += (_, _) => { if (recordedSearch.Visible) FilterLists(); };
        results.MouseMove += (_, e) => results.Cursor =
            results.HitTest(e.Location).Location == TreeViewHitTestLocations.PlusMinus ? Cursors.Hand : Cursors.Default;
        detailPage.Controls.Add(sample);
        void PointDetails(Point p) => details.Cursor = DetailHit(p) >= 0 ? Cursors.Hand : Cursors.IBeam;
        details.MouseMove += (_, e) => PointDetails(e.Location);
        details.VScroll += (_, _) => PointDetails(details.PointToClient(Cursor.Position));
        details.HScroll += (_, _) => PointDetails(details.PointToClient(Cursor.Position));
        details.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || details.SelectionLength != 0) return;
            int pos = DetailHit(e.Location);
            if (pos >= 0) ToggleDetails(pos);
        };
        details.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None) return;
            e.SuppressKeyPress = true;
            ToggleDetails(details.SelectionStart);
        };
        void FitDetails(object sender, EventArgs e)
        {
            int height = Math.Max(0, detailPage.ClientSize.Height - review.Height);
            results.Height = height / 3;
            if (results.Visible) height -= results.Height + recordedSearch.Height;
            sample.Height = Math.Min(256, Math.Max(0, height / 2));
        }
        detailPage.SizeChanged += FitDetails;
        results.VisibleChanged += FitDetails;
        sample.Cursor = Cursors.Hand;
        sample.Click += (_, _) => OpenTexture();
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
        tabs.Font = tabFont;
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
        zip.Configure(family, tabFont, dismissed.Contains);
        zip.PreviewRequested += OpenTexture;
        zip.OutputChanged += ToggleOutput;
        zip.Restore += row => { if (row.CanExport && excluded.Remove(row)) { manual.Add(row); RebuildSelection(); } };
        zip.Dismiss += row => { dismissed.Add(row); ShowPlan(); };
        zip.DpiChangedAfterParent += (_, _) => ShowPlan();
        var info = new Label { Dock = DockStyle.Top, Height = 62, AutoEllipsis = true, UseMnemonic = false };
        var inspect = ActionButton("Inspect CRP", Accent);
        inspect.ForeColor = Canvas;
        inspect.Dock = DockStyle.Top;
        preview.Controls.Add(inspect);
        preview.Controls.Add(picture);
        preview.Controls.Add(info);
        split.Panel2.Controls.AddRange(new Control[] { detailPage, zip, preview, tabs, materialChoice, options });
        back.Dock = DockStyle.Left;
        back.Visible = saveBin.Visible = false;
        back.ForeColor = Accent;
        back.Click += (_, _) => FolderMode(true);
        saveBin.Dock = DockStyle.Right;
        saveBin.ForeColor = Canvas;
        saveBin.Click += async (_, _) => await SaveSample();
        summaryBar.Controls.AddRange(new Control[] { back, saveBin });
        header.BringToFront();
        folder = new FolderView(split, summaryBar, grid, tabFont);
        folder.Inspect += async target => await LoadFile(null, target);
        folder.SelectionChanged += SampleButton;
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
        details.DpiChangedAfterParent += (_, _) => { if (details.Visible && hasLinks) Describe(); };
        open.Click += async (_, _) => await LoadFile();
        export.Click += async (_, _) => await SaveZip();
        FormClosing += (_, e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        Disposed += (_, _) => viewer?.Dispose();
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
                if (!models && item.Layer == "terrain") IncludeLayer(item.Name);
                else if ((!models || (item.Layer == "record" && item.Type == 4)) && item.CanExport && !excluded.Contains(item))
                    manual.Add(item);
            RebuildSelection();
        }
        var choices = new ContextMenuStrip { Cursor = Cursors.Hand, BackColor = Surface, ForeColor = Primary, ShowImageMargin = false };
        choices.Items.Add("Select All Models", null, (_, _) => SelectMatches(true));
        choices.Items.Add("Select All Resources", null, (_, _) => SelectMatches(false));
        all.Disposed += (_, _) => choices.Dispose();
        all.Click += (_, _) =>
        {
            if (filter.SelectedItem is "All" && string.IsNullOrWhiteSpace(search.Text))
                choices.Show(all, 0, all.Height);
            else SelectMatches(false);
        };
        none.Click += (_, _) => { ClearSelection(); Replan(focus: world == null ? null : "add"); ShowImage(picked = null); };
        ResumeLayout(true);
        FitColumns();
        UpdateCount();
        Message("Offline   ·   Read-only CRP inspection   ·   Maximum file size 256 MiB");
    }

}
