using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Veil.Chat;
using Veil.Net;
using Veil.Presence;
using Veil.Riot;

namespace Veil.UI;

/// <summary>Runs Veil from the notification area: startup, tray menu, control panel and shutdown.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private readonly LaunchOptions _options;
    private readonly VeilCore _core;
    private readonly NotifyIcon _tray;
    private readonly Control _ui;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<PresenceMode, ToolStripMenuItem> _modeItems = new();
    private readonly Dictionary<string, ToolStripMenuItem> _startupItems = new();

    private ToolStripMenuItem _headerItem = null!;
    private ToolStripMenuItem _chatItem = null!;
    private ToolStripMenuItem _maskingItem = null!;
    private ToolStripMenuItem _lobbyItem = null!;
    private ToolStripMenuItem _autoRepairItem = null!;
    private ClientConfigProxy? _configProxy;
    private ControlPanel? _panel;
    private bool _exiting;

    public TrayApp(LaunchOptions options)
    {
        _options = options;

        // A window handle on the UI thread to marshal background events onto.
        _ui = new Control();
        _ui.CreateControl();
        _ = _ui.Handle;

        _core = new VeilCore();
        _tray = new NotifyIcon
        {
            Icon = AppIcons.App,
            Text = $"{AppInfo.Name}: starting…",
            Visible = true,
            ContextMenuStrip = BuildMenu()
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ShowPanel();
        };
        _tray.BalloonTipClicked += (_, _) => ShowPanel();

        _core.StateChanged += (_, _) => OnUi(RefreshUi);
        _core.Chat.StateChanged += (_, _) => OnUi(RefreshUi);
        _core.Notification += (_, message) => OnUi(() => ShowBalloon(message));

        _ui.BeginInvoke(new Action(async () => await StartAsync()));
    }

    // ---------------------------------------------------------------- startup

    private async Task StartAsync()
    {
        try
        {
            if (RiotClient.IsRunning() && !_options.AllowsMultipleClients)
            {
                if (!Dialogs.Confirm("The Riot Client is already running. Veil has to start it itself to control your status.\n\n" +
                                     "Close the Riot Client and any Riot games now?"))
                {
                    ExitApp();
                    return;
                }

                RiotClient.CloseAll();
                await Task.Delay(2000);
            }

            var domain = Settings.Current.ChatDomain;
            var certificateUrl = Settings.Current.CertificateUrl;
            if (domain is null || certificateUrl is null)
                throw new UserFacingException(
                    "This copy of Veil was built without a chat server configured. Download an official build, " +
                    "or set customChatDomain and customCertificateUrl in settings.json.");

            if (!LoopbackDomain.Resolves(domain) && !await FixLoopbackAsync(domain))
            {
                ExitApp();
                return;
            }

            var clientPath = RiotClient.FindExecutable() ?? throw new UserFacingException(
                "Veil couldn't find the Riot Client. Launch any Riot game the normal way once, then start Veil again.");

            var game = ChooseGame();
            if (game is null)
            {
                ExitApp();
                return;
            }

            _core.Game = game;
            RefreshUi();

            var certificate = await ChatCertificate.GetAsync(certificateUrl, domain, fresh => _core.Chat.UpdateCertificate(fresh)) ?? throw new UserFacingException(
                "Veil couldn't download the security certificate it needs for chat. Check your internet connection and try again.");

            _core.Chat.Start(certificate);
            _configProxy = new ClientConfigProxy(domain, _core.Chat.Port);
            _configProxy.ChatServerDiscovered += (host, port) => _core.Chat.SetTarget(host, port);
            _configProxy.RewriteFailed += message => _core.Notify(message, force: true);

            RiotClient.Launch(clientPath, _configProxy.Url, game, _options);
            _ = WatchRiotClientAsync();

            ShowBalloon($"Veil is running. You appear {_core.Mode.Label().ToLowerInvariant()} to your friends. " +
                        "Click the tray icon to change it at any time.", force: true);
        }
        catch (UserFacingException e)
        {
            Dialogs.Error(e.Message);
            ExitApp();
        }
        catch (Exception e)
        {
            Log.Error("Startup failed", e);
            Dialogs.Error($"Veil couldn't start:\n\n{e.Message}\n\nDetails are in the log:\n{Log.FilePath}");
            ExitApp();
        }
    }

    private async Task<bool> FixLoopbackAsync(string domain)
    {
        var fix = Dialogs.Confirm(
            $"Your network isn't sending \"{domain}\" to this PC (127.0.0.1), and Veil's chat needs that.\n\n" +
            "Veil can fix it by adding one line to the Windows hosts file. Windows will ask for administrator permission.\n\n" +
            "Fix it now?");
        if (fix && await LoopbackDomain.FixWithElevationAsync(domain))
            return true;

        Dialogs.Error("Veil can't run until this is fixed. Either:\n\n" +
                      "• switch your DNS to 1.1.1.1 (Cloudflare) or 8.8.8.8 (Google), or\n" +
                      $"• add this line to C:\\Windows\\System32\\drivers\\etc\\hosts:\n   127.0.0.1 {domain}");
        return false;
    }

    private RiotGame? ChooseGame()
    {
        var game = RiotGame.Find(_options.Game);
        if (_options.Game is not null && game is null)
            Log.Warn($"Unknown game '{_options.Game}' on the command line.");

        if (game is null && !_options.ForceGamePicker)
            game = RiotGame.Find(Settings.Current.DefaultGame);
        if (game is not null)
            return game;

        using var picker = new GamePicker();
        if (picker.ShowDialog() != DialogResult.OK || picker.Selected is null)
            return null;

        if (picker.Remember)
            Settings.Update(s => s.DefaultGame = picker.Selected.Id);
        return picker.Selected;
    }

    private async Task WatchRiotClientAsync()
    {
        try
        {
            await RiotClient.WatchUntilExitAsync(() => OnUi(ExitApp), _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Veil is exiting.
        }
    }

    // ---------------------------------------------------------------- tray menu

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };

        _headerItem = new ToolStripMenuItem(AppInfo.Title) { Enabled = false };
        _chatItem = new ToolStripMenuItem("Chat: waiting") { Enabled = false };
        menu.Items.Add(_headerItem);
        menu.Items.Add(_chatItem);
        menu.Items.Add(new ToolStripSeparator());

        foreach (var mode in PresenceModes.All)
        {
            var item = new ToolStripMenuItem($"Appear {mode.Label()}", null, (_, _) => _core.SetMode(mode));
            _modeItems[mode] = item;
            menu.Items.Add(item);
        }

        _maskingItem = new ToolStripMenuItem("Hide my real status", null, (_, _) => _core.SetMasking(!_core.MaskingEnabled));
        menu.Items.Add(_maskingItem);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(new ToolStripMenuItem("Repair chat now", null, (_, _) => _core.RepairChat()));
        _autoRepairItem = new ToolStripMenuItem("Repair chat automatically", null, (_, _) => _core.SetAutoRepair(!_core.AutoRepair));
        _lobbyItem = new ToolStripMenuItem("Keep lobby chat while hidden", null, (_, _) => _core.SetLobbyChat(!_core.LobbyChat));
        menu.Items.Add(_autoRepairItem);
        menu.Items.Add(_lobbyItem);

        var startup = new ToolStripMenuItem("Status when Veil starts");
        AddStartupItem(startup, "last", "Same as last time");
        foreach (var mode in PresenceModes.All)
            AddStartupItem(startup, mode.ToString().ToLowerInvariant(), mode.Label());
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(new ToolStripMenuItem("Open control panel", null, (_, _) => ShowPanel()) { Font = Theme.ButtonFont });
        menu.Items.Add(new ToolStripMenuItem("Switch game…", null, (_, _) => SwitchGame()));
        menu.Items.Add(new ToolStripMenuItem("Restart game", null, (_, _) => RestartGame()));
        menu.Items.Add(new ToolStripMenuItem("Quit", null, (_, _) => Quit()));

        menu.Opening += (_, _) => RefreshUi();
        return menu;
    }

    private void AddStartupItem(ToolStripMenuItem parent, string value, string label)
    {
        var item = new ToolStripMenuItem(label, null, (_, _) => _core.SetStartupStatus(value));
        _startupItems[value] = item;
        parent.DropDownItems.Add(item);
    }

    private void RefreshUi()
    {
        if (_exiting)
            return;

        var mode = _core.Mode;
        var masking = _core.MaskingEnabled;
        var chat = _core.Chat.State;

        foreach (var pair in _modeItems)
            pair.Value.Checked = masking && pair.Key == mode;
        _maskingItem.Checked = masking;
        _autoRepairItem.Checked = _core.AutoRepair;
        _lobbyItem.Checked = _core.LobbyChat;

        var startup = PresenceModes.TryParse(Settings.Current.StartupStatus, out var startupMode)
            ? startupMode.ToString().ToLowerInvariant()
            : "last";
        foreach (var pair in _startupItems)
            pair.Value.Checked = pair.Key == startup;

        var chatText = chat switch
        {
            ChatLinkState.Connected => "chat connected",
            ChatLinkState.Reconnecting => "chat reconnecting",
            _ => "waiting for login"
        };
        _chatItem.Text = $"{(_core.Game?.DisplayName ?? "Starting")}: {chatText}";

        var status = masking ? mode.Label() : "Real status";
        var tip = $"{AppInfo.Name}: {status}, {chatText}";
        _tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        _tray.Icon = AppIcons.Tray(mode, masking, chat == ChatLinkState.Reconnecting);

        _panel?.RefreshView();
    }

    // ---------------------------------------------------------------- actions

    private void ShowPanel()
    {
        if (_exiting)
            return;

        if (_panel is null || _panel.IsDisposed)
            _panel = new ControlPanel(_core, SwitchGame, RestartGame, Quit);

        _panel.RefreshView();
        _panel.Show();
        if (_panel.WindowState == FormWindowState.Minimized)
            _panel.WindowState = FormWindowState.Normal;
        _panel.Activate();
    }

    private void ShowBalloon(string message, bool force = false)
    {
        if (_exiting || (!force && !Settings.Current.Notifications))
            return;
        _tray.ShowBalloonTip(5000, AppInfo.Name, message, ToolTipIcon.None);
    }

    private void SwitchGame()
    {
        if (!Dialogs.Confirm("Close the Riot Client and your game, then choose another game?"))
            return;
        Relaunch("--pick-game");
    }

    private void RestartGame()
    {
        if (!Dialogs.Confirm("Close and restart the Riot Client and your game? Use this if chat won't come back."))
            return;
        Relaunch(_core.Game is null ? "" : $"--game {_core.Game.Id}");
    }

    private void Relaunch(string arguments)
    {
        try
        {
            RiotClient.CloseAll();
        }
        catch (UserFacingException e)
        {
            Dialogs.Error(e.Message);
            return;
        }

        arguments += $" --patchline {Quote(_options.Patchline)}";
        if (_options.RiotClientParams is not null)
            arguments += $" --riot-client-params {Quote(_options.RiotClientParams)}";
        if (_options.GameParams is not null)
            arguments += $" --game-params {Quote(_options.GameParams)}";
        if (_options.Verbose)
            arguments += " --verbose";

        Log.Info($"Relaunching Veil with: {arguments}");
        Process.Start(Application.ExecutablePath, arguments.Trim());
        ExitApp();
    }

    private void Quit()
    {
        if (!Dialogs.Confirm("Quit Veil? This also closes the Riot Client and your game, since their chat runs through Veil."))
            return;

        try
        {
            RiotClient.CloseAll();
        }
        catch (UserFacingException e)
        {
            Dialogs.Error(e.Message);
        }

        ExitApp();
    }

    private void ExitApp()
    {
        if (_exiting)
            return;
        _exiting = true;

        Log.Info("Veil is exiting.");
        _lifetime.Cancel();
        _core.Chat.Stop();
        _configProxy?.Dispose();

        if (_panel is not null && !_panel.IsDisposed)
        {
            _panel.AllowClose = true;
            _panel.Close();
        }

        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    private void OnUi(Action action)
    {
        if (_exiting || _ui.IsDisposed)
            return;

        try
        {
            if (_ui.InvokeRequired)
                _ui.BeginInvoke(action);
            else
                action();
        }
        catch (ObjectDisposedException)
        {
            // Exiting.
        }
        catch (InvalidOperationException)
        {
            // Exiting.
        }
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";
}
