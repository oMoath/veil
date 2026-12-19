using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Veil.Chat;

/// <summary>
///     A friend called "Veil" that only exists inside your own Riot Client. It is added to your
///     friends list, shows up as online in every game, and turns the messages you send it into commands.
///     Nothing addressed to it ever reaches Riot's servers.
/// </summary>
internal sealed class CompanionBot
{
    public const string Puuid = "c6d2b8f4-3a1e-4b7d-9f50-7e2a14c9d3b8";
    public const string Jid = Puuid + "@eu1.pvp.net";
    public const string RosterNamespace = "jabber:iq:riotgames:roster";
    private const string FullJid = Jid + "/RC-Veil";

    // The leading tab sorts the entry to the top of the friends list.
    private const string NameXml = "&#9;Veil";
    private const string Tagline = "ctrl";

    private static readonly string RosterItemXml =
        $"<item jid='{Jid}' name='{NameXml}' subscription='both' puuid='{Puuid}'>" +
        "<group priority='9999'>Veil</group>" +
        "<state>online</state>" +
        $"<id name='{NameXml}' tagline='{Tagline}'/>" +
        $"<lol name='{NameXml}'/>" +
        $"<platforms><riot name='{NameXml}' tagline='{Tagline}'/></platforms>" +
        "</item>";

    private readonly Func<string, Task> _sendToClient;
    private string? _valorantVersion;

    public CompanionBot(Func<string, Task> sendToClient) => _sendToClient = sendToClient;

    public bool InRoster { get; private set; }

    public static bool IsBotJid(string? jid) =>
        jid is not null &&
        (jid.Equals(Jid, StringComparison.OrdinalIgnoreCase) ||
         jid.StartsWith(Jid + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    ///     Adds the bot to the roster result the server sends after login.
    ///     Returns the modified stanza, or null if this stanza is not the roster.
    /// </summary>
    public string? TryInjectIntoRoster(string iqText)
    {
        var iq = StanzaXml.TryParse(iqText);
        if (iq is null || (string?)iq.Attribute("type") != "result")
            return null;

        XNamespace ns = RosterNamespace;
        var query = iq.Element(ns + "query");
        if (query is null)
            return null;

        InRoster = true;

        // Prefer inserting text so the rest of the roster stays byte-for-byte identical.
        foreach (var marker in new[] { $"<query xmlns='{RosterNamespace}'>", $"<query xmlns=\"{RosterNamespace}\">" })
        {
            var index = iqText.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0)
                return iqText.Insert(index + marker.Length, RosterItemXml);
        }

        query.AddFirst(XElement.Parse(RosterItemXml.Replace("<item ", $"<item xmlns='{RosterNamespace}' ")));
        return StanzaXml.Serialize(iq);
    }

    /// <summary>Reads the VALORANT version from your own presence so the bot doesn't show "version mismatch".</summary>
    public async Task ObserveOwnPresenceAsync(XElement presence)
    {
        if (_valorantVersion is not null)
            return;

        var encoded = presence.Element("games")?.Element("valorant")?.Element("p")?.Value;
        if (string.IsNullOrWhiteSpace(encoded))
            return;

        try
        {
            var json = JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(encoded)));
            _valorantVersion = json?["partyPresenceData"]?["partyClientVersion"]?.GetValue<string>();
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException)
        {
            return;
        }

