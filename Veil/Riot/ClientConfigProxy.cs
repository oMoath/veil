using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using EmbedIO;
using EmbedIO.Actions;

namespace Veil.Riot;

/// <summary>
///     Local stand-in for Riot's client-config service. The Riot Client is started with
///     --client-config-url pointing here; every response is fetched from Riot and then changed so the
///     chat server points at Veil's local chat proxy. The real chat server is reported through
///     <see cref="ChatServerDiscovered" />.
/// </summary>
internal sealed class ClientConfigProxy : IDisposable
{
    private const string ConfigUrl = "https://clientconfig.rpg.riotgames.com";
    private const string GeoPasUrl = "https://riot-geo.pas.si.riotgames.com/pas/v1/service/chat";

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly WebServer _server;
    private readonly string _chatDomain;
    private readonly int _chatPort;
    private bool _warnedAboutRewrite;

    public ClientConfigProxy(string chatDomain, int chatPort)
    {
        _chatDomain = chatDomain;
        _chatPort = chatPort;
        Port = FindFreePort();
        Url = $"http://127.0.0.1:{Port}";

        _server = new WebServer(o => o.WithUrlPrefix(Url).WithMode(HttpListenerMode.EmbedIO))
            .WithModule(new ActionModule("/", HttpVerbs.Get, HandleAsync));
        _server.OnHttpException += (_, e) =>
        {
            Log.Warn($"Config proxy HTTP error: {e.StatusCode} {e.Message}");
            return Task.CompletedTask;
        };
        _server.OnUnhandledException += (_, e) =>
        {
            Log.Warn("Config proxy failed", e);
            return Task.CompletedTask;
        };

        _ = _server.RunAsync();
        Log.Info($"Config proxy listening on {Url}");
    }

    public int Port { get; }
    public string Url { get; }

    public event Action<string, int>? ChatServerDiscovered;
    public event Action<string>? RewriteFailed;

    public void Dispose()
    {
        _server.Dispose();
        _http.Dispose();
    }

    private async Task HandleAsync(IHttpContext ctx)
    {
        var url = ConfigUrl + ctx.Request.RawUrl;

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        CopyHeader(ctx, request, "user-agent", "User-Agent"); // Cloudflare rejects requests without one
        CopyHeader(ctx, request, "x-riot-entitlements-jwt", "X-Riot-Entitlements-JWT");
        CopyHeader(ctx, request, "authorization", "Authorization");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Warn($"Client config request failed: {e.Message}");
            await RespondAsync(ctx, HttpStatusCode.BadGateway, "{}").ConfigureAwait(false);
            return;
        }

        using (response)
        {
            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            // Riot sometimes answers with an error page; the Riot Client retries those by itself.
            if (!response.IsSuccessStatusCode)
            {
                await RespondAsync(ctx, response.StatusCode, content).ConfigureAwait(false);
                return;
            }

            try
            {
                var rewritten = await RewriteAsync(content, ctx.Request.Headers["authorization"]).ConfigureAwait(false);
                await RespondAsync(ctx, response.StatusCode, rewritten).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                // Never hand the Riot Client the original config: it would connect to chat directly and show your real status.
                Log.Error($"Could not rewrite client config from {ctx.Request.RawUrl}", e);
                if (!_warnedAboutRewrite)
                {
                    _warnedAboutRewrite = true;
                    RewriteFailed?.Invoke("Veil couldn't read Riot's chat settings (Riot may have changed something). Chat may not connect until this is fixed.");
                }

                await RespondAsync(ctx, HttpStatusCode.ServiceUnavailable, "{}").ConfigureAwait(false);
            }
        }
    }

    private async Task<string> RewriteAsync(string content, string? authorization)
    {
        var config = JsonNode.Parse(content)?.AsObject();
        if (config is null)
            return content;

        string? chatHost = null;
        var chatPort = 0;

        if (config["chat.host"] is { } host)
        {
            chatHost = host.GetValue<string>();
            config["chat.host"] = _chatDomain;
        }

        if (config["chat.port"] is { } port)
        {
            chatPort = port.GetValue<int>();
            config["chat.port"] = _chatPort;
        }

        if (config["chat.affinities"] is JsonObject affinities)
        {
            if (config["chat.affinity.enabled"]?.GetValue<bool>() == true)
            {
                var affinity = await GetChatAffinityAsync(authorization).ConfigureAwait(false);
                if (affinity is not null && affinities[affinity] is { } affinityHost)
                {
                    chatHost = affinityHost.GetValue<string>();
                    Log.Info($"Chat affinity {affinity} -> {chatHost}");
                }
            }

            foreach (var key in affinities.Select(pair => pair.Key).ToList())
                affinities[key] = _chatDomain;
        }

        if (chatHost is not null && chatPort != 0)
            ChatServerDiscovered?.Invoke(chatHost, chatPort);

        return config.ToJsonString();
    }

    /// <summary>Asks Riot which chat region this account belongs to. Null if it can't be determined.</summary>
    private async Task<string?> GetChatAffinityAsync(string? authorization)
    {
        if (string.IsNullOrEmpty(authorization))
            return null;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, GeoPasUrl);
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            var token = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            var parts = token.Trim().Split('.');
            if (parts.Length < 2)
                return null;

            var payload = JsonNode.Parse(Encoding.UTF8.GetString(DecodeBase64Url(parts[1])));
            return payload?["affinity"]?.GetValue<string>();
        }
        catch (Exception e)
        {
            Log.Warn($"Could not get chat affinity, using the default chat server: {e.Message}");
            return null;
        }
    }

    private static byte[] DecodeBase64Url(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
        return Convert.FromBase64String(base64);
    }

    private static void CopyHeader(IHttpContext ctx, HttpRequestMessage request, string from, string to)
    {
        var value = ctx.Request.Headers[from];
        if (!string.IsNullOrEmpty(value))
            request.Headers.TryAddWithoutValidation(to, value);
    }

    private static async Task RespondAsync(IHttpContext ctx, HttpStatusCode status, string body)
    {
        // Written by hand: EmbedIO's helpers add bytes in front of the body that the Riot Client rejects.
        var bytes = Encoding.UTF8.GetBytes(body);
        ctx.Response.StatusCode = (int)status;
        ctx.Response.SendChunked = false;
        ctx.Response.ContentLength64 = bytes.Length;
        ctx.Response.ContentType = "application/json";
        await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        ctx.Response.OutputStream.Close();
    }

    private static int FindFreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
