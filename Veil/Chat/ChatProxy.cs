using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace Veil.Chat;

internal enum ChatLinkState
{
    /// <summary>Waiting for the Riot Client to open chat for the first time.</summary>
    Waiting,
    Connected,
    Reconnecting
}

/// <summary>
///     Local chat server the Riot Client connects to. Each connection is forwarded to Riot's real
///     chat server as a <see cref="ChatSession" />.
/// </summary>
internal sealed class ChatProxy
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TargetTimeout = TimeSpan.FromSeconds(60);
    private const int UpstreamAttempts = 3;

    private readonly VeilCore _core;
    private readonly TcpListener _listener;
    private readonly object _gate = new();
    private readonly List<ChatSession> _sessions = new();
    private readonly TaskCompletionSource<bool> _targetKnown = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private volatile X509Certificate2? _certificate;
    private volatile Endpoint? _target;
    private int _nextId;
    private bool _everConnected;
    private bool _dropNotified;
    private bool _repairRequested;
    private int _dropGeneration;
    private DateTime _lastUpstreamWarning = DateTime.MinValue;
    private volatile bool _stopping;

    public ChatProxy(VeilCore core)
    {
        _core = core;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Log.Info($"Chat proxy listening on 127.0.0.1:{Port}");
    }

    public int Port { get; }
    public ChatLinkState State { get; private set; } = ChatLinkState.Waiting;
    public string? LastProblem { get; private set; }

    public int SessionCount
    {
        get
        {
            lock (_gate)
                return _sessions.Count;
        }
    }

    public event EventHandler? StateChanged;

    /// <summary>Called whenever the client config tells us where Riot's chat server is.</summary>
    public void SetTarget(string host, int port)
    {
        var current = _target;
        if (current is null || current.Host != host || current.Port != port)
            Log.Info($"Riot chat server: {host}:{port}");
        _target = new Endpoint(host, port);
        _targetKnown.TrySetResult(true);
    }

    public void Start(X509Certificate2 certificate)
    {
        _certificate = certificate;
        Task.Run(AcceptLoopAsync);
    }

    /// <summary>Uses a renewed certificate for every connection from now on.</summary>
    public void UpdateCertificate(X509Certificate2 certificate)
    {
        _certificate = certificate;
        Log.Info($"Chat certificate updated (valid until {certificate.NotAfter:yyyy-MM-dd}); used from the next reconnect.");
    }

    public void Stop()
    {
        _stopping = true;
        try
        {
            _listener.Stop();
        }
        catch
        {
            // Shutting down.
        }

        foreach (var session in Snapshot())
            session.Close("Veil is shutting down");
    }

    /// <summary>Drops every chat connection so the Riot Client reconnects from scratch.</summary>
    public int Repair(string reason)
    {
        var sessions = Snapshot();
        if (sessions.Length > 0)
        {
            lock (_gate)
                _repairRequested = true;
        }

        foreach (var session in sessions)
            session.Close(reason);
        return sessions.Length;
    }

    public Task RefreshPresenceAsync() => Task.WhenAll(Snapshot().Select(s => s.RefreshPresenceAsync()));

    public Task BroadcastBotMessageAsync(string text) => Task.WhenAll(Snapshot().Select(s => s.SendBotMessageAsync(text)));

    private ChatSession[] Snapshot()
    {
        lock (_gate)
            return _sessions.ToArray();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stopping)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
            }
            catch (Exception) when (_stopping)
            {
                return;
            }
            catch (Exception e)
            {
                Log.Warn("Accepting a chat connection failed", e);
                await Task.Delay(500).ConfigureAwait(false);
                continue;
            }

            // Every connection gets its own task, so a slow handshake never blocks the next one.
            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient clientTcp)
    {
        var id = Interlocked.Increment(ref _nextId);
        SslStream? clientSsl = null;
        Upstream? upstream = null;

        try
        {
            Sockets.Tune(clientTcp.Client);
            clientSsl = new SslStream(clientTcp.GetStream(), false);
            await Sockets.WithTimeout(clientSsl.AuthenticateAsServerAsync(_certificate), HandshakeTimeout, clientTcp,
                "TLS handshake with the Riot Client").ConfigureAwait(false);

            var target = await WaitForTargetAsync().ConfigureAwait(false);
            upstream = await ConnectUpstreamAsync(target, id).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Warn($"Chat connection #{id} could not be set up: {e.Message}");
            LastProblem = e.Message;
            clientSsl?.Dispose();
            clientTcp.Close();
            upstream?.Dispose();

            if (DateTime.UtcNow - _lastUpstreamWarning > TimeSpan.FromMinutes(2))
            {
                _lastUpstreamWarning = DateTime.UtcNow;
                _core.Notify("Couldn't reach Riot's chat server. The Riot Client will keep retrying on its own.");
            }

            RaiseStateChanged();
            return;
        }

        var session = new ChatSession(id, _core, clientTcp, clientSsl, upstream.Tcp, upstream.Ssl);
        OnSessionOpened(session);
        try
        {
            await session.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            OnSessionClosed(session);
        }
    }

    private async Task<Endpoint> WaitForTargetAsync()
    {
        if (_target is { } known)
            return known;

        var finished = await Task.WhenAny(_targetKnown.Task, Task.Delay(TargetTimeout)).ConfigureAwait(false);
        if (finished != _targetKnown.Task || _target is null)
            throw new TimeoutException("the Riot Client never told Veil which chat server to use");
        return _target;
    }

    private async Task<Upstream> ConnectUpstreamAsync(Endpoint first, int id)
    {
        Exception? lastError = null;
        for (var attempt = 1; attempt <= UpstreamAttempts; attempt++)
        {
            var target = _target ?? first;
            var tcp = new TcpClient();
            try
            {
                await Sockets.WithTimeout(tcp.ConnectAsync(target.Host, target.Port), ConnectTimeout, tcp,
                    $"connecting to {target.Host}").ConfigureAwait(false);
                Sockets.Tune(tcp.Client);

                var ssl = new SslStream(tcp.GetStream(), false);
                await Sockets.WithTimeout(ssl.AuthenticateAsClientAsync(target.Host), HandshakeTimeout, tcp,
                    $"TLS handshake with {target.Host}").ConfigureAwait(false);

                Log.Info($"Chat connection #{id} linked to {target.Host}:{target.Port}" + (attempt > 1 ? $" (attempt {attempt})" : ""));
                return new Upstream(tcp, ssl);
            }
            catch (Exception e)
            {
                lastError = e;
                tcp.Close();
                Log.Warn($"Chat connection #{id}: attempt {attempt} to reach {target.Host} failed: {e.Message}");
                if (attempt < UpstreamAttempts)
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2)).ConfigureAwait(false);
            }
        }

        throw new Exception($"Riot's chat server is unreachable ({lastError?.Message})", lastError);
    }

    private void OnSessionOpened(ChatSession session)
    {
        bool announce;
        lock (_gate)
        {
            _sessions.Add(session);
            announce = _dropNotified || _repairRequested;
            _dropNotified = false;
            _repairRequested = false;
            _dropGeneration++;
            _everConnected = true;
        }

        LastProblem = null;
        if (announce)
            _core.Notify("Chat reconnected.");
        RaiseStateChanged();
    }

    private void OnSessionClosed(ChatSession session)
    {
        int generation;
        bool nowEmpty;
        lock (_gate)
        {
            _sessions.Remove(session);
            nowEmpty = _sessions.Count == 0;
            generation = ++_dropGeneration;
        }

        if (session.ServerSideFailure)
            LastProblem = session.CloseReason;

        RaiseStateChanged();

        if (nowEmpty && !_stopping)
            _ = WatchForReconnectAsync(generation, session.CloseReason);
    }

    /// <summary>Stays quiet if chat comes back within a few seconds; otherwise tells the user what is going on.</summary>
    private async Task WatchForReconnectAsync(int generation, string reason)
    {
        await Task.Delay(TimeSpan.FromSeconds(6)).ConfigureAwait(false);
        lock (_gate)
        {
            if (_dropGeneration != generation || _stopping)
                return;
            _dropNotified = true;
        }

        _core.Notify($"Chat disconnected ({reason}). Reconnecting automatically…");

        await Task.Delay(TimeSpan.FromSeconds(90)).ConfigureAwait(false);
        lock (_gate)
        {
            if (_dropGeneration != generation || _stopping)
                return;
        }

        _core.Notify("Chat still hasn't come back. The Riot Client keeps retrying by itself; if it stays offline, " +
                     "use \"Restart game\" in the Veil menu.");
    }

    private void RaiseStateChanged()
    {
        int count;
        lock (_gate)
            count = _sessions.Count;

        State = count > 0 ? ChatLinkState.Connected : _everConnected ? ChatLinkState.Reconnecting : ChatLinkState.Waiting;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Endpoint
    {
        public Endpoint(string host, int port)
        {
            Host = host;
            Port = port;
        }

        public string Host { get; }
        public int Port { get; }
    }

    private sealed class Upstream : IDisposable
    {
        public Upstream(TcpClient tcp, SslStream ssl)
        {
            Tcp = tcp;
            Ssl = ssl;
        }

        public TcpClient Tcp { get; }
        public SslStream Ssl { get; }

        public void Dispose()
        {
            Ssl.Dispose();
            Tcp.Close();
        }
    }
}

internal static class Sockets
{
    /// <summary>No Nagle delay, and OS keep-alives so dead peers are noticed within about a minute.</summary>
    public static void Tune(Socket socket)
    {
        try
        {
            socket.NoDelay = true;
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

            var values = new byte[12];
            BitConverter.GetBytes(1u).CopyTo(values, 0); // on
            BitConverter.GetBytes(30_000u).CopyTo(values, 4); // first probe after 30 s idle
            BitConverter.GetBytes(5_000u).CopyTo(values, 8); // then every 5 s
            socket.IOControl(IOControlCode.KeepAliveValues, values, null);
        }
        catch (Exception e)
        {
            Log.Warn($"Could not tune socket: {e.Message}");
        }
    }

    /// <summary>Awaits <paramref name="task" />; if it takes too long, closes <paramref name="abort" /> and throws.</summary>
    public static async Task WithTimeout(Task task, TimeSpan timeout, IDisposable abort, string what)
    {
        var finished = await Task.WhenAny(task, Task.Delay(timeout)).ConfigureAwait(false);
        if (finished != task)
        {
            abort.Dispose();
            _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw new TimeoutException($"{what} timed out");
        }

        await task.ConfigureAwait(false);
    }
}
