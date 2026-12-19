using System;

namespace Veil;

/// <summary>
///     Command line:
///     Veil.exe [game] [--game id] [--patchline live] [--riot-client-params "..."] [--game-params "..."]
///              [--pick-game] [--verbose]
/// </summary>
internal sealed class LaunchOptions
{
    public string? Game { get; private set; }
    public bool ForceGamePicker { get; private set; }
    public string Patchline { get; private set; } = "live";
    public string? RiotClientParams { get; private set; }
    public string? GameParams { get; private set; }
    public bool Verbose { get; private set; }

    /// <summary>Internal: run elevated to add a hosts-file entry for this domain, then exit.</summary>
    public string? AddHostsEntry { get; private set; }

    public bool AllowsMultipleClients =>
        RiotClientParams?.IndexOf("allow-multiple-clients", StringComparison.OrdinalIgnoreCase) >= 0;

    public static LaunchOptions Parse(string[] args)
    {
        var options = new LaunchOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;

            switch (arg.ToLowerInvariant())
            {
                case "--game":
                case "--launch-game":
                    options.Game = Next();
                    break;
                case "--patchline":
                case "--game-patchline":
                    options.Patchline = Next() ?? "live";
                    break;
                case "--riot-client-params":
                    options.RiotClientParams = Next();
                    break;
                case "--game-params":
                    options.GameParams = Next();
                    break;
                case "--pick-game":
                    options.ForceGamePicker = true;
                    break;
                case "--verbose":
                    options.Verbose = true;
                    break;
                case "--add-hosts-entry":
                    options.AddHostsEntry = Next();
                    break;
                default:
                    if (!arg.StartsWith("-", StringComparison.Ordinal) && options.Game is null)
                        options.Game = arg;
                    break;
            }
        }

        return options;
    }
}
