using CardIdler.Core;

namespace CardIdler;

public sealed class SettingsForm : Form
{
    private readonly CheckBox pause = new() { Text = "Pause while I play a game, then resume", AutoSize = true };
    private readonly CheckBox warmUp = new() { Text = "Warm up games before collecting cards", AutoSize = true, Margin = new Padding(3, 16, 3, 3) };
    private readonly NumericUpDown hours = new()
    {
        Minimum = (decimal)Preferences.MinHours, Maximum = (decimal)Preferences.MaxHours, DecimalPlaces = 1, Increment = 0.5m, Width = 70,
        AccessibleName = "Hours per game",
    };
    private readonly NumericUpDown games = new()
    {
        Minimum = 1, Maximum = Preferences.MaxGames, Width = 70, AccessibleName = "Games at once",
    };

    public SettingsForm(Preferences preferences)
    {
        Text = "Settings";
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        pause.Checked = preferences.PauseWhilePlaying;
        warmUp.Checked = preferences.WarmUp;
        hours.Value = (decimal)preferences.WarmUpHours;
        games.Value = preferences.WarmUpGames;
        warmUp.CheckedChanged += (_, _) => hours.Enabled = games.Enabled = warmUp.Checked;
        hours.Enabled = games.Enabled = warmUp.Checked;

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 32) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 32) };
        AcceptButton = ok;
        CancelButton = cancel;

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        layout.Controls.AddRange([
            pause,
            warmUp,
            MakeRow("Hours per game", hours),
            MakeRow("Games at once", games),
            new Label
            {
                AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(20, 6, 3, 16),
                Text = "Some accounts get no cards from a game until it has a few hours of playtime. " +
                       "Warm-up builds those hours for many games together. It can take them past Steam's " +
                       "2-hour refund limit, so exclude any game you might return.",
            },
            MakeRow(null, ok, cancel),
        ]);
        Controls.Add(layout);
    }

    public void ApplyTo(Preferences preferences)
    {
        preferences.PauseWhilePlaying = pause.Checked;
        preferences.WarmUp = warmUp.Checked;
        preferences.WarmUpHours = (double)hours.Value;
        preferences.WarmUpGames = (int)games.Value;
    }

    private static FlowLayoutPanel MakeRow(string label, params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(label == null ? 0 : 17, 0, 0, 0) };
        if (label != null)
            row.Controls.Add(new Label { Text = label, AutoSize = false, Size = new Size(130, 27), TextAlign = ContentAlignment.MiddleLeft });
        row.Controls.AddRange(controls);
        return row;
    }
}
