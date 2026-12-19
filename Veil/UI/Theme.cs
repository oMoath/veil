using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Veil.UI;

internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(21, 23, 28);
    public static readonly Color Surface = Color.FromArgb(31, 34, 41);
    public static readonly Color SurfaceHover = Color.FromArgb(40, 44, 53);
    public static readonly Color Border = Color.FromArgb(48, 53, 63);
    public static readonly Color Text = Color.FromArgb(236, 238, 241);
    public static readonly Color Muted = Color.FromArgb(150, 157, 168);
    public static readonly Color Accent = Color.FromArgb(79, 140, 255);
    public static readonly Color Good = Color.FromArgb(59, 214, 113);
    public static readonly Color Warning = Color.FromArgb(245, 184, 61);
    public static readonly Color Danger = Color.FromArgb(255, 93, 93);

    public static readonly Font Body = new("Segoe UI", 9.5f);
    public static readonly Font Small = new("Segoe UI", 8.5f);
    public static readonly Font Section = new("Segoe UI Semibold", 8f);
    public static readonly Font ButtonFont = new("Segoe UI Semibold", 9.5f);
    public static readonly Font Title = new("Segoe UI Semibold", 15f);

    public static void ApplyToForm(Form form)
    {
        form.BackColor = Background;
        form.ForeColor = Text;
        form.Font = Body;
        form.Icon = AppIcons.App;
        form.HandleCreated += (_, _) => UseDarkTitleBar(form.Handle);
    }

    public static Label SectionLabel(string text) => new()
    {
        Text = text.ToUpperInvariant(),
        Font = Section,
        ForeColor = Muted,
        AutoSize = true,
        Margin = new Padding(0, 18, 0, 6)
    };

    public static Label MutedLabel(string text) => new()
    {
        Text = text,
        Font = Small,
        ForeColor = Muted,
        AutoSize = true,
        Margin = new Padding(0, 2, 0, 0)
    };

    public static Button FlatButton(string text, EventHandler onClick, bool primary = false)
    {
        var button = new Button
        {
            Text = text,
            Font = ButtonFont,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12, 5, 12, 5),
            Margin = new Padding(0, 0, 8, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Surface,
            ForeColor = primary ? Color.White : Text,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Light(Accent, 0.1f) : SurfaceHover;
        button.FlatAppearance.MouseDownBackColor = primary ? ControlPaint.Dark(Accent, 0.05f) : Border;
        button.Click += onClick;
        return button;
    }

    public static CheckBox Toggle(string text, Action<bool> onChange)
    {
        var box = new CheckBox
        {
            Text = text,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            ForeColor = Text,
            Margin = new Padding(0, 6, 0, 0),
            Cursor = Cursors.Hand
        };
        box.FlatAppearance.BorderColor = Muted;
        box.FlatAppearance.CheckedBackColor = Accent;
        box.CheckedChanged += (_, _) =>
        {
            if (box.Tag is not "updating")
                onChange(box.Checked);
        };
        return box;
    }

    /// <summary>Sets a checkbox without firing its change handler.</summary>
    public static void SetQuietly(CheckBox box, bool value)
    {
        if (box.Checked == value)
            return;
        box.Tag = "updating";
        box.Checked = value;
        box.Tag = null;
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color Blend(Color a, Color b, float amount) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * amount),
        (int)(a.G + (b.G - a.G) * amount),
        (int)(a.B + (b.B - a.B) * amount));

    private static void UseDarkTitleBar(IntPtr handle)
    {
        try
        {
            var on = 1;
            if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref on, sizeof(int)); // older Windows 10 builds
        }
        catch
        {
            // Not supported: keep the default title bar.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
