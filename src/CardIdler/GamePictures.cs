using Avalonia.Media.Imaging;
using CardIdler.Core;

namespace CardIdler;

/// <summary>
/// The games' pictures. They come from what Steam has already saved on this PC, so nothing is
/// downloaded. Null for a game without one.
/// </summary>
public sealed class GamePictures(string steamFolder)
{
    // Twice the size of a row's picture, for sharp ones on high-resolution screens.
    private const int SmallWidth = 224, WideWidth = 1280;

    private readonly Dictionary<uint, Bitmap> small = [];
    private uint wideGame;
    private Bitmap wide;

    public Bitmap GetSmall(uint appId)
    {
        if (!small.TryGetValue(appId, out Bitmap picture))
            small[appId] = picture = Load(IconFiles.FindPicture(steamFolder, appId, "header.jpg", "library_header.jpg"), SmallWidth)
                ?? Load(IconFiles.Find(steamFolder, appId), null);
        return picture;
    }

    /// <summary>For the top of the window. Only the last one is kept, because they are large.</summary>
    public Bitmap GetWide(uint appId)
    {
        if (appId == wideGame) return wide;
        wideGame = appId;
        return wide = Load(IconFiles.FindPicture(steamFolder, appId, "library_hero.jpg", "header.jpg", "library_header.jpg"), WideWidth);
    }

    private static Bitmap Load(string path, int? width)
    {
        if (path == null) return null;
        try
        {
            using var file = new MemoryStream(File.ReadAllBytes(path));
            return width == null ? new Bitmap(file) : Bitmap.DecodeToWidth(file, width.Value);
        }
        catch (Exception)
        {
            return null; // not a readable picture; the decoder has no exception type of its own
        }
    }
}
