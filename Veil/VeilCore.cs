using System;
using System.Threading.Tasks;
using Veil.Chat;
using Veil.Presence;
using Veil.Riot;

namespace Veil;

/// <summary>
///     The single source of truth for what friends see. The tray menu, the control panel and chat
///     commands all go through here, so every way of changing your status behaves the same.
/// </summary>
internal sealed class VeilCore
{
    private volatile PresenceMode _mode;
    private volatile bool _masking = true;

    public VeilCore()
    {
        _mode = Settings.Current.ResolveStartupMode();
        Chat = new ChatProxy(this);
    }

    public ChatProxy Chat { get; }
    public RiotGame? Game { get; set; }

    public PresenceMode Mode => _mode;

    /// <summary>When false, friends see your real status and Veil only forwards traffic.</summary>
    public bool MaskingEnabled => _masking;

    public bool LobbyChat => Settings.Current.LobbyChat;
    public bool AutoRepair => Settings.Current.AutoRepair;

    public event EventHandler? StateChanged;
    public event EventHandler<string>? Notification;

    /// <summary>Switches status live; no game restart needed. Returns false if nothing changed.</summary>
    public bool SetMode(PresenceMode mode)
    {
        if (mode == _mode && _masking)
            return false;

        _mode = mode;
        _masking = true;
        Settings.Update(s => s.LastStatus = mode);
        Log.Info($"Status set to {mode.Label()}.");
        OnStateChanged();
        _ = ApplyAsync($"You now appear {mode.Label().ToLowerInvariant()} to your friends.");
        return true;
    }

    public void SetMasking(bool enabled)
    {
        if (enabled == _masking)
            return;

        _masking = enabled;
        Log.Info(enabled ? "Status hiding enabled." : "Status hiding disabled.");
        OnStateChanged();
        _ = ApplyAsync(enabled
            ? $"Veil is on. You appear {_mode.Label().ToLowerInvariant()}."
            : "Veil is off. Friends now see your real status.");
    }

    public void SetLobbyChat(bool enabled)
    {
        Settings.Update(s => s.LobbyChat = enabled);
        OnStateChanged();
        _ = Chat.BroadcastBotMessageAsync(enabled
            ? "Lobby chat on. It applies the next time you join a lobby."
            : "Lobby chat off while hidden. It applies the next time you join a lobby.");
    }

    public void SetAutoRepair(bool enabled)
    {
        Settings.Update(s => s.AutoRepair = enabled);
        OnStateChanged();
    }

    public void SetNotifications(bool enabled)
    {
        Settings.Update(s => s.Notifications = enabled);
        OnStateChanged();
    }

    public void SetStartupStatus(string value)
    {
        Settings.Update(s => s.StartupStatus = value);
        OnStateChanged();
    }

    /// <summary>Forces a clean chat reconnect. The Riot Client reconnects by itself within seconds.</summary>
    public void RepairChat()
    {
        var dropped = Chat.Repair("repair requested");
        Log.Info($"Manual chat repair: dropped {dropped} connection(s).");
        Notify(dropped > 0
            ? "Repairing chat… it should be back in a few seconds."
            : "There's no chat connection right now. The Riot Client reconnects on its own; if it doesn't, use \"Restart game\".",
            force: true);
    }

    public string DescribeStatus() => _masking
        ? $"You appear {_mode.Label().ToLowerInvariant()} to your friends."
        : "Veil is off: friends see your real status.";

    public void Notify(string message, bool force = false)
    {
        Log.Info($"Notice: {message}");
        if (force || Settings.Current.Notifications)
            Notification?.Invoke(this, message);
    }

    public void OnChatSessionReady(ChatSession session)
    {
        if (Settings.Current.IntroShown)
            return;

        Settings.Update(s => s.IntroShown = true);
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
            await session.SendBotMessageAsync($"This is Veil. {DescribeStatus()} The game may show something else, but this is what friends see.").ConfigureAwait(false);
            await Task.Delay(300).ConfigureAwait(false);
            await session.SendBotMessageAsync("Message me online, away, mobile or offline to switch instantly, without restarting the game.").ConfigureAwait(false);
            await Task.Delay(300).ConfigureAwait(false);
            await session.SendBotMessageAsync("If chat stops working, send repair. Send help to see all commands. The same options are in the Veil tray icon.").ConfigureAwait(false);
        });
    }

    public async Task HandleCommandAsync(string text, ChatSession from)
    {
        try
        {
            var command = ChatCommand.Parse(text);
            switch (command.Kind)
            {
                case ChatCommandKind.SetMode:
                    if (!SetMode(command.Mode))
                        await from.SendBotMessageAsync(DescribeStatus()).ConfigureAwait(false);
                    break;

                case ChatCommandKind.EnableMasking:
                    if (_masking)
                        await from.SendBotMessageAsync("Veil is already on. " + DescribeStatus()).ConfigureAwait(false);
                    else
                        SetMasking(true);
                    break;

                case ChatCommandKind.DisableMasking:
                    if (!_masking)
                        await from.SendBotMessageAsync("Veil is already off.").ConfigureAwait(false);
                    else
                        SetMasking(false);
                    break;

                case ChatCommandKind.Status:
                    await from.SendBotMessageAsync(DescribeStatus() +
                                                   $" Lobby chat: {(LobbyChat ? "on" : "off")}. Auto-repair: {(AutoRepair ? "on" : "off")}.")
                        .ConfigureAwait(false);
                    break;

                case ChatCommandKind.Repair:
                    await from.SendBotMessageAsync("Reconnecting chat. It'll be back in a few seconds.").ConfigureAwait(false);
                    await Task.Delay(500).ConfigureAwait(false);
                    RepairChat();
                    break;

                case ChatCommandKind.LobbyChatOn:
                    SetLobbyChat(true);
                    break;

                case ChatCommandKind.LobbyChatOff:
                    SetLobbyChat(false);
                    break;

                case ChatCommandKind.Help:
                    await from.SendBotMessageAsync(ChatCommand.HelpText).ConfigureAwait(false);
                    break;

                default:
                    await from.SendBotMessageAsync("I didn't get that. Send help to see what I can do.").ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception e)
        {
            Log.Warn("Chat command failed", e);
        }
    }

    private async Task ApplyAsync(string message)
    {
        try
        {
            await Chat.RefreshPresenceAsync().ConfigureAwait(false);
            await Chat.BroadcastBotMessageAsync(message).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Warn("Applying status failed", e);
        }
    }

    private void OnStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
