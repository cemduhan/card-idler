using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using CardIdler.Core;
using CardIdler.Steam;

namespace CardIdler;

/// <summary>
/// The game icons. They come from the pictures Steam has already saved on this PC, so nothing
/// is downloaded. A game without one gets a colored square with its first letter.
/// </summary>
public sealed class GameIcons : IDisposable
{
    private const int Size = 24;
    private readonly Dictionary<uint, int> indexes = [];
    private readonly string steamFolder = SteamClient.InstallPath;

    public ImageList Images { get; } = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(Size, Size) };

    public void SetDpi(int dpi)
    {
        int size = Size * dpi / 96;
        if (Images.ImageSize.Width == size) return;
        Images.Images.Clear();
        indexes.Clear();
        Images.ImageSize = new Size(size, size);
    }

    public int GetIndex(CardGame game)
    {
        if (indexes.TryGetValue(game.AppId, out int index)) return index;
        using Bitmap picture = MakePicture(game, Images.ImageSize.Width);
        Images.Images.Add(picture);
        return indexes[game.AppId] = Images.Images.Count - 1;
    }

    public Bitmap MakePicture(CardGame game, int size) => Load(game.AppId, size) ?? DrawLetter(game, size);

    private Bitmap Load(uint appId, int size)
    {
        string path = IconFiles.Find(steamFolder, appId);
        if (path == null) return null;
        try
        {
            using var file = new MemoryStream(File.ReadAllBytes(path));
            using Image image = Image.FromStream(file);
            return Draw(size, graphics => graphics.DrawImage(image, 0, 0, size, size));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ExternalException)
        {
            return null; // not a readable picture
        }
    }

    private static Bitmap DrawLetter(CardGame game, int size) => Draw(size, graphics =>
    {
        Color[] colors = [Color.SteelBlue, Color.SeaGreen, Color.IndianRed, Color.MediumPurple, Color.Peru, Color.SlateGray, Color.Teal];
        using var back = new SolidBrush(colors[game.AppId % colors.Length]);
        using var font = new Font("Segoe UI", size * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.FillRectangle(back, 0, 0, size, size);
        string letter = (game.Name ?? "").Where(char.IsLetterOrDigit).Take(1).Select(c => char.ToUpper(c).ToString()).FirstOrDefault("?");
        graphics.DrawString(letter, font, Brushes.White, new RectangleF(0, 0, size, size), center);
    });

    private static Bitmap Draw(int size, Action<Graphics> draw)
    {
        var bitmap = new Bitmap(size, size);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        draw(graphics);
        return bitmap;
    }

    public void Dispose() => Images.Dispose();
}