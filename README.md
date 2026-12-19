# Veil

Choose how your friends see you in **VALORANT, League of Legends, Teamfight Tactics, 2XKO and Legends of Runeterra**: Online, Away, Mobile or Offline. You can switch at any time while you play, without restarting the game.

You keep everything else: you can still chat with friends, use lobby, party and champion-select chat, invite people, and queue together.

## Usage

1. Close the Riot Client and any Riot games.
2. Run `Veil.exe`.
3. Pick a game. Tick *Remember my choice* to skip this screen next time.

Veil sits in the notification area. The colored dot on its icon is the status your friends see:

| Dot | Meaning |
|-----|---------|
| 🟢 green | Online |
| 🟡 amber | Away |
| 🔵 blue | Mobile |
| ⚪ gray | Offline |
| white | Veil is off: friends see your real status |
| red ring | Chat is reconnecting |

**Left-click** the icon to open the control panel, or **right-click** it for the quick menu.

### Changing your status from inside the game

A friend called **Veil** appears at the top of your friends list. Message it:

| Message | Effect |
|---------|--------|
| `online` / `away` / `mobile` / `offline` | Appear that way, instantly |
| `off` | Stop hiding: friends see your real status |
| `on` | Start hiding again |
| `status` | Show the current settings |
| `repair` | Reconnect chat |
| `lobby on` / `lobby off` | Keep or drop lobby chat while hidden |
| `help` | List the commands |

Arabic works too: `اونلاين` · `بعيد` · `جوال` · `اوفلاين` / `مخفي` · `حالتي` · `اصلاح`.

## Chat disconnects

Veil watches the chat connection and repairs it on its own:

- If either side drops (Riot's server, Wi-Fi, sleep and resume), Veil closes the other side right away so the Riot Client reconnects, instead of staying stuck on a dead connection.
- If Riot's server goes silent, Veil pings it. If there's no answer, it forces a clean reconnect.
- If chat still misbehaves, press **Repair chat now** in the control panel or tray menu, or message the Veil friend `repair`.
- If chat doesn't come back at all, use **Restart game**.

You can turn automatic repair off in the control panel.

## Command line

```
Veil.exe [game] [--patchline live] [--riot-client-params "..."] [--game-params "..."] [--pick-game] [--verbose]
```

`game` is one of `valorant`, `league`, `tft`, `2xko`, `lor` or `riotclient`. `--verbose` writes chat traffic to the log, with credentials removed.

## Files

Everything is stored in `%AppData%\Veil`:

- `settings.json`: your settings
- `veil.log`: the log for the current run (`veil.previous.log` holds the run before)
- `chat-certificate.pfx`: the cached chat certificate (refreshed in the background)

Set the `VEIL_DATA_DIR` environment variable to keep these files somewhere else, for example next to the exe.

## FAQ

### Can I invite people? Can they invite me?
You can invite anyone as usual. Friends can't invite you while you appear offline. Send `off` (or click a status in the control panel), accept the invite, then hide again.

### "Your network isn't sending … to this PC"
Veil's chat runs through a domain that has to resolve to `127.0.0.1`, and some ISPs or networks block that. Veil offers to fix it for you by adding a line to the Windows hosts file (it asks for administrator permission). You can also switch your DNS to 1.1.1.1 or 8.8.8.8 instead.

### "Couldn't download the security certificate"
The certificate is downloaded on first use and then cached. Check your internet connection and try again.

### Does Veil collect any data?
No. Veil has no telemetry and no accounts. The only thing it downloads is the chat certificate. Your chat traffic flows from your PC to Riot's servers and nowhere else.

## Hosting the chat endpoint (maintainers)

The Riot Client only accepts a chat server with a publicly trusted certificate, so each Veil release relies on:

1. a domain with an A record pointing to `127.0.0.1`, and
2. a Let's Encrypt certificate for it, renewed automatically and downloaded by Veil.

Setup with Cloudflare:

1. **DNS record.** In Cloudflare, go to *DNS → Records → Add record*: type `A`, name `chat` (or anything else), IPv4 `127.0.0.1`, proxy status **DNS only** (grey cloud).
2. **API token.** Go to *My Profile → API Tokens → Create Token → Edit zone DNS*. Under *Zone Resources*, choose **Specific zone** and pick only this domain. Don't use the Global API Key.
3. **GitHub repository settings.** Under *Secrets and variables → Actions*:
   - Variable `VEIL_CHAT_DOMAIN` = `chat.yourdomain.com`
   - Secret `CLOUDFLARE_API_TOKEN` = the token from step 2
4. **Issue the first certificate.** Run *Actions → Chat certificate → Run workflow*. It publishes `chat.pfx` on the `chat-certificate` release. After that, it checks every Monday and renews when fewer than 30 days are left.
5. **Build.** Run *Actions → Build*. The workflow builds the domain and certificate URL into `Veil.exe`.

The repository has to be public so Veil can download the certificate. If a certificate is ever revoked, run the workflow with **force** checked. Running copies of Veil pick up the new one on their next reconnect, so users don't need a new version.

For a local build, set `VeilChatDomain` and `VeilCertificateUrl` in `Veil/Veil.csproj`.

Each user can also override both in `settings.json` with `customChatDomain` and `customCertificateUrl`.

## Disclaimer

Veil is an unofficial, independent tool. It isn't endorsed by, affiliated with, or supported by Riot Games. VALORANT, League of Legends, Teamfight Tactics, Legends of Runeterra, 2XKO and Riot Games are trademarks of Riot Games, Inc.

Veil only changes how your status appears in chat. It doesn't touch game files, game memory or gameplay. It is provided "as is", without warranty of any kind (see sections 15–16 of the [LICENSE](LICENSE)). You use it at your own risk.

## Building

Requires the [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer.

```
dotnet build Veil.sln -c Release
```

Output: `Veil/bin/Release/net472/Veil.exe`, a single file that runs on any Windows 10/11 PC.

## License

GNU GPL v3.0, see [LICENSE](LICENSE).

Veil is a modified version of Deceive by molenzwiebel (GPL v3.0), rewritten in December 2026.
