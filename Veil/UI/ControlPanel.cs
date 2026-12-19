using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using Veil.Chat;
using Veil.Presence;
using Veil.Riot;

namespace Veil.UI;

/// <summary>The main window: status, chat health and settings in one place.</summary>
internal sealed class ControlPanel : Form
{
    private readonly VeilCore _core;
    private readonly Dictionary<PresenceMode, ModeButton> _modeButtons = new();
    private readonly CheckBox _masking;
    private readonly CheckBox _autoRepair;
    private readonly CheckBox _lobbyChat;
    private readonly CheckBox _notifications;
    private readonly Label _gameLabel;
    private readonly Label _maskingHint;
    private readonly StatusDot _chatDot;
    private readonly Label _chatLabel;
    private readonly Label _chatDetail;
    private readonly ComboBox _startupStatus;
    private readonly ComboBox _launchGame;
    private bool _updatingCombos;

    public ControlPanel(VeilCore core, Action switchGame, Action restartGame, Action quit)
    {
        _core = core;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.ApplyToForm(this);
        Text = AppInfo.Title;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(20, 16, 20, 18);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };

        // Header
        var title = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        title.Controls.Add(new Label { Text = AppInfo.Name, Font = Theme.Title, AutoSize = true, Margin = new Padding(0, 0, 6, 0) });
        title.Controls.Add(new Label { Text = "v" + AppInfo.Version, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, 9, 0, 0) });
        layout.Controls.Add(title);
        _gameLabel = Theme.MutedLabel("");
        layout.Controls.Add(_gameLabel);

        // Status
        layout.Controls.Add(Theme.SectionLabel("How friends see you"));
        var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        foreach (var mode in PresenceModes.All)
        {
            var button = new ModeButton(mode);
            button.Click += (_, _) => _core.SetMode(mode);
            _modeButtons[mode] = button;
            modes.Controls.Add(button);
        }

        layout.Controls.Add(modes);
        _masking = Theme.Toggle("Hide my real status", on => _core.SetMasking(on));
        _masking.Margin = new Padding(0, 10, 0, 0);
        layout.Controls.Add(_masking);
        _maskingHint = Theme.MutedLabel("");
        layout.Controls.Add(_maskingHint);

        // Chat
        layout.Controls.Add(Theme.SectionLabel("Chat connection"));
        var chatRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _chatDot = new StatusDot { Margin = new Padding(0, 5, 6, 0) };
        _chatLabel = new Label { AutoSize = true, Font = Theme.ButtonFont, Margin = new Padding(0, 1, 0, 0) };
        chatRow.Controls.Add(_chatDot);
        chatRow.Controls.Add(_chatLabel);
        layout.Controls.Add(chatRow);
        _chatDetail = Theme.MutedLabel("");
        _chatDetail.MaximumSize = new Size(440, 0);
        layout.Controls.Add(_chatDetail);

        var repair = Theme.FlatButton("Repair chat now", (_, _) => _core.RepairChat(), true);
        repair.Margin = new Padding(0, 10, 0, 2);
        layout.Controls.Add(repair);
        _autoRepair = Theme.Toggle("Repair chat automatically when the connection dies", on => _core.SetAutoRepair(on));
        layout.Controls.Add(_autoRepair);
        _lobbyChat = Theme.Toggle("Keep lobby, party and champion-select chat while hidden", on => _core.SetLobbyChat(on));
        layout.Controls.Add(_lobbyChat);

        // Settings
        layout.Controls.Add(Theme.SectionLabel("When Veil starts"));
        var settingsGrid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        settingsGrid.Controls.Add(GridLabel("Status"));
        _startupStatus = Combo(new object[] { "Same as last time" }.Concat(PresenceModes.All.Select(m => (object)m.Label())).ToArray());
        _startupStatus.SelectedIndexChanged += (_, _) => OnStartupStatusChanged();
        settingsGrid.Controls.Add(_startupStatus);
        settingsGrid.Controls.Add(GridLabel("Game"));
        _launchGame = Combo(new object[] { "Ask every time" }.Concat(RiotGame.All).ToArray());
        _launchGame.SelectedIndexChanged += (_, _) => OnLaunchGameChanged();
        settingsGrid.Controls.Add(_launchGame);
        layout.Controls.Add(settingsGrid);
        _notifications = Theme.Toggle("Show notifications", on => _core.SetNotifications(on));
        layout.Controls.Add(_notifications);

        // Actions
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 20, 0, 0) };
        actions.Controls.Add(Theme.FlatButton("Switch game…", (_, _) => switchGame()));
        actions.Controls.Add(Theme.FlatButton("Restart game", (_, _) => restartGame()));
        actions.Controls.Add(Theme.FlatButton("Open log", (_, _) => OpenLog()));
        actions.Controls.Add(Theme.FlatButton("Quit Veil", (_, _) => quit()));
        layout.Controls.Add(actions);

        Controls.Add(layout);
        ResumeLayout(true);

        _core.StateChanged += OnCoreChanged;
        _core.Chat.StateChanged += OnCoreChanged;
        RefreshView();
    }

    /// <summary>Set by the tray app when Veil is exiting; otherwise closing only hides the window.</summary>
    public bool AllowClose { get; set; }

    public void RefreshView()
    {
        var mode = _core.Mode;
        var masking = _core.MaskingEnabled;

        _gameLabel.Text = _core.Game is null ? "Starting…" : $"Playing {_core.Game.DisplayName}";
        foreach (var pair in _modeButtons)
        {
            pair.Value.Selected = masking && pair.Key == mode;
            pair.Value.Dimmed = !masking;
        }

        Theme.SetQuietly(_masking, masking);
        _maskingHint.Text = masking
            ? $"Friends see you as {mode.Label().ToLowerInvariant()}. Changes apply instantly, no restart needed."
            : "Off: friends see your real status. Pick a status above to hide again.";

        switch (_core.Chat.State)
        {
            case ChatLinkState.Connected:
                _chatDot.Color = Theme.Good;
                _chatLabel.Text = "Connected";
                _chatDetail.Text = _core.AutoRepair
                    ? "Veil keeps an eye on the connection and reconnects it if it dies."
                    : "Auto-repair is off. Use \"Repair chat now\" if chat stops working.";
                break;
            case ChatLinkState.Reconnecting:
                _chatDot.Color = Theme.Danger;
                _chatLabel.Text = "Reconnecting…";
                _chatDetail.Text = _core.Chat.LastProblem is { } problem
                    ? $"Last problem: {problem}. The Riot Client reconnects automatically."
                    : "The Riot Client reconnects automatically.";
                break;
            default:
                _chatDot.Color = Theme.Warning;
                _chatLabel.Text = "Waiting for the Riot Client";
                _chatDetail.Text = "Chat connects after you log in.";
                break;
        }

        Theme.SetQuietly(_autoRepair, _core.AutoRepair);
        Theme.SetQuietly(_lobbyChat, _core.LobbyChat);
        Theme.SetQuietly(_notifications, Settings.Current.Notifications);

        _updatingCombos = true;
        _startupStatus.SelectedIndex = PresenceModes.TryParse(Settings.Current.StartupStatus, out var startup)
            ? Array.IndexOf(PresenceModes.All, startup) + 1
            : 0;
        var defaultGame = RiotGame.Find(Settings.Current.DefaultGame);
        _launchGame.SelectedIndex = defaultGame is null ? 0 : Array.IndexOf(RiotGame.All, defaultGame) + 1;
        _updatingCombos = false;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _core.StateChanged -= OnCoreChanged;
            _core.Chat.StateChanged -= OnCoreChanged;
        }

        base.Dispose(disposing);
    }

    private void OnCoreChanged(object? sender, EventArgs e)
    {
        if (IsHandleCreated && !IsDisposed)
            BeginInvoke(new Action(RefreshView));
    }

    private void OnStartupStatusChanged()
    {
        if (_updatingCombos)
            return;
        var index = _startupStatus.SelectedIndex;
        _core.SetStartupStatus(index <= 0 ? "last" : PresenceModes.All[index - 1].ToString().ToLowerInvariant());
    }

    private void OnLaunchGameChanged()
    {
        if (_updatingCombos)
            return;
        var game = _launchGame.SelectedItem as RiotGame;
        Settings.Update(s => s.DefaultGame = game?.Id);
    }

    private static void OpenLog()
    {
        try
        {
            System.Diagnostics.Process.Start("notepad.exe", $"\"{Log.FilePath}\"");
        }
        catch (Exception e)
        {
            Dialogs.Error($"Couldn't open the log: {e.Message}\n\n{Log.FilePath}");
        }
    }

    private static Label GridLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Theme.Muted,
        Margin = new Padding(0, 7, 14, 4)
    };

    private static ComboBox Combo(object[] items)
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Width = 220,
            Margin = new Padding(0, 3, 0, 3),
            DrawMode = DrawMode.OwnerDrawFixed
        };
        combo.Items.AddRange(items);
        combo.DrawItem += (_, e) =>
        {
            var selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var background = new SolidBrush(selected ? Theme.Accent : Theme.Surface))
                e.Graphics.FillRectangle(background, e.Bounds);
            if (e.Index >= 0)
                TextRenderer.DrawText(e.Graphics, combo.Items[e.Index].ToString(), combo.Font, e.Bounds,
                    selected ? Color.White : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };
        return combo;
    }

    /// <summary>A large status choice with a colored dot.</summary>
    private sealed class ModeButton : Button
    {
        private readonly PresenceMode _mode;
        private bool _hover;
        private bool _selected;
        private bool _dimmed;

        public ModeButton(PresenceMode mode)
        {
            _mode = mode;
            Text = mode.Label();
            AccessibleName = $"Appear {mode.Label()}";
            Size = new Size(104, 44);
            Margin = new Padding(0, 0, 8, 0);
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                Invalidate();
            }
        }

        public bool Dimmed
        {
            get => _dimmed;
            set
            {
                if (_dimmed == value) return;
                _dimmed = value;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.Background);

            var scale = DeviceDpi / 96f;
            var color = _mode.Color();
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            var fill = _selected ? Theme.Blend(Theme.Surface, color, 0.22f) : _hover ? Theme.SurfaceHover : Theme.Surface;

            using (var path = Theme.RoundedRect(rect, 8 * scale))
            {
                using (var brush = new SolidBrush(fill))
                    g.FillPath(brush, path);
                using (var pen = new Pen(_selected ? color : Theme.Border, _selected ? 2 * scale : 1))
                    g.DrawPath(pen, path);
            }

            var dot = 10 * scale;
            var dotX = 12 * scale;
            var dotColor = _dimmed ? Theme.Blend(color, Theme.Surface, 0.55f) : color;
            using (var brush = new SolidBrush(dotColor))
                g.FillEllipse(brush, dotX, (Height - dot) / 2f, dot, dot);

            var textRect = new Rectangle((int)(dotX + dot + 8 * scale), 0, Width - (int)(dotX + dot + 8 * scale), Height);
            TextRenderer.DrawText(g, Text, Theme.ButtonFont, textRect, _dimmed ? Theme.Muted : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix);

            if (Focused && ShowFocusCues)
            {
                using var focus = new Pen(Theme.Accent, 1) { DashStyle = DashStyle.Dot };
                g.DrawRectangle(focus, 3, 3, Width - 7, Height - 7);
            }
        }
    }

    private sealed class StatusDot : Control
    {
        private Color _color = Theme.Muted;

        public StatusDot()
        {
            Size = new Size(10, 10);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        public Color Color
        {
            get => _color;
            set
            {
                _color = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(_color);
            e.Graphics.FillEllipse(brush, 0, 0, Width - 1, Height - 1);
        }
    }
}
