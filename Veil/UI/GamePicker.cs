using System.Drawing;
using System.Windows.Forms;
using Veil.Riot;

namespace Veil.UI;

/// <summary>Asks which Riot game to launch.</summary>
internal sealed class GamePicker : Form
{
    private readonly CheckBox _remember;

    public GamePicker()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Theme.ApplyToForm(this);
        Text = AppInfo.Title;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };

        layout.Controls.Add(new Label
        {
            Text = "Which game do you want to play?",
            Font = new Font("Segoe UI Semibold", 12f),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        });
        layout.Controls.Add(Theme.MutedLabel("Veil starts it for you and controls how you appear to friends."));

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 14, 0, 0) };
        var tips = new ToolTip();
        foreach (var game in RiotGame.All)
        {
            var image = game.LoadImage();
            var tile = new Button
            {
                Size = new Size(232, 92),
                Margin = new Padding(0, 0, 10, 10),
                FlatStyle = FlatStyle.Flat,
                BackColor = Theme.Surface,
                BackgroundImage = image,
                BackgroundImageLayout = ImageLayout.Zoom,
                Cursor = Cursors.Hand,
                AccessibleName = game.DisplayName,
                Text = image is null ? game.DisplayName : string.Empty,
                Tag = game
            };
            tile.FlatAppearance.BorderColor = Theme.Border;
            tile.FlatAppearance.MouseOverBackColor = Theme.SurfaceHover;
            tile.MouseEnter += (_, _) => tile.FlatAppearance.BorderColor = Theme.Accent;
            tile.MouseLeave += (_, _) => tile.FlatAppearance.BorderColor = Theme.Border;
            tile.Click += (_, _) => Choose(game);
            tips.SetToolTip(tile, game.DisplayName);
            grid.Controls.Add(tile);
        }

        layout.Controls.Add(grid);

        _remember = Theme.Toggle("Remember my choice and skip this screen next time", _ => { });
        layout.Controls.Add(_remember);
        layout.Controls.Add(Theme.MutedLabel("You can change this later in the Veil control panel."));

        Controls.Add(layout);
        ResumeLayout(true);
    }

    public RiotGame? Selected { get; private set; }
    public bool Remember => _remember.Checked;

    private void Choose(RiotGame game)
    {
        Selected = game;
        DialogResult = DialogResult.OK;
    }
}
