using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using CardIdler.Core;
using CardIdler.Steam;

namespace CardIdler;

/// <summary>Puts the parts together: the window, Steam, the tray icon and Windows itself.</summary>
public sealed class App : Application
{
    private IClassicDesktopStyleApplicationLifetime desktop;
    private MainModel model;
    private MainWindow window;
    private CommunityBrowser browser;
    private TrayIcon tray;

    /// <summary>The window stays in the tray at first and idling carries on.</summary>
    public static bool StartInTray { get; set; }
    public static Action<App> Started { get; set; }

    /// <summary>Such as "1.0.0", without the commit id.</summary>
    public static string Version { get; } = System.Diagnostics.FileVersionInfo.GetVersionInfo(Environment.ProcessPath).ProductVersion?.Split('+')[0] ?? "";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        desktop = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        if (desktop == null) return; // the window tests put their own parts together
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CardIdler");
        string settings = Path.Combine(folder, "settings.json");
        Preferences preferences = Preferences.Load(settings);
        browser = new CommunityBrowser(Path.Combine(folder, "Browser"));
        model = new MainModel(preferences, settings, new DropHistory(folder), browser, new IdleRunner(), new InstalledSteam(),
            new CardPrices(folder, Websites.DownloadPricesAsync, Websites.DownloadRatesAsync),
            new UpdateCheck(Version, preferences, Websites.DownloadLatestReleaseAsync), new GamePictures(SteamClient.InstallPath))
        {
            StartsWithWindows = () => StartupEntry.IsEnabled, SetStartWithWindows = StartupEntry.Set,
        };
        window = new MainWindow(model) { Title = "Card Idler " + Version, Icon = new WindowIcon(TrayIcon.CreatePicture()) };
        window.ShowBrowser(browser);

        tray = new TrayIcon(ShowWindow, () => _ = model.StartOrPauseAsync(), () => _ = model.SkipAsync(), ExitApp);
        model.PropertyChanged += (_, _) => OnModelChanged();
        model.Settings.PropertyChanged += (_, _) => ApplyTheme();
        model.Idler.Noticed += notice =>
        {
            if (!notice.OnlyWhenHidden || !window.IsVisible) tray.Notify(notice.Title, notice.Text, notice.Warning);
        };
        model.Idler.Failed += message =>
        {
            if (!window.IsVisible || window.WindowState == WindowState.Minimized) tray.Notify("Card Idler needs attention", message, warning: true);
        };
        window.HiddenToTray += OnHiddenToTray;
        window.ExitRequested += ExitApp;
        desktop.Exit += (_, _) => CleanUp();
        // A bug in one action shouldn't end hours of idling.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            model.Idler.Status = "Something went wrong: " + e.Exception.Message;
            e.Handled = true;
        };

        ApplyTheme();
        OnModelChanged();
        if (!StartInTray) window.Show();
        _ = model.StartUpAsync(carryOn: StartInTray);
        Started?.Invoke(this);
    }

    private void OnModelChanged()
    {
        tray.Update(model.TrayText, model.StartText, model.CanStart, model.CanSkip);
        SleepBlocker.Set(model.KeepsAwake);
    }

    private void ApplyTheme() => RequestedThemeVariant = model.Settings.Theme switch
    {
        (int)AppTheme.Light => ThemeVariant.Light, (int)AppTheme.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default,
    };

    public void ShowWindow()
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    private void OnHiddenToTray()
    {
        if (!model.ShouldExplainTray()) return;
        tray.Notify("Card Idler is still running", "Double-click its tray icon to open it. Right-click it to exit.");
    }

    public void ExitApp()
    {
        window.Exiting = true;
        desktop.Shutdown();
    }

    /// <summary>Also runs when Windows shuts down.</summary>
    private void CleanUp()
    {
        window.Exiting = true;
        model.Dispose();
        tray.Dispose();
        browser.Dispose();
        SleepBlocker.Set(false);
    }
}
