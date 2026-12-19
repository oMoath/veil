using System.Linq;
using Veil.Presence;

namespace Veil.Chat;

internal enum ChatCommandKind
{
    Unknown,
    SetMode,
    EnableMasking,
    DisableMasking,
    Status,
    Repair,
    LobbyChatOn,
    LobbyChatOff,
    Help
}

/// <summary>A message sent to the Veil friend, e.g. "offline", "away", "repair", "مخفي".</summary>
internal sealed class ChatCommand
{
    private ChatCommand(ChatCommandKind kind, PresenceMode mode = PresenceMode.Offline)
    {
        Kind = kind;
        Mode = mode;
    }

    public ChatCommandKind Kind { get; }
    public PresenceMode Mode { get; }

    public const string HelpText =
        "Commands: online · away · mobile · offline · on (hide my real status) · off (show my real status) · " +
        "status · repair (reconnect chat) · lobby on / lobby off · help. " +
        "Arabic works too: اونلاين · بعيد · جوال · اوفلاين · حالتي · اصلاح";

    public static ChatCommand Parse(string text)
    {
        var normalized = text.Trim().TrimStart('/', '!', '.').Trim().ToLowerInvariant();
        normalized = string.Join(" ", normalized.Split(new[] { ' ', '\t', '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries));

        if (PresenceModes.TryParse(normalized, out var mode))
            return new ChatCommand(ChatCommandKind.SetMode, mode);

        switch (normalized)
        {
            case "on":
            case "enable":
            case "hide":
            case "تفعيل":
            case "تشغيل":
                return new ChatCommand(ChatCommandKind.EnableMasking);
            case "off":
            case "disable":
            case "real":
            case "ايقاف":
            case "إيقاف":
            case "تعطيل":
                return new ChatCommand(ChatCommandKind.DisableMasking);
            case "status":
            case "state":
            case "?":
            case "حالتي":
            case "الحالة":
            case "الحاله":
                return new ChatCommand(ChatCommandKind.Status);
            case "repair":
            case "fix":
            case "reconnect":
            case "اصلاح":
            case "إصلاح":
            case "صلح":
                return new ChatCommand(ChatCommandKind.Repair);
            case "lobby on":
            case "lobby chat on":
                return new ChatCommand(ChatCommandKind.LobbyChatOn);
            case "lobby off":
            case "lobby chat off":
                return new ChatCommand(ChatCommandKind.LobbyChatOff);
            case "help":
            case "commands":
            case "مساعدة":
            case "مساعده":
            case "الاوامر":
            case "الأوامر":
                return new ChatCommand(ChatCommandKind.Help);
        }

        // Be forgiving with sentences like "set me offline please".
        var words = normalized.Split(' ');
        foreach (var word in words.Reverse())
        {
            if (PresenceModes.TryParse(word, out mode))
                return new ChatCommand(ChatCommandKind.SetMode, mode);
        }

        return new ChatCommand(ChatCommandKind.Unknown);
    }
}