        if (_valorantVersion is not null && InRoster)
            await SendPresenceAsync().ConfigureAwait(false);
    }

    public Task SendPresenceAsync()
    {
        if (!InRoster)
            return Task.CompletedTask;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var valorant = Convert.ToBase64String(Encoding.UTF8.GetBytes(BuildValorantPresence()));

        var presence =
            $"<presence from='{FullJid}' id='veil-presence-{Guid.NewGuid():N}'>" +
            "<games>" +
            $"<keystone><st>chat</st><s.t>{now}</s.t><s.p>keystone</s.p><pty/></keystone>" +
            // No region (s.r) keeps the bot in the main League group instead of "Other servers".
            $"<league_of_legends><st>chat</st><s.t>{now}</s.t><s.p>league_of_legends</s.p><s.c>live</s.c><p>{{&quot;pty&quot;:true}}</p></league_of_legends>" +
            $"<valorant><st>chat</st><s.t>{now}</s.t><s.p>valorant</s.p><s.r>PC</s.r><p>{valorant}</p><pty/></valorant>" +
            $"<bacon><st>chat</st><s.t>{now}</s.t><s.l>bacon_availability_online</s.l><s.p>bacon</s.p></bacon>" +
            "</games>" +
            "<show>chat</show>" +
            "<platform>riot</platform>" +
            "<status/>" +
            "</presence>";

        return _sendToClient(presence);
    }

    public Task SendMessageAsync(string text)
    {
        if (!InRoster)
            return Task.CompletedTask;

        var stamp = DateTime.UtcNow.AddSeconds(1).ToString("yyyy-MM-dd HH:mm:ss.fff");
        var message =
            $"<message from='{FullJid}' stamp='{stamp}' id='veil-msg-{Guid.NewGuid():N}' type='chat'>" +
            $"<body>{StanzaXml.Escape(text)}</body></message>";
        return _sendToClient(message);
    }

    /// <summary>Answers an iq the client sent to the bot so the client never waits on it.</summary>
    public Task AnswerIqAsync(XElement iq)
    {
        var type = (string?)iq.Attribute("type");
        if (type is not ("get" or "set"))
            return Task.CompletedTask;

        var id = StanzaXml.Escape((string?)iq.Attribute("id") ?? string.Empty);
        var to = (string?)iq.Attribute("to");
        var from = to is null ? string.Empty : $" from='{StanzaXml.Escape(to)}'";
        return _sendToClient($"<iq type='result' id='{id}'{from}/>");
    }

    private string BuildValorantPresence() =>
        """
        {
          "isValid": true,
          "isIdle": false,
          "queueId": "",
          "provisioningFlow": "Invalid",
          "partyId": "00000000-0000-0000-0000-000000000000",
          "partySize": 1,
          "maxPartySize": 5,
          "partyOwnerMatchScoreAllyTeam": 0,
          "partyOwnerMatchScoreEnemyTeam": 0,
          "premierPresenceData": {
            "rosterId": "",
            "rosterName": "Veil is running. Send me 'help'.",
            "rosterTag": "VEIL",
            "rosterType": "VCT",
            "division": 0,
            "score": 0,
            "plating": 0,
            "showAura": false,
            "showTag": true,
            "showPlating": false
          },
          "matchPresenceData": {
            "sessionLoopState": "MENUS",
            "provisioningFlow": "Invalid",
            "matchMap": "",
            "queueId": ""
          },
          "partyPresenceData": {
            "partyId": "00000000-0000-0000-0000-000000000000",
            "isPartyOwner": true,
            "partyState": "DEFAULT",
            "partyAccessibility": "CLOSED",
            "partyLFM": false,
            "partyClientVersion": "{VERSION}",
            "partyVersion": 1768830115681,
            "partySize": 1,
            "queueEntryTime": "0001.01.01-00.00.00",
            "isPartyCrossPlayEnabled": false,
            "isPlayerCrossPlayEnabled": false,
            "partyPrecisePlatformTypes": 1,
            "customGameName": "Veil",
            "customGameTeam": "",
            "maxPartySize": 5,
            "tournamentId": "",
            "rosterId": "",
            "partyOwnerSessionLoopState": "MENUS",
            "partyOwnerMatchMap": "",
            "partyOwnerProvisioningFlow": "Invalid",
            "partyOwnerMatchScoreAllyTeam": 0,
            "partyOwnerMatchScoreEnemyTeam": 0
          },
          "playerPresenceData": {
            "playerCardId": "9fb348bc-41a0-91ad-8a3e-818035c4e561",
            "playerTitleId": "e3ca05a4-4e44-9afe-3791-7d96ca8f71fa",
            "accountLevel": 1,
            "competitiveTier": 0,
            "leaderboardPosition": 0
          }
        }
        """.Replace("{VERSION}", _valorantVersion ?? "unknown");
}
