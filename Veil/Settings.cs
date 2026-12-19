using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Veil.Presence;

namespace Veil;

/// <summary>User settings, stored as %AppData%\Veil\settings.json.</summary>
internal sealed class Settings
{
    private static readonly object Gate = new();
    private static readonly string FilePath = Path.Combine(AppInfo.DataDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Game id launched without asking, or null to show the game picker.</summary>
    public string? DefaultGame { get; set; }

    /// <summary>"last" to restore the last status, or online / away / mobile / offline.</summary>
    public string StartupStatus { get; set; } = "last";

    public PresenceMode LastStatus { get; set; } = PresenceMode.Offline;

    /// <summary>Keep lobby / party / champion-select chat working while hidden.</summary>
    public bool LobbyChat { get; set; } = true;

    /// <summary>Detect a dead chat connection and force the Riot Client to reconnect.</summary>
    public bool AutoRepair { get; set; } = true;

    public bool Notifications { get; set; } = true;

    public bool IntroShown { get; set; }

    /// <summary>Optional override of the chat domain built into this copy of Veil.</summary>
    public string? CustomChatDomain { get; set; }

    /// <summary>Optional override of the certificate download URL built into this copy of Veil.</summary>
    public string? CustomCertificateUrl { get; set; }

    [JsonIgnore]
    public string? ChatDomain => string.IsNullOrWhiteSpace(CustomChatDomain) ? LoopbackDefaults.Domain : CustomChatDomain!.Trim();

    [JsonIgnore]
    public string? CertificateUrl => string.IsNullOrWhiteSpace(CustomCertificateUrl) ? LoopbackDefaults.CertificateUrl : CustomCertificateUrl!.Trim();

    public static Settings Current { get; private set; } = new();

    public PresenceMode ResolveStartupMode() =>
        PresenceModes.TryParse(StartupStatus, out var mode) ? mode : LastStatus;

    public static void Load()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath))
                    Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), JsonOptions) ?? new Settings();
            }
            catch (Exception e)
            {
                Log.Warn("settings.json is unreadable, using defaults", e);
                Current = new Settings();
            }
        }
    }

    /// <summary>Changes settings and saves them right away.</summary>
    public static void Update(Action<Settings> change)
    {
        lock (Gate)
        {
            change(Current);
            try
            {
                Directory.CreateDirectory(AppInfo.DataDir);
                var temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonOptions));
                if (File.Exists(FilePath))
                    File.Replace(temp, FilePath, null);
                else
                    File.Move(temp, FilePath);
            }
            catch (Exception e)
            {
                Log.Warn("Could not save settings", e);
            }
        }
    }
}
