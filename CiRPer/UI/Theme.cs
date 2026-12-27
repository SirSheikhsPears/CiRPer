using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CrpInspector;

internal sealed partial class CiRPer
{
    internal static readonly Color Canvas = ColorTranslator.FromHtml("#131415");
    internal static readonly Color Surface = ColorTranslator.FromHtml("#222527");
    internal static readonly Color Headings = ColorTranslator.FromHtml("#2C2F31");
    private static readonly Color Accent = ColorTranslator.FromHtml("#87DFCF");
    internal static readonly Color ReaderBlue = ColorTranslator.FromHtml("#72B6EF");
    internal static readonly Color Primary = ColorTranslator.FromHtml("#EEEEEE");
    private static readonly Color Secondary = ColorTranslator.FromHtml("#AAAAAA");
    internal static readonly Color ZipAccent = ColorTranslator.FromHtml("#8DDFCF");
    internal static readonly Color ZipMuted = ColorTranslator.FromHtml("#B0BAC1");
    internal static readonly Color ZipWhite = ColorTranslator.FromHtml("#F1F4F5");
    private static readonly Color Teal = ColorTranslator.FromHtml("#21665F");
    internal static readonly Color Warning = ColorTranslator.FromHtml("#F07860");
    private static readonly Color Normal = ColorTranslator.FromHtml("#79C784");
    private static readonly Color Attention = ColorTranslator.FromHtml("#E5B567");

    private static RichTextBox Readout() => new()
    {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true, BackColor = Surface,
        BorderStyle = BorderStyle.None, ScrollBars = RichTextBoxScrollBars.Vertical, WordWrap = true, ForeColor = Primary,
        DetectUrls = false, EnableAutoDragDrop = false
    };

    internal static Button ActionButton(string caption, Color color)
    {
        var button = new Button
        {
            Text = caption, AutoSize = true, FlatStyle = FlatStyle.Flat,
            BackColor = color, ForeColor = color == ReaderBlue ? Canvas : Primary, Padding = new Padding(8, 2, 8, 2),
            FlatAppearance = { BorderSize = 0 }, UseVisualStyleBackColor = false, Cursor = Cursors.Hand
        };
        button.Paint += (_, e) =>
        {
            if (button.Enabled) return;
            e.Graphics.Clear(color);
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, button.ClientRectangle,
                color == Accent || color == ReaderBlue ? Canvas : Secondary, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        return button;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int SetWindowTheme(IntPtr hwnd, string app, string classes);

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

}
