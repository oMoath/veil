using System.Drawing;

namespace Veil.Presence;

/// <summary>How you appear to your friends.</summary>
internal enum PresenceMode
{
    Online,
    Away,
    Mobile,
    Offline
}

internal static class PresenceModes
{
    public static readonly PresenceMode[] All = { PresenceMode.Online, PresenceMode.Away, PresenceMode.Mobile, PresenceMode.Offline };

    /// <summary>The value Riot chat uses in &lt;show&gt; and in each game's &lt;st&gt;.</summary>
    public static string ShowValue(this PresenceMode mode) => mode switch
    {
        PresenceMode.Online => "chat",
        PresenceMode.Away => "away",
        PresenceMode.Mobile => "mobile",
        _ => "offline"
    };

    public static string Label(this PresenceMode mode) => mode switch
    {
        PresenceMode.Online => "Online",
        PresenceMode.Away => "Away",
        PresenceMode.Mobile => "Mobile",
        _ => "Offline"
    };

    public static Color Color(this PresenceMode mode) => mode switch
    {
        PresenceMode.Online => System.Drawing.Color.FromArgb(59, 214, 113),
        PresenceMode.Away => System.Drawing.Color.FromArgb(245, 184, 61),
        PresenceMode.Mobile => System.Drawing.Color.FromArgb(79, 163, 255),
        _ => System.Drawing.Color.FromArgb(138, 143, 152)
    };

    /// <summary>Accepts English and Arabic names, e.g. "offline", "اوفلاين", "مخفي".</summary>
    public static bool TryParse(string? text, out PresenceMode mode)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "online":
            case "اونلاين":
            case "أونلاين":
            case "متصل":
                mode = PresenceMode.Online;
                return true;
            case "away":
            case "afk":
            case "idle":
            case "بعيد":
                mode = PresenceMode.Away;
                return true;
            case "mobile":
            case "phone":
            case "جوال":
            case "موبايل":
                mode = PresenceMode.Mobile;
                return true;
            case "offline":
            case "invisible":
            case "hidden":
            case "اوفلاين":
            case "أوفلاين":
            case "مخفي":
            case "غير متصل":
                mode = PresenceMode.Offline;
                return true;
            default:
                mode = PresenceMode.Offline;
                return false;
        }
    }
}
