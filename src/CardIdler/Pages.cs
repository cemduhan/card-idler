using Avalonia.Controls;
using Avalonia.Interactivity;

namespace CardIdler;

// The small pieces of the window that need little or no code.

public sealed partial class GameTileView : UserControl
{
    public GameTileView() => InitializeComponent();
}

public sealed partial class StatsPage : UserControl
{
    public StatsPage() => InitializeComponent();
}

public sealed partial class SettingsPage : UserControl
{
    public SettingsPage() => InitializeComponent();

    private void OnSignOut(object sender, RoutedEventArgs e) => _ = ((MainModel)DataContext).SignOutAsync();
    private void OnAbout(object sender, RoutedEventArgs e) => new AboutWindow().ShowDialog((Window)TopLevel.GetTopLevel(this));
}

/// <summary>The version, who made it, the license and who the prices come from.</summary>
public sealed partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        NameText.Text = "Card Idler " + App.Version;
    }

    private void OnLink(object sender, RoutedEventArgs e) => WebLink.Open((string)((Control)sender).Tag);
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
