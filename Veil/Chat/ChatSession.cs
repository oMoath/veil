using System;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Veil.Presence;

namespace Veil.Chat;

/// <summary>
///     One chat connection: Riot Client &lt;-&gt; Veil &lt;-&gt; Riot chat server.
///     When either side goes away, both sides are closed. That makes the Riot Client notice right
///     away and reconnect, instead of sitting on a half-dead connection where chat silently stops.
/// </summary>
internal sealed class ChatSession
{
    private const string PingIdPrefix = "veil-ping-";
    // Not readonly so tests can shorten them.
    internal static TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(10);
    internal static TimeSpan IdleBeforePing = TimeSpan.FromSeconds(45);
    internal static TimeSpan PingTimeout = TimeSpan.FromSeconds(25);

    private readonly VeilCore _core;
    private readonly TcpClient _clientTcp;
    private readonly SslStream _client;
    private readonly TcpClient _serverTcp;
    private readonly SslStream _server;

    // SslStream does not allow two writes at once; the pumps, status changes and the bot all write.
    private readonly SemaphoreSlim _clientWrite = new(1, 1);
    private readonly SemaphoreSlim _serverWrite = new(1, 1);
    private readonly CancellationTokenSource _cts = new();

    private int _closed;
    private string? _closeReason;
    private volatile string? _lastOwnPresence;
    private volatile bool _ready;
    private bool _rosterSeen;
    private long _lastServerActivity = DateTime.UtcNow.Ticks;
    private DateTime? _pingSentAt;

    public ChatSession(int id, VeilCore core, TcpClient clientTcp, SslStream client, TcpClient serverTcp, SslStream server)
    {
        Id = id;
        _core = core;
        _clientTcp = clientTcp;
        _client = client;
        _serverTcp = serverTcp;
        _server = server;
        Bot = new CompanionBot(text => SendToClientAsync(text, "VEIL TO CLIENT"));
    }

    public int Id { get; }
    public CompanionBot Bot { get; }
    public string CloseReason => _closeReason ?? "closed";

    /// <summary>True when the server side went quiet or closed, as opposed to the Riot Client hanging up.</summary>
    public bool ServerSideFailure { get; private set; }

    private bool IsClosed => Volatile.Read(ref _closed) == 1;

    public async Task RunAsync()
    {
        var pumps = new[]
        {
            Task.Run(PumpClientToServerAsync),
            Task.Run(PumpServerToClientAsync),
            Task.Run(HeartbeatAsync)
        };

        await Task.WhenAny(pumps).ConfigureAwait(false);
        Close(_closeReason ?? "connection ended");

        try
        {
            await Task.WhenAll(pumps).ConfigureAwait(false);
        }
        catch
        {
            // Already logged by the pump that failed.
        }
    }

    public void Close(string reason, bool serverSide = false)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
            return;

        _closeReason ??= reason;
        ServerSideFailure |= serverSide;
        Log.Info($"Chat session #{Id} closed: {_closeReason}");

