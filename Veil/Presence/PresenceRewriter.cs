using System.Linq;
using System.Xml.Linq;

namespace Veil.Presence;

/// <summary>
///     Turns the Riot Client's real presence into the one your friends should see.
///     It works on every game the same way: each Riot game reports itself as a child of
///     &lt;games&gt; (league_of_legends, valorant, bacon, lion, keystone, ...), so new games
///     are covered without changes here.
/// </summary>
internal static class PresenceRewriter
{
    private const string LeagueKey = "league_of_legends";

    public static XElement Apply(XElement original, PresenceMode mode)
    {
        var presence = new XElement(original);
        var games = presence.Element("games");

        switch (mode)
        {
            case PresenceMode.Online:
                // Keep "in game" (dnd) so friends see you're busy; otherwise appear available.
                var inGame = (string?)presence.Element("show") == "dnd";
                SetShow(presence, inGame ? "dnd" : "chat");
                SetGameStates(games, state => state == "dnd" ? "dnd" : "chat");
                break;

            case PresenceMode.Away:
                SetShow(presence, "away");
                SetGameStates(games, _ => "away");
                break;

            case PresenceMode.Mobile:
                SetShow(presence, "mobile");
                presence.Element("status")?.Remove();
                if (games is not null)
                {
                    foreach (var game in games.Elements().Where(g => g.Name.LocalName != LeagueKey).ToList())
                        game.Remove();

                    var league = games.Element(LeagueKey);
                    if (league is not null)
                    {
                        league.Element("p")?.Remove();
                        league.Element("m")?.Remove();
                        league.Element("st")?.SetValue("mobile");
                    }
                }

                break;

            default:
                SetShow(presence, "offline");
                presence.Element("status")?.Remove();
                games?.RemoveNodes();
                break;
        }

        return presence;
    }

    private static void SetShow(XElement presence, string value)
    {
        var show = presence.Element("show");
        if (show is null)
            presence.AddFirst(new XElement("show", value));
        else
            show.Value = value;
    }

    private static void SetGameStates(XElement? games, System.Func<string, string> map)
    {
        if (games is null)
            return;

        foreach (var state in games.Elements().Select(g => g.Element("st")).Where(st => st is not null))
            state!.Value = map(state.Value);
    }
}
