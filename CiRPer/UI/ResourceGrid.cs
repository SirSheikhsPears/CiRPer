using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CrpInspector;

internal sealed partial class CiRPer
{
    private Resource CurrentRow => grid.CurrentCell?.RowIndex is int i && i >= 0 && i < shown.Count ? shown[i] : null;

    private readonly Dictionary<Resource, Resource> hiddenIssues = new();
    private int pngWidth;
    private const TextFormatFlags BadgeFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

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
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Use", ThreeState = false,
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
                0 => row.Layer == "terrain" ? UsesLayer(row.Name) : selected.Contains(row),
                1 => Prefix(row) + Clean(package.DisplayName(row)),
                2 => TableType(row),
                3 => Clean(package.UsedBy(row)),
                4 => row.Sha256 != null || row.Layer == "terrain" ? row.Size.ToString("N0") : "—",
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
            if (e.RowIndex < 0 || e.ColumnIndex != 0 || package == null || e.RowIndex >= shown.Count) return;
            var cell = e.CellBounds;
            int size = Math.Min((int)Math.Round(18 * e.Graphics.DpiY / 96f), Math.Min(cell.Width, cell.Height) - 4);
            if (size < 4) return;
            var box = new Rectangle(cell.X + 4, cell.Y + (cell.Height - size) / 2, size, size);
            e.Paint(e.ClipBounds, e.PaintParts & ~DataGridViewPaintParts.ContentForeground);
            if ((e.State & DataGridViewElementStates.Selected) != 0)
                using (var mark = new SolidBrush(ReaderBlue)) e.Graphics.FillRectangle(mark, cell.X, cell.Y, 3, cell.Height - 1);
            if (e.Value is true)
                ControlPaint.DrawMenuGlyph(e.Graphics, box, MenuGlyph.Checkmark, Canvas, ReaderBlue);
            else
                ControlPaint.DrawBorder(e.Graphics, box, Primary, ButtonBorderStyle.Solid);
            var row = shown[e.RowIndex];
            if (row.Layer is "file" or "record")
            {
                int x = box.Right + 8 * grid.DeviceDpi / 96;
                if (markedPng.Contains(row))
                {
                    TextRenderer.DrawText(e.Graphics, "● PNG", grid.Font,
                        Rectangle.FromLTRB(x, cell.Top, cell.Right, cell.Bottom), ReaderBlue, BadgeFlags);
                    x += pngWidth + 3 * grid.DeviceDpi / 96;
                }
                if (markedDds.Contains(row))
                    TextRenderer.DrawText(e.Graphics, "● DDS", grid.Font,
                        Rectangle.FromLTRB(x, cell.Top, cell.Right, cell.Bottom), ReaderBlue, BadgeFlags);
            }
            int priority = hiddenIssues.TryGetValue(row, out var child) ? Math.Max(row.Priority, child.Priority) : row.Priority;
            if (priority != 0)
            {
                int width = 24 * grid.DeviceDpi / 96;
                DrawIssue(e.Graphics, new Rectangle(cell.Right - width, cell.Y, width, cell.Height), grid.Font, priority == 2);
            }
            e.Handled = true;
        };
        void Pick()
        {
            if (listing || busy || package == null) return;
            picked = grid.CurrentCell?.Selected == true ? CurrentRow : null;
            ShowImage(details.Visible ? picked : null);
        }
        grid.CurrentCellChanged += (_, _) =>
        {
            if (listing) return;
            if (details.Visible) Describe();
            else if (detailOwner != CurrentRow) detailOwner = null;
            Pick();
        };
        grid.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || busy) return;
            Pick();
            if (e.ColumnIndex > 0 && !details.Visible) View(details);
        };
        grid.SelectionChanged += (_, _) =>
        {
            if (listing || busy) return;
            if (grid.SelectedRows.Count == 0) ShowImage(picked = null);
            else if (grid.Focused) Pick();
        };
        int ActionAt(DataGridViewCellMouseEventArgs e)
        {
            if (busy || e.RowIndex < 0 || e.RowIndex >= shown.Count || e.X < 0) return -1;
            var row = shown[e.RowIndex];
            if (e.ColumnIndex == 0 && e.X < 18 * grid.DeviceDpi / 96 + 8)
                return 0;
            return e.ColumnIndex == 1 && e.X < 26 * grid.DeviceDpi / 96 && row.Layer == "record" &&
                row.Index is int id && expandable.Contains(id) ? 1 : -1;
        }
        grid.CellMouseMove += (_, e) => grid.Cursor = ActionAt(e) switch
        {
            1 => Cursors.Hand,
            0 when shown[e.RowIndex].CanExport || shown[e.RowIndex].Layer == "terrain" => Cursors.Hand,
            _ => Cursors.Default
        };
        grid.CellMouseLeave += (_, _) => grid.Cursor = Cursors.Default;
        grid.CellMouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            int action = ActionAt(e);
            if (action < 0) return;
            if (action == 0) { Toggle(e.RowIndex); return; }
            var row = shown[e.RowIndex];
            int id = row.Index.Value;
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
        pngWidth = TextRenderer.MeasureText("● PNG", grid.Font, Size.Empty, BadgeFlags).Width;
        int ddsWidth = TextRenderer.MeasureText("● DDS", grid.Font, Size.Empty, BadgeFlags).Width;
        grid.Columns[0].MinimumWidth = 4 + (int)Math.Round(18 * grid.DeviceDpi / 96.0) +
            2 * (8 * grid.DeviceDpi / 96) + pngWidth + 3 * grid.DeviceDpi / 96 + ddsWidth + 24 * grid.DeviceDpi / 96;
        int space = TextRenderer.MeasureText("0000000000", grid.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        for (int i = 1; i < grid.Columns.Count; i++)
            grid.Columns[i].HeaderCell.Style.Padding = grid.Columns[i].DefaultCellStyle.Padding = new Padding(0, 0, space, 0);
        grid.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
    }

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
        "terrain" => "PNG (generated)",
        "record" when r == package.world?.Source => package.world.Card.Kind + " simulation data",
        "record" when r.Value("partialObject") is string identity => identity,
        "record" when r.Kind == "ColossalFramework.Importers.Image" => "Image (serialized)",
        "record" when r.Kind is "Mesh" or "Material" or "Texture2D" => LabelOf(r) + " (serialized)",
        "file" when r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP" =>
            r.Kind + " (image)" + (r.Protected ? " · Protected" : !r.CanExport ? " · No valid range" : package.ImageSuffix(r) == null ? " · BIN only" : ""),
        _ => LabelOf(r)
    };

    private void ShowRows(Resource anchor = null, string focus = null)
    {
        if (package == null) return;
        string query = search.Text.Trim();
        bool Match(string s) => s?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        bool Include(Resource r) => filter.SelectedItem switch
        {
            "Needs review" => r.Priority != 0,
            "Meshes" => r.Layer == "record" && r.Type == 4,
            "Materials" => r.Layer == "record" && r.Type == 2,
            "Textures" => (r.Layer == "record" && (r.Type == 3 || package.TextureImage(r) != null)) ||
                (r.Layer == "file" && r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP"),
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
        var source = package.world?.Source;
        bool Duplicate(Resource r) => source != null && r.Index == source.Index && r.Kind == "UNKNOWN" &&
            r.Layer == "metadata" && r.Offset == source.Offset && r.Size == source.Size && r.Priority == 0;
        matches = package.Rows.Where(r => !Duplicate(r) && Include(r) && (query.Length == 0 || Match(package.DisplayName(r)) ||
            Match(package.UsedBy(r)) || package.RelationshipDetails(r, false).Any(Match) || Match(r.Name) || Match(r.Kind) ||
            Match(TableType(r)) || Match(r.Sha256) || Match(r.PE?.Mvid) || Match(r.PE?.ModuleName) ||
            Match(r.Value("stored")) || Match(r.Value("context")) || Match(r.Value("path")) ||
            Match(r.Value("aiAssembly")) || Match(r.Value("aiVersion")) ||
            Match(r.Value("key")) || (r.Value("roadBuilderNames") == "True" && Match("Road Builder")))).ToList();
        if (package.world is Package.World map && filter.SelectedItem is "All" or "Textures")
            foreach (string name in Package.Layers)
                if (map.Files.TryGetValue(name, out var bytes) && (Match(name) || Match("PNG (generated)")))
                    matches.Add(anchor?.Layer == "terrain" && anchor.Name == name ? anchor :
                        new Resource { Layer = "terrain", Kind = "PNG", Name = name, Size = bytes.Length });
        // Keep direct search hits and safety filters flat, even when their parent is absent.
        shown = matches;
        expandable.Clear();
        hiddenIssues.Clear();
        if (query.Length == 0 && filter.SelectedItem is "All" or "Textures" or "Metadata")
        {
            int? parent = null;
            shown = new List<Resource>(matches);
            shown.RemoveAll(r =>
            {
                if (r.Layer == "record") { parent = r.Index; return false; }
                if (!parent.HasValue || r.Index != parent) return false;
                expandable.Add(parent.Value);
                if (expanded.Contains(parent.Value)) return false;
                var record = package.Records[parent.Value];
                if (r.Priority != 0 && (!hiddenIssues.TryGetValue(record, out var other) || other.Priority < r.Priority))
                    hiddenIssues[record] = r;
                return true;
            });
        }
        visibleImages.Clear();
        foreach (var row in shown)
            if (row.Layer == "file") visibleImages.Add(row);
        MarkOutputs();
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
        if (details.Visible) Describe(focus);
        else if (detailOwner != CurrentRow) detailOwner = null;
        UpdateCount();
    }

}
