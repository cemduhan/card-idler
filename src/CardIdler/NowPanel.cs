using CardIdler.Core;

namespace CardIdler;

/// <summary>Shows what is being idled now, its cards left and the time until something happens.</summary>
public sealed class NowPanel : TableLayoutPanel
{
    private readonly PictureBox picture = new() { Size = new Size(32, 32), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(3, 3, 6, 0) };
    private readonly Label title = MakeLabel(true), state = MakeLabel(false);
    private readonly Label cards = MakeLabel(true), cardsCaption = MakeLabel(false);
    private readonly Label time = MakeLabel(true), timeCaption = MakeLabel(false);
    private readonly GameIcons icons;
    private uint? pictured;

    public NowPanel(GameIcons icons)
    {
        this.icons = icons;
        Dock = DockStyle.Top;
        AutoSize = true;
        Padding = new Padding(7, 0, 7, 8);
        ColumnCount = 4;
        RowCount = 2;
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (Label label in new[] { title, state })
        {
            // A long name is cut off with dots instead of pushing the numbers away.
            label.AutoSize = false;
            label.AutoEllipsis = true;
            label.Height = label.PreferredHeight;
            label.Dock = DockStyle.Fill;
        }
        foreach (Label label in new[] { cards, cardsCaption, time, timeCaption }) label.Margin = new Padding(16, 0, 3, 0);
        Controls.Add(picture, 0, 0);
        SetRowSpan(picture, 2);
        Controls.Add(title, 1, 0);
        Controls.Add(state, 1, 1);
        Controls.Add(cards, 2, 0);
        Controls.Add(cardsCaption, 2, 1);
        Controls.Add(time, 3, 0);
        Controls.Add(timeCaption, 3, 1);
    }

    /// <summary>Without a game there is no picture; numbers left out stay empty.</summary>
    public void Update(CardGame game, string titleText, string stateText, int? cardsLeft = null, string left = "", string leftCaption = "")
    {
        SetPicture(game);
        title.Text = titleText;
        state.Text = stateText;
        cards.Text = cardsLeft?.ToString() ?? "";
        cardsCaption.Text = cardsLeft == null ? "" : game != null ? "Cards left in this game" : "Cards left in these games";
        time.Text = left;
        timeCaption.Text = leftCaption;
    }

    private void SetPicture(CardGame game)
    {
        picture.Visible = game != null;
        if (game == null || (pictured == game.AppId && picture.Image?.Width == picture.Width)) return;
        Image old = picture.Image;
        picture.Image = icons.MakePicture(game, picture.Width);
        pictured = game.AppId;
        old?.Dispose();
    }

    private static Label MakeLabel(bool large) => new()
    {
        AutoSize = true, UseMnemonic = false, Margin = Padding.Empty,
        Font = large ? new Font("Segoe UI", 13, FontStyle.Bold) : null,
        ForeColor = large ? SystemColors.ControlText : SystemColors.GrayText,
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing) picture.Image?.Dispose();
        base.Dispose(disposing);
    }
}