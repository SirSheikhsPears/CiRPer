using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static CrpInspector.CiRPer;

namespace CrpInspector;

internal sealed class ZipContents : Panel
{
    private readonly ListBox contents = new() { Dock = DockStyle.Fill, DrawMode = DrawMode.OwnerDrawVariable,
        IntegralHeight = false, BackColor = Surface, ForeColor = Primary, BorderStyle = BorderStyle.None,
        AccessibleName = "ZIP contents", AccessibleDescription = "Enter previews a PNG. Space toggles a file or restores an exclusion." };
    private readonly Label zipName = new() { Dock = DockStyle.Top, Height = 40, AutoEllipsis = true,
        TextAlign = ContentAlignment.BottomLeft, UseMnemonic = false };
    private readonly Label planned = new() { Dock = DockStyle.Bottom, Height = 64, ForeColor = ZipWhite,
        Text = "Planned files", TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label totals = new() { Dock = DockStyle.Top, Height = 33, ForeColor = ZipMuted,
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ToolTip tip = new();
    private Package.ZipPlan plan;
    private Predicate<Resource> hidden;
    internal event Action<string, string, Resource> OutputChanged;
    internal event Action<string[], int> PreviewRequested;
    internal event Action<Resource> Restore, Dismiss;

    private sealed class ZipLine(string name, string kind, string note = null, Resource omitted = null,
        string path = null, string key = null, Resource original = null)
    {
        internal readonly string Name = name, Note = note, Path = path, Key = key ?? path;
        internal string Kind = kind;
        internal readonly Resource Omitted = omitted, Original = original;
        internal bool Png => Path?.EndsWith(".png", StringComparison.Ordinal) == true;
        public override string ToString() => Name + "  " + Kind;
    }

    internal void Configure(FontFamily family, Font heading, Predicate<Resource> hidden)
    {
        this.hidden = hidden;
        planned.Font = heading;
        var headingFamily = heading.FontFamily;
        contents.HandleCreated += (_, _) => SetWindowTheme(contents.Handle, "DarkMode_Explorer", null);
        Controls.AddRange(new Control[] { contents, planned, totals, zipName });
        var nameFont = new Font(headingFamily, 14.25f, FontStyle.Bold);
        var countFont = new Font(family, 11.25f);
        var listFont = new Font(family, 12);
        zipName.Font = nameFont;
        zipName.ForeColor = ZipWhite;
        totals.Font = countFont;
        contents.Font = listFont;
        var bold = new Font(headingFamily, 11, FontStyle.Bold);
        var small = new Font(family, 10);
        var text = ColorTranslator.FromHtml("#D6DCDF");
        var amber = ColorTranslator.FromHtml("#EFD3A0");
        var background = new SolidBrush(Surface);
        var rule = new Pen(ColorTranslator.FromHtml("#3C4346"));
        var edge = new Pen(ColorTranslator.FromHtml("#4A5054"));
        var button = new SolidBrush(ColorTranslator.FromHtml("#303437"));
        Disposed += (_, _) =>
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
        Rectangle RestoreBox(Rectangle r) => new(r.Right - Px(132), r.Top + 1, Px(96), r.Height - 3);
        Rectangle CloseBox(Rectangle r) => new(r.Right - Px(34), r.Top, Px(32), r.Height);
        Rectangle PreviewBox(Graphics g, Rectangle r, ZipLine line)
        {
            if (!line.Png) return Rectangle.Empty;
            int left = r.Left + Px(24);
            int w = TextRenderer.MeasureText(g, "Preview", small).Width + Px(8);
            int end = r.Right - TextRenderer.MeasureText(g, line.Kind, small).Width - Px(6);
            int x = Math.Min(left + TextRenderer.MeasureText(g, line.Name, contents.Font).Width, end - w);
            return new Rectangle(Math.Max(left, x), r.Top + 1, w, r.Height - 3);
        }
        void Preview(ZipLine line)
        {
            if (!Enabled || !line.Png) return;
            var files = contents.Items.Cast<ZipLine>().Where(x => x.Png).Select(x => x.Path).ToArray();
            int index = Array.IndexOf(files, line.Path);
            if (index >= 0) PreviewRequested?.Invoke(files, index);
        }
        contents.PreviewKeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) e.IsInputKey = true; };
        contents.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= contents.Items.Count) return;
            var line = (ZipLine)contents.Items[e.Index];
            var r = e.Bounds;
            var g = e.Graphics;
            g.FillRectangle(background, r);
            bool section = line.Name is "resources/" or "derived/";
            bool heading = line.Kind == null;
            bool indent = line.Key != null;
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
                TextRenderer.DrawText(g, "×", bold, CloseBox(r), Warning, flags | TextFormatFlags.HorizontalCenter);
                right = box.Left - Px(8);
            }
            else if (!heading)
            {
                TextRenderer.DrawText(g, line.Kind, small, r, ZipMuted, flags | TextFormatFlags.Right);
                right -= TextRenderer.MeasureText(g, line.Kind, small).Width + Px(6);
            }
            if (indent)
            {
                var check = new Rectangle(r.Left + 2, r.Top + (r.Height - Px(16)) / 2, Px(16), Px(16));
                if (plan.Omitted.Contains(line.Path)) ControlPaint.DrawBorder(g, check, Primary, ButtonBorderStyle.Solid);
                else ControlPaint.DrawMenuGlyph(g, check, MenuGlyph.Checkmark, Canvas, ReaderBlue);
            }
            int left = r.Left + Px(indent ? 24 : 2);
            if (line.Png)
            {
                var box = PreviewBox(g, r, line);
                g.FillRectangle(button, box);
                TextRenderer.DrawText(g, "Preview", small, box, ReaderBlue, flags | TextFormatFlags.HorizontalCenter);
                right = box.Left - Px(3);
            }
            if (right > left)
                TextRenderer.DrawText(g, line.Name, section || heading ? bold : contents.Font,
                    Rectangle.FromLTRB(left, r.Top, right, r.Bottom),
                    section ? ZipAccent : heading ? amber : indent || line.Omitted != null ? text : ZipWhite, flags);
            e.DrawFocusRectangle();
        };
        int RowAt(Point point, out Rectangle bounds)
        {
            int i = contents.IndexFromPoint(point);
            bounds = i >= 0 && i < contents.Items.Count ? contents.GetItemRectangle(i) : Rectangle.Empty;
            return bounds.Contains(point) ? i : -1;
        }
        contents.MouseMove += (_, e) =>
        {
            int i = RowAt(e.Location, out var bounds);
            var line = i < 0 ? null : (ZipLine)contents.Items[i];
            string help = line?.Note ?? "";
            if (tip.GetToolTip(contents) != help) tip.SetToolTip(contents, help);
            contents.Cursor = line?.Key != null || (line?.Omitted != null &&
                (RestoreBox(bounds).Contains(e.Location) || CloseBox(bounds).Contains(e.Location))) ? Cursors.Hand : Cursors.Default;
        };
        void Change(int index, bool dismiss = false)
        {
            if (!Enabled || index < 0 || index >= contents.Items.Count) return;
            var line = (ZipLine)contents.Items[index];
            if (line.Key != null) OutputChanged?.Invoke(line.Key, line.Path, line.Original);
            else if (line.Omitted != null)
            {
                if (dismiss) Dismiss?.Invoke(line.Omitted);
                else Restore?.Invoke(line.Omitted);
            }
        }
        contents.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            int i = RowAt(e.Location, out var bounds);
            if (i < 0) return;
            var line = (ZipLine)contents.Items[i];
            if (line.Png)
            {
                using var g = contents.CreateGraphics();
                if (PreviewBox(g, bounds, line).Contains(e.Location)) { Preview(line); return; }
            }
            if (((ZipLine)contents.Items[i]).Key != null || RestoreBox(bounds).Contains(e.Location)) Change(i);
            else if (CloseBox(bounds).Contains(e.Location)) Change(i, true);
        };
        contents.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Enter or Keys.Space)) return;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Enter && contents.SelectedItem is ZipLine { Png: true } line)
            { Preview(line); return; }
            Change(contents.SelectedIndex);
        };
    }

    internal void ShowPlan(Package.ZipPlan next, Package package, string filename, bool oneFile)
    {
        plan = next;
        if (!Visible && plan != null) return;
        bool sameRows = oneFile && planned.Visible == (plan.Count > 0);
        int selectedIndex = contents.SelectedIndex, top = contents.TopIndex;
        contents.BeginUpdate();
        try
        {
            if (!sameRows)
            {
                contents.Items.Clear();
                tip.SetToolTip(contents, "");
                contents.Cursor = Cursors.Default;
                if (!oneFile) zipName.Text = Clean(filename);
            }
            planned.Visible = plan?.Count > 0;
            planned.Invalidate();
            string originals = plan?.Saved.Count == 1 ? "1 original" : $"{plan?.Saved.Count:N0} originals";
            totals.Text = plan == null || plan.Count == 0 ? "No files selected for ZIP" :
                $"{originals}    ·    {plan.DerivedCount:N0} derived    ·    " +
                (plan.Guide == null ? "1 support file" : "2 support files");
            if (plan == null) return;
            string derived = plan.DerivedCount == 1 ? "1 file" : $"{plan.DerivedCount:N0} files";
            if (sameRows)
            {
                if (plan.Originals.Length != 0) ((ZipLine)contents.Items[0]).Kind = originals;
                if (plan.Derived.Count + plan.Maps.Count != 0)
                    ((ZipLine)contents.Items[plan.Originals.Length == 0 ? 0 : plan.Originals.Length + 1]).Kind = derived;
                contents.Invalidate();
                return;
            }
            void Add(string name, string kind, string note = null, Resource omitted = null,
                string path = null, string key = null, Resource original = null) =>
                contents.Items.Add(new ZipLine(name, kind, note, omitted, path, key, original));
            if (plan.Originals.Length != 0 || plan.Derived.Count != 0)
            {
                if (plan.Originals.Length != 0) Add("resources/", originals);
                foreach (var row in plan.Originals)
                {
                    string path = plan.Paths[row];
                    string kind = row.Type == 4 ? "Mesh" : row.Type == 2 ? "Material" :
                        row.Layer == "file" && row.Kind is ("DDS" or "PNG" or "JPEG") && package.ImageSuffix(row) == null
                            ? "BIN only" : LabelOf(row);
                    Add(System.IO.Path.GetFileName(path), kind, path + (plan.Manual.Contains(row) ? " · Selected" : " · Linked"), path: path, original: row);
                }
                if (plan.Derived.Count + plan.Maps.Count != 0)
                    Add("derived/", derived);
                foreach (var item in plan.Derived)
                    Add(System.IO.Path.GetFileName(item.Name), item.Row.Type == 4 ? "OBJ" : item.Row.Type == 2 ? "JSON" :
                    item.Name.EndsWith(".txt", StringComparison.Ordinal) ? "Skyve TXT" : "Terrain PNG",
                        item.Name + " · Planned if supported", path: item.Name, key: item.Key);
                foreach (var map in plan.Maps)
                    Add(map.Name.Substring("derived/".Length), plan.Conflicts?.Contains(map.Name) == true ? "Conflict" :
                        map.Channel == '*' ? "Full PNG" : "Map PNG", map.Name + " · " + (map.Property ?? "Full image") +
                        (map.Channel != 'n' ? "" : map.FromXY ? " · Z = f(X,Y)" : " · Z = 1"), path: map.Name, key: map.Key);
                if (plan.Conflicts?.Count > 0)
                    Add("Check each conflict to include it, then uncheck to omit", "Review", string.Join("\n", plan.Conflicts));
                for (int i = 0; i < plan.MapNotes.Count; i++)
                    if (plan.ExclusionNotes?.ContainsKey(i) != true)
                        Add(plan.MapNotes[i], "Map note", plan.MapNotes[i]);
                if (plan.ExclusionNotes != null)
                    foreach (var (image, other) in plan.ExclusionNotes.Values.Distinct())
                        if (other != null) Add($"DDS #{image.Index} · Using identical DDS #{other.Index}", "Map note");
                if (plan.Count != 0)
                {
                    Add(Package.ZipPlan.ManifestName, "Generated");
                    if (plan.Guide != null) Add(plan.Guide, "Generated");
                }
            }
            void Missing(string caption, HashSet<Resource> users)
            {
                string Model(Resource mesh) => $"#{mesh.Index} " + Clean(package.DisplayName(mesh));
                Add(caption, "Incomplete set", caption);
                if (users.Count == 0) return;
                var names = users.Select(Model).ToArray();
                string first = names[0];
                int shown = names.Length == 2 && first.Length + names[1].Length <= 32 ? 2 : 1;
                if (shown == 2) first += " · " + names[1];
                if (first.Length > 36) first = first.Substring(0, 36) + "…";
                Add("Used by " + first, names.Length > shown ? $"+{names.Length - shown} more" : "",
                    string.Join("\n", names, 0, Math.Min(names.Length, 8)));
                for (int i = 8; i < names.Length; i += 8)
                    Add(names[i], $"Models {i + 1}–{Math.Min(i + 8, names.Length)}",
                        string.Join("\n", names, i, Math.Min(names.Length - i, 8)));
            }
            foreach (var gap in plan.Gaps)
                if (gap.Key.Dds == null)
                {
                    string file = gap.Key.Map.Substring("derived/".Length);
                    string z = !file.EndsWith("_n.png", StringComparison.Ordinal) ? "" :
                        !plan.Constant || file.StartsWith("Z_from_XY/", StringComparison.Ordinal) ? "Z = f(X,Y) · " : "Z = 1 · ";
                    Missing("Omitted · " + z + file, gap.Value);
                }
            var gaps = plan.Excluded.Length == 0 || plan.Gaps.Count == 0 ? null :
                plan.Gaps.Where(g => g.Key.Dds != null).ToLookup(g => g.Key.Dds);
            bool heading = false;
            foreach (var row in plan.Excluded)
            {
                if (hidden(row) || gaps?.Contains(row) == true) continue;
                if (!heading) Add("Excluded by you", null);
                heading = true;
                Add(package.EntryName(row), "Restore",
                    $"#{row.Index} · Restore to export. × hides this notice only.", row);
            }
            if (gaps != null)
                foreach (var source in gaps)
                {
                    var dds = source.Key;
                    if (hidden(dds)) Add($"DDS #{dds.Index} · Restore via Use", "");
                    else Add($"DDS #{dds.Index} · Excluded by you", "Restore",
                        package.EntryName(dds) + " · Restore to export. × hides this notice only.", dds);
                    foreach (var group in source.GroupBy(g => g.Value, HashSet<Resource>.CreateSetComparer()))
                        Missing("Missing maps · " + string.Join(", ", group.Select(g => g.Key.Map)), group.Key);
                }
            if (selectedIndex >= 0 && selectedIndex < contents.Items.Count) contents.SelectedIndex = selectedIndex;
            if (top > 0 && top < contents.Items.Count) contents.TopIndex = top;
        }
        finally { contents.EndUpdate(); }
    }

}
