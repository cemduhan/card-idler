using System.Drawing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CardIdler.Steam;
using Microsoft.Web.WebView2.Core;

namespace CardIdler;

/// <summary>
/// The place in the window where Steam's sign-in page appears. The browser is a window of its own on top of
/// this one, so it is moved along whenever this control moves, resizes or hides.
/// </summary>
public sealed class BrowserView : Control
{
    private CommunityBrowser browser;
    private Rectangle placed;

    public BrowserView()
    {
        LayoutUpdated += (_, _) => Place();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) Place(); };
    }

    public void Attach(CommunityBrowser shown)
    {
        browser = shown;
        browser.Ready += Place;
    }

    private void Place()
    {
        if (browser?.Controller is not { } controller || TopLevel.GetTopLevel(this) is not { } window) return;
        if (IsEffectivelyVisible && Bounds.Width > 0 && this.TranslatePoint(default, window) is { } corner)
        {
            double scale = window.RenderScaling;
            var place = new Rectangle((int)Math.Round(corner.X * scale), (int)Math.Round(corner.Y * scale),
                (int)Math.Round(Bounds.Width * scale), (int)Math.Round(Bounds.Height * scale));
            if (place != placed) controller.Bounds = placed = place;
        }
        if (controller.IsVisible == IsEffectivelyVisible) return;
        controller.IsVisible = IsEffectivelyVisible;
        if (controller.IsVisible) controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }
}
