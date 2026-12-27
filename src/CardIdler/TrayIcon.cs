using System.Drawing.Drawing2D;

namespace CardIdler;

/// <summary>The notification-area icon, its menu and its notifications.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon icon;
    private readonly ToolStripMenuItem startItem = new("Start");
    private readonly ToolStripMenuItem skipItem = new("Skip");

    public TrayIcon(Icon image, Action open, Action startOrPause, Action skip, Action exit)
    {
        var openItem = new ToolStripMenuItem("Open", null, (_, _) => open());
        openItem.Font = new Font(openItem.Font, FontStyle.Bold);
        startItem.Click += (_, _) => startOrPause();
        skipItem.Click += (_, _) => skip();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([openItem, new ToolStripSeparator(), startItem, skipItem,
            new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => exit())]);

        icon = new NotifyIcon { Icon = image, Text = "Card Idler", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => open();
        icon.BalloonTipClicked += (_, _) => open();
    }

    public void Update(string tooltip, string startText, bool canStart, bool canSkip)
    {
        // Windows limits the tooltip's length.
        icon.Text = tooltip.Length <= 63 ? tooltip : tooltip[..60] + "...";
        startItem.Text = startText;
        startItem.Enabled = canStart;
        skipItem.Enabled = canSkip;
    }

    public void Notify(string title, string text, ToolTipIcon kind = ToolTipIcon.Info) =>
        icon.ShowBalloonTip(5000, title, text, kind);

    /// <summary>Draws a small playing card, so no image file is needed.</summary>
    public static Icon CreateImage()
    {
        using var bitmap = new Bitmap(32, 32);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var card = new SolidBrush(Color.FromArgb(38, 132, 255));
            using var mark = new SolidBrush(Color.White);
            graphics.FillRectangle(card, 5, 1, 22, 30);
            graphics.FillPolygon(mark, new Point[] { new(16, 8), new(22, 16), new(16, 24), new(10, 16) });
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip.Dispose();
        icon.Dispose();
    }
}
