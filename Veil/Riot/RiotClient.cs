using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Veil.Riot;

internal static class RiotClient
{
    private const string ServicesProcess = "RiotClientServices";

    /// <summary>Riot Client and game processes that must be closed before Veil can take over chat.</summary>
    private static readonly string[] ProcessNames =
    {
        ServicesProcess, "Riot Client", "RiotClientUx", "RiotClientUxRender",
        "LeagueClient", "LeagueClientUx", "LeagueClientUxRender", "League of Legends",
        "VALORANT", "VALORANT-Win64-Shipping",
        "LoR"
    };

    public static bool IsRunning() => ProcessNames.Any(name => Process.GetProcessesByName(name).Any());

    /// <summary>Closes the Riot Client and its games. Throws a user-facing error if Windows refuses.</summary>
    public static void CloseAll()
    {
        foreach (var process in ProcessNames.SelectMany(Process.GetProcessesByName))
        {
            using (process)
            {
                try
                {
                    if (process.HasExited)
                        continue;
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch (Win32Exception e) when (e.NativeErrorCode == 5)
                {
                    throw new UserFacingException(
                        "Windows didn't allow Veil to close the Riot Client. Close it yourself (or run Veil as administrator) and try again.");
                }
                catch (InvalidOperationException)
                {
                    // Already gone.
                }
            }
        }
    }

    /// <summary>Finds RiotClientServices.exe, or null if the Riot Client isn't installed.</summary>
    public static string? FindExecutable()
    {
        var candidates = new List<string?>();
        var installs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Riot Games", "RiotClientInstalls.json");

        try
        {
            if (File.Exists(installs))
            {
                // The Riot Client sometimes corrupts this file; fall through to the default paths if so.
                var data = JsonNode.Parse(File.ReadAllText(installs));
                candidates.Add(data?["rc_default"]?.ToString());
                candidates.Add(data?["rc_live"]?.ToString());
                candidates.Add(data?["rc_beta"]?.ToString());
            }
        }
        catch (Exception e)
        {
            Log.Warn($"Could not read {installs}: {e.Message}");
        }

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            candidates.Add(Path.Combine(drive.RootDirectory.FullName, "Riot Games", "Riot Client", ServicesProcess + ".exe"));

        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path));
    }

    public static void Launch(string clientPath, string configUrl, RiotGame game, LaunchOptions options)
    {
        var arguments = $"--client-config-url=\"{configUrl}\"";
        if (game.ProductId is not null)
            arguments += $" --launch-product={game.ProductId} --launch-patchline={options.Patchline} --allow-direct-launch";
        if (options.RiotClientParams is not null)
            arguments += $" {options.RiotClientParams}";
        if (options.GameParams is not null)
            arguments += $" -- {options.GameParams}";

        Log.Info($"Launching Riot Client: {arguments}");
        using var _ = Process.Start(new ProcessStartInfo(clientPath, arguments) { UseShellExecute = false });
    }

    /// <summary>
    ///     Calls <paramref name="onExit" /> once the Riot Client has closed for good. The Riot Client
    ///     sometimes restarts itself, so it has to stay gone for a few seconds before that counts.
    /// </summary>
    public static async Task WatchUntilExitAsync(Action onExit, CancellationToken token)
    {
        var seen = false;
        var missingChecks = 0;
        var started = DateTime.UtcNow;

        while (!token.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);

            var running = Process.GetProcessesByName(ServicesProcess);
            var alive = running.Length > 0;
            foreach (var process in running)
                process.Dispose();

            if (alive)
            {
                seen = true;
                missingChecks = 0;
                continue;
            }

            // Give the client up to two minutes to show up at all (slow disks, updates).
            if (!seen && DateTime.UtcNow - started < TimeSpan.FromMinutes(2))
                continue;

            if (++missingChecks >= 2)
            {
                Log.Info("Riot Client has exited.");
                onExit();
                return;
            }
        }
    }
}
