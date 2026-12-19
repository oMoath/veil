# Veil

Veil sets how your friends see you in VALORANT, League of Legends, Teamfight Tactics, 2XKO and Legends of Runeterra: online, away, mobile or offline. You can switch while you play, without restarting the game.

Chat keeps working as usual. You can message friends, use lobby, party and champion-select chat, invite people and queue together.

## Usage

1. Download [Veil.exe](https://github.com/oMoath/veil/releases/latest/download/Veil.exe) from the [latest release](https://github.com/oMoath/veil/releases/latest).
2. Close the Riot Client and any Riot games.
3. Run `Veil.exe`.
4. Pick a game. Tick *Remember my choice* to skip this screen next time.

Veil runs in the notification area. The dot on its icon shows what your friends see:

| Dot | Friends see you as |
|-----|--------------------|
| Green | Online |
| Amber | Away |
| Blue | Mobile |
| Gray | Offline |
| White | Your real status (Veil is off) |
| Red ring | Chat is reconnecting |

Left-click the icon to open the control panel. Right-click it for the menu.

### Changing your status from the game

A friend called Veil is at the top of your friends list. Send it one of these messages:

| Message | What it does |
|---------|--------------|
| `online`, `away`, `mobile`, `offline` | Switches your status right away |
| `off` | Friends see your real status |
| `on` | Hides your real status again |
| `status` | Shows the current settings |
| `repair` | Reconnects chat |
| `lobby on`, `lobby off` | Keeps or drops lobby chat while hidden |
| `help` | Lists the commands |

Arabic works too: `اونلاين`, `بعيد`, `جوال`, `اوفلاين` or `مخفي`, `حالتي`, `اصلاح`.

## When chat disconnects

Veil reconnects chat on its own when the connection to Riot drops or stops answering. If chat still doesn't work, press *Repair chat now* in the control panel or the menu, or send `repair` to Veil. If that doesn't help, use *Restart game*.

## Command line

```
Veil.exe [game] [--patchline live] [--riot-client-params "..."] [--game-params "..."] [--pick-game] [--verbose]
```

`game` is `valorant`, `league`, `tft`, `2xko`, `lor` or `riotclient`. `--verbose` also writes chat traffic to the log, without passwords or tokens.

## Files

Veil keeps its settings and log in `%AppData%\Veil`. To keep them somewhere else, set the `VEIL_DATA_DIR` environment variable to that folder.

## FAQ

### "Windows protected your PC"

Windows shows this for new programs that aren't signed with a paid code-signing certificate. Click *More info*, then *Run anyway*. Some antivirus programs may also flag Veil, because it starts the Riot Client and can add a line to the hosts file. The full source code is in this repository.

### Can I invite people, and can they invite me?

You can invite anyone. While you appear offline, friends can't invite you. Send `off` to Veil, accept the invite, then send `on`.

### "Your network isn't sending … to this PC"

Some networks block the address Veil uses for chat. Veil can fix this by adding one line to the Windows hosts file, and Windows asks for administrator permission first. Switching your DNS to 1.1.1.1 or 8.8.8.8 also fixes it.

### "Couldn't download the security certificate"

Veil downloads this certificate the first time it runs and keeps a copy. Check your internet connection and start Veil again.

### Does Veil collect data?

No. Veil has no accounts and sends nothing about you anywhere. Your chat goes from your PC to Riot's servers, the same as without Veil.

## Disclaimer

Veil is an unofficial tool. Riot Games doesn't make, endorse or support it. VALORANT, League of Legends, Teamfight Tactics, Legends of Runeterra, 2XKO and Riot Games are trademarks of Riot Games, Inc.

Veil only changes how your status appears in chat. It doesn't touch game files, game memory or gameplay. It comes with no warranty (see sections 15 and 16 of the [LICENSE](LICENSE)), and you use it at your own risk.

## Building

Install the [.NET SDK](https://dotnet.microsoft.com/download) 8 or newer, then run:

```
dotnet build Veil.sln -c Release
```

This produces `Veil/bin/Release/net472/Veil.exe`, a single file that runs on Windows 10 and 11.

## License

GNU GPL v3.0, see [LICENSE](LICENSE).

Veil is a modified version of Deceive by molenzwiebel (GPL v3.0), rewritten in December 2026.
