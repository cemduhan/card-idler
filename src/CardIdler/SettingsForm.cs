using CardIdler.Core;

namespace CardIdler;

public sealed class SettingsForm : Form
{
    private readonly CheckBox pause = new() { Text = "Pause while I play a game, then resume", AutoSize = true };
    private readonly CheckBox startup = new() { Text = "Start with Windows, in the tray, and carry on idling", AutoSize = true };
    private readonly CheckBox warmUp = new() { Text = "Warm up games before collecting cards (until the app closes)", AutoSize = true, Margin = new Padding(3, 16, 3, 3) };
    private readonly CheckBox awake = new() { Text = "Keep the PC awake while idling (the screen can still turn off)", AutoSize = true };
    private readonly CheckBox hold = new() { Text = "Leave out games under 2 hours until I allow them", AutoSize = true };
    private readonly CheckBox values = new() { Text = "Show what my cards are worth", AutoSize = true };
    private readonly CheckBox updates = new() { Text = "Tell me when there is a new version (asks GitHub once a day)", AutoSize = true, Margin = new Padding(3, 3, 3, 12) };
    private readonly ComboBox currency = new() { Width = 220, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Currency" };
    private readonly NumericUpDown stall = new()
    {
        Minimum = (decimal)Preferences.MinStallHours, Maximum = (decimal)Preferences.MaxStallHours, DecimalPlaces = 1, Increment = 0.5m, Width = 70,
        AccessibleName = "Hours without a card before moving on",
    };
    private readonly NumericUpDown hours = new()
    {
        Minimum = (decimal)Preferences.MinHours, Maximum = (decimal)Preferences.MaxHours, DecimalPlaces = 1, Increment = 0.5m, Width = 70,
        AccessibleName = "Hours per game",
    };
    private readonly NumericUpDown games = new()
    {
        Minimum = 1, Maximum = Preferences.MaxGames, Width = 70, AccessibleName = "Games at once",
    };

    public bool StartWithWindows => startup.Checked;

    public SettingsForm(Preferences preferences, bool startWithWindows)
    {
        Text = "Settings";
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        startup.Checked = startWithWindows;
        pause.Checked = preferences.PauseWhilePlaying;
        awake.Checked = preferences.KeepAwake;
        hold.Checked = preferences.HoldRefundable;
        updates.Checked = preferences.CheckForUpdates;
        values.Checked = preferences.ShowCardValues;
        currency.Items.Add("Automatic (same as Steam)");
        foreach (Currency c in Currency.All) currency.Items.Add($"{c.Name} ({c.Code})");
        currency.SelectedIndex = 1 + Currency.All.ToList().FindIndex(c => c.Code == preferences.Currency); // not found is -1
        values.CheckedChanged += (_, _) => currency.Enabled = values.Checked;
        currency.Enabled = values.Checked;
        stall.Value = (decimal)preferences.StallHours;
        warmUp.Checked = preferences.WarmUp;
        hours.Value = (decimal)preferences.WarmUpHours;
        games.Value = preferences.WarmUpGames;
        warmUp.CheckedChanged += (_, _) => hours.Enabled = games.Enabled = warmUp.Checked;
        hours.Enabled = games.Enabled = warmUp.Checked;

        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(90, 32) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 32) };
        AcceptButton = ok;
        CancelButton = cancel;

        var about = new LinkLabel { Text = "About Card Idler", AutoSize = true, Margin = new Padding(16, 11, 3, 3) };
        about.LinkClicked += (_, _) =>
        {
            using var window = new AboutForm();
            window.ShowDialog(this);
        };

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        layout.Controls.AddRange([
            startup,
            MakeNote("Idling only carries on by itself if it was running when the app last closed."),
            pause,
            awake,
            hold,
            MakeNote("Protects possible refunds. Purchase dates aren't known, so older unplayed games are left out too. " +
                     "To allow one, select it and press Allow."),
            MakeRow("Move on after", stall, new Label { Text = "hours without a card", AutoSize = false, Size = new Size(160, 27), TextAlign = ContentAlignment.MiddleLeft }),
            values,
            MakeRow("Currency", currency),
            MakeNote("Values are estimates after Steam's fees. Once a day, gets average prices from steamcardexchange.net, " +
                     "a fan site, and exchange rates from exchangerate-api.com. Your games and account aren't sent."),
            warmUp,
            MakeRow("Hours per game", hours),
            MakeRow("Games at once", games),
            MakeNote("Some accounts get no cards from a game until it has a few hours of playtime. " +
                     "Warm-up builds those hours for many games together. It can take them past Steam's " +
                     "2-hour refund limit, so exclude any game you might return."),
            updates,
            MakeRow(null, ok, cancel, about),
        ]);
        Controls.Add(layout);
    }

    public void ApplyTo(Preferences preferences)
    {
        preferences.PauseWhilePlaying = pause.Checked;
        preferences.KeepAwake = awake.Checked;
        preferences.HoldRefundable = hold.Checked;
        preferences.CheckForUpdates = updates.Checked;
        preferences.ShowCardValues = values.Checked;
        preferences.DropValueOrder();
        preferences.Currency = currency.SelectedIndex > 0 ? Currency.All[currency.SelectedIndex - 1].Code : "";
        preferences.StallHours = (double)stall.Value;
        preferences.WarmUp = warmUp.Checked;
        preferences.WarmUpHours = (double)hours.Value;
        preferences.WarmUpGames = (int)games.Value;
    }

    private static Label MakeNote(string text) => new()
    {
        Text = text, AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(20, 2, 3, 12),
    };

    private static FlowLayoutPanel MakeRow(string label, params Control[] controls)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(label == null ? 0 : 17, 0, 0, 0) };
        if (label != null)
            row.Controls.Add(new Label { Text = label, AutoSize = false, Size = new Size(130, 27), TextAlign = ContentAlignment.MiddleLeft });
        row.Controls.AddRange(controls);
        return row;
    }
}
