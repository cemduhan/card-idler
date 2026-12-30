using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CardIdler.Core;

namespace CardIdler;

/// <summary>A game's picture or, without one, a colored tile with its first letter.</summary>
public sealed class GameTile(uint appId, string name, GamePictures pictures)
{
    private static readonly IBrush[] Colors =
        [Brushes.SteelBlue, Brushes.SeaGreen, Brushes.IndianRed, Brushes.MediumPurple, Brushes.Peru, Brushes.SlateGray, Brushes.Teal];

    public Bitmap Picture => pictures.GetSmall(appId); // only read for rows that are on screen
    public bool HasPicture => Picture != null;
    public IBrush Color => Colors[appId % Colors.Length];
    public string Letter => (name ?? "").Where(char.IsLetterOrDigit).Take(1).Select(c => char.ToUpper(c).ToString()).FirstOrDefault("?");
}

/// <summary>One game in the list.</summary>
public sealed class GameRow(uint appId, GamePictures pictures) : Observable
{
    public uint AppId => appId;
    public GameTile Tile { get; private set; }
    public string Name { get; private set; }
    public string Details { get; private set; }
    public string State { get; private set; }
    public string Value { get; private set; }
    public double Fade { get; private set; } = 1;

    public void Update(CardGame game, string state, string value, bool leftOut)
    {
        string details = $"{game.DropsRemaining} {(game.DropsRemaining == 1 ? "card" : "cards")} left  ·  {game.HoursPlayed.ToString("0.0", CultureInfo.CurrentCulture)} hours played";
        double fade = leftOut || game.DropsRemaining == 0 ? 0.45 : 1;
        if (Name == game.Name && Details == details && State == state && Value == value && Fade == fade) return;
        if (Name != game.Name) Tile = new GameTile(appId, game.Name, pictures);
        (Name, Details, State, Value, Fade) = (game.Name, details, state, value, fade);
        Refresh();
    }
}
