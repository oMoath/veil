using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Veil.Net;

/// <summary>
///     The chat domain must resolve to 127.0.0.1. Some DNS providers (ISPs, school or work networks)
///     block that; Veil can fix it with a hosts-file entry.
/// </summary>
internal static class LoopbackDomain
{
    private static readonly Regex ValidDomain = new("^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$", RegexOptions.IgnoreCase);

    private static string HostsPath => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    public static bool Resolves(string domain)
    {
        try
        {
            return Dns.GetHostAddresses(domain).Any(IPAddress.IsLoopback);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Starts an elevated copy of Veil that adds the hosts entry. False if it failed or was cancelled.</summary>
    public static async Task<bool> FixWithElevationAsync(string domain)
    {
        try
        {
            var start = new ProcessStartInfo(Application.ExecutablePath, $"--add-hosts-entry {domain}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(start);
            if (process is null)
                return false;
            await Task.Run(() => process.WaitForExit(30_000)).ConfigureAwait(false);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            Log.Info("Hosts fix cancelled at the administrator prompt.");
            return false;
        }

        for (var i = 0; i < 5; i++)
        {
            if (Resolves(domain))
                return true;
            await Task.Delay(500).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>Runs in the elevated process. Returns the process exit code.</summary>
    public static int AddHostsEntry(string domain)
    {
        if (!ValidDomain.IsMatch(domain))
            return 2;

        try
        {
            var existing = File.Exists(HostsPath) ? File.ReadAllText(HostsPath) : string.Empty;
            var alreadyThere = existing
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split('#')[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                .Any(parts => parts.Length >= 2 && parts[0] == "127.0.0.1" &&
                              parts.Skip(1).Any(host => host.Equals(domain, StringComparison.OrdinalIgnoreCase)));

            if (!alreadyThere)
            {
                var prefix = existing.Length == 0 || existing.EndsWith("\n", StringComparison.Ordinal) ? "" : Environment.NewLine;
                File.AppendAllText(HostsPath, $"{prefix}127.0.0.1 {domain} # added by Veil{Environment.NewLine}");
            }

            using var flush = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
            flush?.WaitForExit(10_000);
            return 0;
        }
        catch
        {
            return 1;
        }
    }
}
