using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Veil.Presence;

namespace Veil.UI;

internal static class AppIcons
{
    private static readonly Dictionary<string, Icon> TrayCache = new();

    public static Icon App { get; } = LoadAppIcon();

    /// <summary>
    ///     The tray icon with a status dot: its color is the status your friends see.
    ///     A white dot means Veil is off (real status). A red ring means chat is disconnected.
    /// </summary>
    public static Icon Tray(PresenceMode mode, bool masking, bool chatDown)
    {
        var size = SystemInformation.SmallIconSize.Width;
        var key = $"{size}-{mode}-{masking}-{chatDown}";
        if (TrayCache.TryGetValue(key, out var cached))
            return cached;

        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (var baseIcon = new Icon(App, size, size))
            using (var baseImage = baseIcon.ToBitmap())
                g.DrawImage(baseImage, 0, 0, size, size);

            var dot = size * 0.5f;
            var x = size - dot;
            var y = size - dot;
            var ring = Math.Max(1.5f, size / 12f);
            var fill = masking ? mode.Color() : Color.White;

            using (var outline = new SolidBrush(Color.FromArgb(21, 23, 28)))
                g.FillEllipse(outline, x - ring, y - ring, dot + ring, dot + ring);
            using (var brush = new SolidBrush(fill))
                g.FillEllipse(brush, x, y, dot - ring, dot - ring);
            if (chatDown)
            {
                using var pen = new Pen(Theme.Danger, ring);
                g.DrawEllipse(pen, x - ring / 2, y - ring / 2, dot, dot);
            }
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            var icon = (Icon)temporary.Clone();
            TrayCache[key] = icon;
            return icon;
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static Icon LoadAppIcon()
    {
        using var stream = typeof(AppIcons).Assembly.GetManifestResourceStream("Veil.app.ico");
        return stream is null ? SystemIcons.Application : new Icon(stream);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
