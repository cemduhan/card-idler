using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace CardIdler;

/// <summary>The notification-area icon, its menu and its notifications.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ToolStripMenuItem startItem = new("Start");
    private readonly ToolStripMenuItem skipItem = new("Skip");

    public TrayIcon(Action open, Action startOrPause, Action skip, Action exit)
    {
        var openItem = new ToolStripMenuItem("Open", null, (_, _) => open());
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        startItem.Click += (_, _) => startOrPause();
        skipItem.Click += (_, _) => skip();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([openItem, new ToolStripSeparator(), startItem, skipItem,
            new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => exit())]);

        using Bitmap picture = DrawCard();
        icon = new NotifyIcon { Icon = Icon.FromHandle(picture.GetHicon()), Text = "Card Idler", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => open();
        icon.BalloonTipClicked += (_, _) => open();
    }

    public void Update(string tooltip, string startText, bool canStart, bool canSkip)
    {
        // Windows limits the tooltip's length.
        string text = tooltip.Length <= 63 ? tooltip : tooltip[..60] + "...";
        if (icon.Text != text) icon.Text = text;
        startItem.Text = startText;
        startItem.Enabled = canStart;
        skipItem.Enabled = canSkip;
    }

    public void Notify(string title, string text, bool warning = false) =>
        icon.ShowBalloonTip(5000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);

    /// <summary>The same picture for the window.</summary>
    public static Stream CreatePicture()
    {
        var file = new MemoryStream();
        using (Bitmap picture = DrawCard()) picture.Save(file, ImageFormat.Png);
        file.Position = 0;
        return file;
    }

    /// <summary>Draws a small playing card, so no image file is needed.</summary>
    private static Bitmap DrawCard()
    {
        var bitmap = new Bitmap(32, 32);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var card = new SolidBrush(Color.FromArgb(38, 132, 255));
        using var mark = new SolidBrush(Color.White);
        graphics.FillRectangle(card, 5, 1, 22, 30);
        graphics.FillPolygon(mark, new Point[] { new(16, 8), new(22, 16), new(16, 24), new(10, 16) });
        return bitmap;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip.Dispose();
        icon.Dispose();
    }
}
