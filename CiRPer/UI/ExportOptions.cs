using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CrpInspector;

internal sealed partial class CiRPer
{
    private sealed class ExportOption : CheckBox
    {
        protected override Cursor DefaultCursor => Cursors.Hand;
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
                using var brush = new SolidBrush(Round ? Color.FromArgb(128, 128, 255) : Enabled ? ReaderBlue : Color.FromArgb(79, 79, 150));
                if (Round) { g.SmoothingMode = SmoothingMode.AntiAlias; g.FillEllipse(brush, box); }
                else g.FillRectangle(brush, box);
            }
            else
            {
                using var pen = new Pen(Round ? Color.FromArgb(128, 128, 255) : Enabled ? ZipMuted : Color.FromArgb(100, 107, 112), 1.5f * scale);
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
        export.AutoSize = false;
        bar.Controls.AddRange(new Control[] { obj, json, export, fbx, maps, constant, calculated });
        void Arrange()
        {
            int Px(int n) => (int)Math.Round(n * bar.DeviceDpi / 96.0);
            int TextWidth(string text) => TextRenderer.MeasureText(text, Font).Width;
            int row = Math.Max(Px(34), Font.Height + Px(8)), dy = row + Px(6);
            int a = Math.Max(Px(88), Px(25) + TextWidth(obj.Text));
            int b = Math.Max(Px(185), Px(25) + TextWidth(json.Text));
            int cw = TextWidth(constant.Text) + Px(31), zw = TextWidth(calculated.Text) + Px(26);
            int c = Math.Max(TextWidth(export.Text) + Px(20), cw + zw);
            int w = host.DisplayRectangle.Width;
            bool wide = w >= Px(62) + Math.Max(a, Px(104)) + Math.Max(b, Px(227)) + c;
            int x = wide ? Px(19) : Px(8), gap = wide ? Px(12) : Px(8), y = wide ? Px(18) : Px(6);
            if (wide) { a = Math.Max(a, Px(104)); b = Math.Max(b, Px(227)); }
            int mid = x + a + gap, end = wide ? mid + b + gap : x;
            int span = wide ? w - x - end : Math.Max(Math.Max(w - 2 * x, a + gap + b), c);
            int bottom = wide ? y : y + 2 * dy;
            bar.SuspendLayout();
            bar.AutoScrollPosition = Point.Empty;
            obj.SetBounds(x, y, a, row);
            fbx.SetBounds(x, y + dy, a, row);
            json.SetBounds(mid, y, b, row);
            maps.SetBounds(mid, y + dy, b, row);
            export.SetBounds(end, bottom, span, row);
            int normals = end + Math.Max(0, (span - cw - zw) / 2);
            constant.SetBounds(normals, bottom + dy, cw, row);
            calculated.SetBounds(normals + cw, bottom + dy, zw, row);
            int height = bottom + dy + row + y + (end + span > w ? SystemInformation.HorizontalScrollBarHeight : 0);
            bar.Height = Math.Min(height, Math.Max(row + Px(20), host.ClientSize.Height / 2));
            bar.ResumeLayout();
        }
        host.SizeChanged += (_, _) => Arrange();
        bar.DpiChangedAfterParent += (_, _) => Arrange();
        maps.CheckedChanged += (_, _) => Replan();
        constant.CheckedChanged += (_, _) => { if (maps.Checked) Replan(); };
        calculated.CheckedChanged += (_, _) => { if (maps.Checked) Replan(); };
        materialChoice.SelectionChangeCommitted += (_, _) => Replan(choice: materialChoice.SelectedIndex - 1);
        bar.HandleCreated += (_, _) => Arrange();
        return bar;
    }

}
