using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Veil;

internal static class AppInfo
{
    public const string Name = "Veil";

    public static string Version
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version;
            return version is null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    public static string Title => $"{Name} {Version}";

    /// <summary>%AppData%\Veil, or the folder in the VEIL_DATA_DIR environment variable (portable use).</summary>
    public static readonly string DataDir =
        Environment.GetEnvironmentVariable("VEIL_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name);
}

/// <summary>
///     The loopback endpoint the Riot Client is pointed at for chat.
///     The Riot Client only accepts a chat server whose TLS certificate is publicly trusted, so the
///     chat proxy needs a real domain that resolves to 127.0.0.1 and a matching certificate.
///     Both are baked in at build time (VeilChatDomain / VeilCertificateUrl in Veil.csproj, or -p: on
///     the command line) and can be overridden per user in settings.json.
/// </summary>
internal static class LoopbackDefaults
{
    public static string? Domain { get; } = Metadata("VeilChatDomain");
    public static string? CertificateUrl { get; } = Metadata("VeilCertificateUrl");

    private static string? Metadata(string key)
    {
        var value = typeof(LoopbackDefaults).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }
}

/// <summary>An error whose message is meant to be shown to the user as-is.</summary>
internal sealed class UserFacingException : Exception
{
    public UserFacingException(string message) : base(message)
    {
    }
}