        _cts.Cancel();
        foreach (var disposable in new IDisposable[] { _client, _server, _clientTcp, _serverTcp })
        {
            try
            {
                disposable.Dispose();
            }
            catch
            {
                // Closing anyway.
            }
        }
    }

    /// <summary>Re-sends your last real presence, rewritten for the current mode.</summary>
    public async Task RefreshPresenceAsync()
    {
        var raw = _lastOwnPresence;
        var presence = raw is null ? null : StanzaXml.TryParse(raw);
        if (presence is null || IsClosed)
            return;

        try
        {
            await SendOwnPresenceAsync(raw!, presence).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Close($"could not update presence ({e.Message})", true);
        }
    }

    public async Task SendBotMessageAsync(string text)
    {
        try
        {
            await Bot.SendMessageAsync(text).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Close($"could not reach the Riot Client ({e.Message})");
        }
    }

    // ---------------------------------------------------------------- Riot Client -> server

    private async Task PumpClientToServerAsync()
    {
        var framer = new XmppFramer();
        var buffer = new byte[16 * 1024];
        try
        {
            while (!IsClosed)
            {
                var read = await _client.ReadAsync(buffer, 0, buffer.Length, _cts.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    _closeReason ??= "the Riot Client closed the chat connection";
                    return;
                }

                foreach (var unit in framer.Feed(buffer, 0, read))
                    await HandleFromClientAsync(unit).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (!IsClosed)
        {
            _closeReason ??= $"Riot Client connection error ({e.Message})";
            Log.Warn($"Chat session #{Id}: client side failed", e);
        }
        catch
        {
            // Closing.
        }
    }

    private async Task HandleFromClientAsync(XmppUnit unit)
    {
        if (unit.Kind != XmppUnitKind.Stanza)
        {
            await SendToServerAsync(unit.Bytes, unit.Kind == XmppUnitKind.Text ? null : unit.Text).ConfigureAwait(false);
            return;
        }

        switch (unit.Name)
        {
            case "presence":
                await HandleClientPresenceAsync(unit).ConfigureAwait(false);
                return;

            case "message":
            case "iq":
                if (unit.Text.IndexOf(CompanionBot.Puuid, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    await TryHandleBotStanzaAsync(unit).ConfigureAwait(false))
                    return;
                break;
        }

        await SendToServerAsync(unit.Bytes, unit.Text).ConfigureAwait(false);
    }

    private async Task HandleClientPresenceAsync(XmppUnit unit)
    {
        var text = unit.Text;
        var presence = StanzaXml.TryParse(text);
        if (presence is null)
        {
            // Never leak a real status we can't read; only pass it on when nothing is being hidden.
            if (!_core.MaskingEnabled)
                await SendToServerAsync(unit.Bytes, text).ConfigureAwait(false);
            else
                Log.Warn($"Chat session #{Id}: dropped an unreadable presence stanza.");
            return;
        }

        var to = (string?)presence.Attribute("to");
        if (to is not null)
        {
            if (CompanionBot.IsBotJid(to))
                return;

            // Directed presence = joining a lobby / party / champ-select chat room.
            if (_core.MaskingEnabled && !_core.LobbyChat)
            {
                Log.Traffic("DROPPED LOBBY PRESENCE", text);
                return;
            }

            await SendToServerAsync(unit.Bytes, text).ConfigureAwait(false);
            return;
        }

        if (presence.Attribute("type") is not null)
        {
            // "unavailable" on logout and similar: pass through unchanged.
            await SendToServerAsync(unit.Bytes, text).ConfigureAwait(false);
            return;
        }

        _lastOwnPresence = text;
        await Bot.ObserveOwnPresenceAsync(presence).ConfigureAwait(false);
        await SendOwnPresenceAsync(text, presence).ConfigureAwait(false);

        if (!_ready)
        {
            _ready = true;
            _core.OnChatSessionReady(this);
        }
    }

    private Task SendOwnPresenceAsync(string raw, XElement presence)
    {
        if (!_core.MaskingEnabled)
            return SendToServerAsync(Encoding.UTF8.GetBytes(raw), raw);

        var rewritten = StanzaXml.Serialize(PresenceRewriter.Apply(presence, _core.Mode));
        return SendToServerAsync(Encoding.UTF8.GetBytes(rewritten), rewritten);
    }

    private async Task<bool> TryHandleBotStanzaAsync(XmppUnit unit)
    {
        var stanza = StanzaXml.TryParse(unit.Text);
        if (stanza is null)
            return false;

        var addressedToBot = CompanionBot.IsBotJid((string?)stanza.Attribute("to"));

        if (unit.Name == "message")
        {
            if (!addressedToBot)
                return false;

            var body = StanzaXml.Child(stanza, "body")?.Value;
            if (!string.IsNullOrWhiteSpace(body))
                _ = Task.Run(() => _core.HandleCommandAsync(body!, this));
            return true;
        }

        // iq: requests to the bot, or roster edits that involve it (e.g. "remove friend").
        await Bot.AnswerIqAsync(stanza).ConfigureAwait(false);
        return true;
    }

    // ---------------------------------------------------------------- server -> Riot Client

    private async Task PumpServerToClientAsync()
    {
        var framer = new XmppFramer();
        var buffer = new byte[16 * 1024];
        try
        {
            while (!IsClosed)
            {
                var read = await _server.ReadAsync(buffer, 0, buffer.Length, _cts.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    _closeReason ??= "Riot's chat server closed the connection";
                    ServerSideFailure = true;
                    return;
                }

                Interlocked.Exchange(ref _lastServerActivity, DateTime.UtcNow.Ticks);
                foreach (var unit in framer.Feed(buffer, 0, read))
                    await HandleFromServerAsync(unit).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (!IsClosed)
        {
            _closeReason ??= $"chat server connection error ({e.Message})";
            ServerSideFailure = true;
            Log.Warn($"Chat session #{Id}: server side failed", e);
        }
        catch
        {
            // Closing.
        }
    }

    private async Task HandleFromServerAsync(XmppUnit unit)
    {
        if (unit.Kind == XmppUnitKind.Stanza && unit.Name == "iq")
        {
            var text = unit.Text;

            // Answer to our own health-check ping: the client never asked for it.
            if (text.IndexOf(PingIdPrefix, StringComparison.Ordinal) >= 0)
                return;

            if (!_rosterSeen && text.IndexOf(CompanionBot.RosterNamespace, StringComparison.Ordinal) >= 0)
            {
                var withBot = Bot.TryInjectIntoRoster(text);
                if (withBot is not null)
                {
                    _rosterSeen = true;
                    await SendToClientAsync(withBot, "SERVER TO CLIENT (+VEIL)").ConfigureAwait(false);
                    await Bot.SendPresenceAsync().ConfigureAwait(false);
                    return;
                }
            }
        }

        await SendToClientAsync(unit.Bytes, unit.Kind == XmppUnitKind.Text ? null : unit.Text).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- health check

    /// <summary>
    ///     When the server has been silent for a while, send it an XMPP ping. Any reply, or any other
    ///     traffic, proves the link is alive. If nothing comes back, the link is dead (sleep/resume,
    ///     Wi-Fi switch, router dropping idle connections...): close it so the Riot Client reconnects.
    /// </summary>
    private async Task HeartbeatAsync()
    {
        try
        {
            while (!IsClosed)
            {
                await Task.Delay(HeartbeatInterval, _cts.Token).ConfigureAwait(false);
                if (!_ready || !_core.AutoRepair)
                    continue;

                var now = DateTime.UtcNow;
                var lastActivity = new DateTime(Interlocked.Read(ref _lastServerActivity), DateTimeKind.Utc);

                if (_pingSentAt is { } sentAt)
                {
                    if (lastActivity >= sentAt)
                        _pingSentAt = null;
                    else if (now - sentAt > PingTimeout)
                    {
                        _closeReason ??= "Riot's chat server stopped responding";
                        ServerSideFailure = true;
                        return;
                    }
                }
                else if (now - lastActivity > IdleBeforePing)
                {
                    _pingSentAt = now;
                    var ping = $"<iq type='get' id='{PingIdPrefix}{Guid.NewGuid():N}'><ping xmlns='urn:xmpp:ping'/></iq>";
                    await SendToServerAsync(Encoding.UTF8.GetBytes(ping), null).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Closing.
        }
        catch (Exception e) when (!IsClosed)
        {
            _closeReason ??= $"chat server connection error ({e.Message})";
            ServerSideFailure = true;
        }
    }

    // ---------------------------------------------------------------- writing

    private async Task SendToServerAsync(byte[] bytes, string? logText)
    {
        await _serverWrite.WaitAsync(_cts.Token).ConfigureAwait(false);
        try
        {
            await _server.WriteAsync(bytes, 0, bytes.Length, _cts.Token).ConfigureAwait(false);
        }
        finally
        {
            _serverWrite.Release();
        }

        if (logText is not null)
            Log.Traffic("CLIENT TO SERVER", logText);
    }

    private Task SendToClientAsync(string text, string direction)
    {
        Log.Traffic(direction, text);
        return SendToClientAsync(Encoding.UTF8.GetBytes(text), null);
    }

    private async Task SendToClientAsync(byte[] bytes, string? logText)
    {
        await _clientWrite.WaitAsync(_cts.Token).ConfigureAwait(false);
        try
        {
            await _client.WriteAsync(bytes, 0, bytes.Length, _cts.Token).ConfigureAwait(false);
        }
        finally
        {
            _clientWrite.Release();
        }

        if (logText is not null)
            Log.Traffic("SERVER TO CLIENT", logText);
    }
}
