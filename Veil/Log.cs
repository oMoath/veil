using System;
using System.Diagnostics;
using System.IO;

namespace Veil;

/// <summary>
///     Small thread-safe file logger. Chat traffic is only written with --verbose,
///     and anything that looks like a credential is never written.
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;

    public static bool Verbose { get; private set; }

    public static string FilePath => Path.Combine(AppInfo.DataDir, "veil.log");

    public static void Start(bool verbose)
    {
        Verbose = verbose;
        try
        {
            Directory.CreateDirectory(AppInfo.DataDir);
            var previous = Path.Combine(AppInfo.DataDir, "veil.previous.log");
            if (File.Exists(FilePath))
            {
                File.Copy(FilePath, previous, true);
            }

            var stream = new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(stream) { AutoFlush = true };
        }
        catch
        {
            // Another copy may hold the file; run without a log file.
        }

        Info($"{AppInfo.Title} starting (Windows {Environment.OSVersion.Version}).");
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message, Exception? error = null) =>
        Write("WARN", error is null ? message : $"{message}: {error}");

    public static void Error(string message, Exception? error = null) =>
        Write("FAIL", error is null ? message : $"{message}: {error}");

    /// <summary>Raw chat traffic, only kept when started with --verbose.</summary>
    public static void Traffic(string direction, string content)
    {
        if (!Verbose)
            return;

        var redacted = content.IndexOf("token", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       content.IndexOf("<auth", StringComparison.Ordinal) >= 0;
        Write("XMPP", $"{direction} {(redacted ? $"[{content.Length} chars redacted]" : content)}");
    }

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        Debug.WriteLine(line);
        lock (Gate)
        {
            try
            {
                _writer?.WriteLine(line);
            }
            catch
            {
                // Logging must never take the app down.
            }
        }
    }
}
