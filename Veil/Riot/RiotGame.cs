using System;
using System.Drawing;
using System.Linq;

namespace Veil.Riot;

/// <summary>Something Veil can launch through the Riot Client.</summary>
internal sealed class RiotGame
{
    public static readonly RiotGame[] All =
    {
        new("valorant", "VALORANT", "valorant", "valorant", "val"),
        new("league", "League of Legends", "league_of_legends", "lol", "lol", "league_of_legends"),
        new("tft", "Teamfight Tactics", "teamfighttactics", "tft", "teamfighttactics"),
        new("2xko", "2XKO", "lion", "lion", "lion"),
        new("lor", "Legends of Runeterra", "bacon", "lor", "runeterra", "bacon"),
        new("riotclient", "Riot Client only", null, "riot_client", "rc", "riot", "client")
    };

    private readonly string[] _aliases;

    private RiotGame(string id, string displayName, string? productId, string image, params string[] aliases)
    {
        Id = id;
        DisplayName = displayName;
        ProductId = productId;
        ImageName = image;
        _aliases = aliases;
    }

    public string Id { get; }
    public string DisplayName { get; }

    /// <summary>Riot Client --launch-product value, or null to open only the Riot Client.</summary>
    public string? ProductId { get; }

    public string ImageName { get; }

    public static RiotGame? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var key = name!.Trim().ToLowerInvariant();
        return All.FirstOrDefault(g => g.Id == key || g._aliases.Contains(key) ||
                                       string.Equals(g.DisplayName, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public Image? LoadImage()
    {
        using var stream = typeof(RiotGame).Assembly.GetManifestResourceStream($"Veil.games.{ImageName}.png");
        if (stream is null)
            return null;
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    public override string ToString() => DisplayName;
}
