using CardIdler.Core;

namespace CardIdler;

/// <summary>A row of numbers from the drop history.</summary>
public sealed class StatsBar : TableLayoutPanel
{
    private readonly (Label Value, Label Caption)[] tiles = new (Label, Label)[6];
    private readonly ToolTip hint = new();

    public StatsBar()
    {
        Dock = DockStyle.Bottom;
        AutoSize = true;
        Padding = new Padding(7, 6, 7, 8);
        ColumnCount = tiles.Length;
        for (int i = 0; i < tiles.Length; i++)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / tiles.Length));
            var value = new Label { AutoSize = true, Font = new Font("Segoe UI", 13, FontStyle.Bold), Margin = Padding.Empty };
            var caption = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = Padding.Empty };
            var tile = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            tile.Controls.AddRange([value, caption]);
            Controls.Add(tile, i, 0);
            tiles[i] = (value, caption);
        }
        const string average = "Idle time divided by the cards it gave. Only games idled one at a time while the app watched them count.";
        foreach (Label label in new[] { tiles[4].Value, tiles[4].Caption }) hint.SetToolTip(label, average);
        foreach (Label label in new[] { tiles[5].Value, tiles[5].Caption })
            hint.SetToolTip(label, "Nonstop idling at your average, without excluded games and games left out under 2 hours.");
    }

    /// <summary>cardsToCollect leaves out games that won't get a turn.</summary>
    public void Update(DropStats stats, int cardsLeft, int cardsToCollect)
    {
        int leftOut = cardsLeft - cardsToCollect;
        Set(0, cardsLeft.ToString(), "Cards left" + (leftOut > 0 ? $" ({leftOut} left out)" : ""));
        Set(1, stats.Today.ToString(), "Cards today");
        Set(2, stats.LastWeek.ToString(), "Last 7 days");
        Set(3, stats.Total.ToString(), stats.Since == null ? "Total" : $"Since {stats.Since.Value.LocalDateTime:d MMM yyyy}");
        Set(4, stats.MinutesPerCard == null ? "-" : DropStats.FormatTime(stats.MinutesPerCard.Value),
            (stats.MinutesPerCard == null ? $"Average ({stats.TimedCards} of {DropStats.EnoughTimedCards} timed)" : "Average per card"));
        Set(5, stats.MinutesPerCard == null ? "-" : DropStats.FormatTime(stats.MinutesPerCard.Value * cardsToCollect), "Time left");
    }

    private void Set(int tile, string value, string caption)
    {
        tiles[tile].Value.Text = value;
        tiles[tile].Caption.Text = caption;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) hint.Dispose();
        base.Dispose(disposing);
    }
}