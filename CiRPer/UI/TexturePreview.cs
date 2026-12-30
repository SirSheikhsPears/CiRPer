using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using static CrpInspector.CiRPer;

namespace CrpInspector;

internal sealed class TexturePreview : Form
{
    private readonly Action<int> navigate;
    private readonly Button minus = ActionButton("−", Headings), plus = ActionButton("+", Headings);
    private readonly Button previous = ActionButton("Previous Texture", Headings), next = ActionButton("Next Texture", Headings);
    private readonly Label percent = new() { TextAlign = ContentAlignment.MiddleCenter };
    private Bitmap image;
    private Font barFont;
    private Size resolution;
    private Point drag;
    private PointF pan;
    private float zoom; // Zero means Fit.
    internal bool HasImage => image != null;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(IntPtr window);

    internal TexturePreview(Icon icon, Size size, Action<int> navigate)
    {
        this.navigate = navigate;
        Text = "Texture Preview";
        Icon = icon;
        BackColor = Canvas;
        ForeColor = Primary;
        DoubleBuffered = ResizeRedraw = true;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        var screen = Screen.FromPoint(Cursor.Position);
        var work = screen.WorkingArea;
        Location = work.Location;
        minus.AutoSize = plus.AutoSize = previous.AutoSize = next.AutoSize = false;
        minus.Padding = plus.Padding = previous.Padding = next.Padding = System.Windows.Forms.Padding.Empty;
        Controls.AddRange(new Control[] { minus, percent, plus, previous, next });
        previous.Click += (_, _) => navigate(-1);
        next.Click += (_, _) => navigate(1);
        minus.Click += (_, _) => Zoom(0.8f, Center);
        plus.Click += (_, _) => Zoom(1.25f, Center);
        int dpi = Environment.OSVersion.Version.Build >= 14393 ? (int)GetDpiForWindow(Handle) : DeviceDpi;
        Toolbar(dpi);
        int height = (int)Math.Round(screen.Bounds.Height * 5.0 / 7);
        int area = Math.Max(1, height - (Height - ClientSize.Height) - percent.Height);
        int width = Math.Max(5 * percent.Height, (int)Math.Round((double)area * size.Width / size.Height));
        width = Math.Min(work.Width, width + Width - ClientSize.Width);
        SetBounds(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2, width, height);
        Disposed += (_, _) => { image?.Dispose(); barFont.Dispose(); };
    }

    private void Toolbar(int dpi)
    {
        int side = Math.Max(24, 34 * dpi / 96);
        var prior = barFont;
        minus.Font = plus.Font = percent.Font = previous.Font = next.Font = barFont = new Font("Segoe UI", 13f * dpi / 96, GraphicsUnit.Pixel);
        prior?.Dispose();
        minus.SetBounds(0, 0, side, side);
        percent.SetBounds(side, 0, 3 * side, side);
        plus.SetBounds(4 * side, 0, side, side);
        previous.SetBounds(5 * side, 0, 4 * side, side);
        next.SetBounds(9 * side, 0, 4 * side, side);
        MinimumSize = SizeFromClientSize(new Size(next.Right, 2 * side));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x02E0) // WM_DPICHANGED, suggested outer rectangle in physical pixels
        {
            Toolbar(m.WParam.ToInt32() & 65535);
            if (WindowState == FormWindowState.Normal)
            {
                var rect = new int[4];
                Marshal.Copy(m.LParam, rect, 0, 4);
                Bounds = Rectangle.FromLTRB(rect[0], rect[1], rect[2], rect[3]);
            }
            Invalidate();
            return;
        }
        base.WndProc(ref m);
    }

    internal void BeginImage()
    {
        image?.Dispose();
        image = null;
        Text = "Texture Preview";
        previous.Enabled = next.Enabled = false;
        percent.Text = "…";
        Invalidate();
    }

    internal void Display(Bitmap result, string name, bool canGoBack, bool canGoForward, bool sameMap = false)
    {
        image = result;
        Text = result?.Tag is Size size ? $"{name} · {size.Width} × {size.Height} — Texture Preview" : name + " · Unavailable";
        previous.Enabled = canGoBack;
        next.Enabled = canGoForward;
        if (image == null) percent.Text = "Unavailable";
        else if (image.Size != resolution)
        {
            if (sameMap && !resolution.IsEmpty) zoom *= (float)resolution.Width / image.Width;
            else { zoom = 0; pan = PointF.Empty; }
            resolution = image.Size;
        }
        Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData is not (Keys.Left or Keys.Right)) return base.ProcessCmdKey(ref msg, keyData);
        navigate(keyData == Keys.Left ? -1 : 1);
        return true;
    }

    private Point Center => new(ClientSize.Width / 2, (ClientSize.Height + percent.Height) / 2);
    private float Ratio => zoom > 0 ? zoom : Fit;
    private float Fit => Math.Min((float)ClientSize.Width / resolution.Width,
        (float)Math.Max(1, ClientSize.Height - percent.Height) / resolution.Height);

    private void Zoom(float factor, Point anchor)
    {
        if (image == null || Ratio <= 0) return;
        float prior = Ratio;
        zoom = Math.Max(0.001f, Math.Min(Math.Max(32, 4 * Fit), prior * factor));
        float k = zoom / prior;
        pan.X = pan.X * k + (anchor.X - Center.X) * (1 - k);
        pan.Y = pan.Y * k + (anchor.Y - Center.Y) * (1 - k);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e) => Zoom((float)Math.Pow(1.25, e.Delta / 120.0), e.Location);

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || image == null) return;
        zoom = zoom == 0 ? 1 : 0;
        pan = PointF.Empty;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) drag = e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!Capture || e.Button != MouseButtons.Left || image == null) return;
        pan.X += e.X - drag.X;
        pan.Y += e.Y - drag.Y;
        drag = e.Location;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (image == null || ClientSize.Height <= percent.Height) return;
        float k = Ratio;
        percent.Text = (zoom == 0 ? "Fit " : "") + k.ToString("0.#%");
        float w = resolution.Width * k, h = resolution.Height * k;
        float x = Center.X + pan.X - w / 2, y = Center.Y + pan.Y - h / 2;
        if (k == 1) { x = (float)Math.Round(x); y = (float)Math.Round(y); }
        e.Graphics.SetClip(new Rectangle(0, percent.Height, ClientSize.Width, ClientSize.Height - percent.Height));
        e.Graphics.InterpolationMode = w >= image.Width ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        e.Graphics.DrawImage(image, new RectangleF(x, y, w, h), new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel);
    }
}
