using CardIdler.Core;

namespace CardIdler;

/// <summary>What cards are worth, ready to show. Left is null while there are no prices, Dropped when it is nothing.</summary>
public sealed record CardValue(string Left, string Dropped, string Details);

/// <summary>A row of numbers from the drop history.</summary>
public sealed class StatsBar : TableLayoutPanel
{
    private readonly (Label Value, Label Caption)[] tiles = new (Label, Label)[7];
    private readonly Control valueTile;
    private readonly ToolTip hint = new();

    public StatsBar()
    {
        Dock = DockStyle.Bottom;
        AutoSize = true;
        Padding = new Padding(7, 6, 7, 8);
        for (int i = 0; i < tiles.Length; i++)
        {
            var value = new Label { AutoSize = true, Font = new Font("Segoe UI", 13, FontStyle.Bold), Margin = Padding.Empty };
            var caption = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = Padding.Empty };
            var tile = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
            tile.Controls.AddRange([value, caption]);
            tiles[i] = (value, caption);
            if (i < tiles.Length - 1) Controls.Add(tile, i, 0);
            else valueTile = tile; // only added while card values are on
        }
        ShareWidth(tiles.Length - 1);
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

    /// <summary>What the cards are worth, or null while card values are off.</summary>
    public void UpdateValue(CardValue value)
    {
        bool shown = valueTile.Parent != null;
        if (shown != (value != null))
        {
            SuspendLayout();
            if (shown) Controls.Remove(valueTile);
            else Controls.Add(valueTile, tiles.Length - 1, 0);
            ShareWidth(shown ? tiles.Length - 1 : tiles.Length);
            ResumeLayout();
        }
        if (value == null) return;
        Set(6, value.Left ?? "-", "Value left" + (value.Dropped != null ? $" ({value.Dropped} dropped)" : ""));
        foreach (Label label in new[] { tiles[6].Value, tiles[6].Caption })
            if (hint.GetToolTip(label) != value.Details) hint.SetToolTip(label, value.Details);
    }

    private void ShareWidth(int columns)
    {
        ColumnStyles.Clear();
        ColumnCount = columns;
        for (int i = 0; i < columns; i++) ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
    }

    private void Set(int tile, string value, string caption)
    {
        tiles[tile].Value.Text = value;
        tiles[tile].Caption.Text = caption;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hint.Dispose();
            valueTile.Dispose(); // not among the controls while card values are off
        }
        base.Dispose(disposing);
    }
}