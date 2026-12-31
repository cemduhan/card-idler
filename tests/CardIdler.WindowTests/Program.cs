using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CardIdler;
using CardIdler.Core;

internal static class Program
{
    private const string SignedIn = "<script>g_steamID = \"76561197960265735\";</script>"; // account 7
    private static string pictures, steamFolder;
    private static int failed;

    /// <summary>With a folder, also saves pictures there. A second folder can hold game pictures, like Steam's.</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        pictures = args.ElementAtOrDefault(0);
        steamFolder = args.ElementAtOrDefault(1);
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        foreach (Action<string> test in new Action<string>[] { Idles, SelectsAndMoves, Searches, ChangesSettings, ShowsStats, SignsIn, HidesToTray, ShowsPictures })
        {
            string folder = Path.Combine(Path.GetTempPath(), "CardIdlerWindowTests-" + Guid.NewGuid());
            Directory.CreateDirectory(folder);
            try { test(folder); }
            finally { Directory.Delete(folder, true); }
        }
        Console.WriteLine(failed == 0 ? "All window tests passed." : failed + " failed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Equal(string name, object expected, object actual)
    {
        bool same = Equals(expected?.ToString(), actual?.ToString());
        if (!same) failed++;
        Console.WriteLine($"{(same ? "ok  " : "FAIL")} {name}: {actual}{(same ? "" : $" (expected {expected})")}");
    }

    /// <summary>The window with a mouse and keyboard.</summary>
    private sealed class Screen : IDisposable
    {
        public readonly Rig Rig;
        public readonly MainWindow Window;
        public MainModel Model => Rig.Model;
        public ListBox List => Window.FindControl<ListBox>("List");
        public SettingsPage Settings => Window.FindControl<SettingsPage>("SettingsView");

        public Screen(Rig rig, bool start = true)
        {
            Rig = rig;
            Window = new MainWindow(Model);
            Window.Show();
            if (start) Wait(Model.StartUpAsync(false));
            Settle();
        }

        public static void Settle()
        {
            for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
        }

        /// <summary>Lets the window's own message loop run, which timers need.</summary>
        public static void Run(int milliseconds)
        {
            using var end = new CancellationTokenSource(milliseconds);
            Dispatcher.UIThread.MainLoop(end.Token);
            Settle();
        }

        public static void Wait(Task task)
        {
            for (int i = 0; i < 100 && !task.IsCompleted; i++) Run(20);
            if (!task.IsCompleted) throw new TimeoutException();
            task.GetAwaiter().GetResult();
            Settle();
        }

        public string Names(int count) => string.Join(", ", Model.Rows.Take(count).Select(r => r.Name));
        public string Selected => string.Join(",", List.Selection.SelectedIndexes.Order());
        public GameRow Game(string name) => Model.Rows.Single(r => r.Name == name);
        public Control Row(int i) => List.ContainerFromIndex(i);
        public Border Handle(int i) => Row(i).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("handle"));
        public Point Middle(Visual v, double x = 0.5) => v.TranslatePoint(new Point(v.Bounds.Width * x, v.Bounds.Height / 2), Window).Value;

        public void Click(Point p, MouseButton button = MouseButton.Left, RawInputModifiers keys = RawInputModifiers.None)
        {
            Window.MouseMove(p, keys); Window.MouseDown(p, button, keys); Window.MouseUp(p, button, keys); Run(20);
        }

        public void Press(string button, Control page = null)
        {
            Button found = (page ?? Window).FindControl<Button>(button);
            if (!found.IsEffectivelyVisible || !found.IsEffectivelyEnabled) throw new InvalidOperationException(button + " can't be pressed.");
            Click(Middle(found));
        }

        public void Key(Key key, PhysicalKey physical, RawInputModifiers keys = RawInputModifiers.None)
        {
            Window.KeyPress(key, keys, physical, null); Window.KeyRelease(key, keys, physical, null); Run(20);
        }

        public void Drag(Point from, Point to, RawInputModifiers keys = RawInputModifiers.None, int hold = 0)
        {
            Window.MouseMove(from, keys); Window.MouseDown(from, MouseButton.Left, keys);
            for (int i = 1; i <= 12; i++) { Window.MouseMove(from + (to - from) * (i / 12.0), keys | RawInputModifiers.LeftMouseButton); Settle(); }
            if (hold > 0) Run(hold);
            Window.MouseUp(to, MouseButton.Left, keys); Run(20);
        }

        public void Shot(string name)
        {
            Settle();
            if (pictures != null) Window.CaptureRenderedFrame().Save(Path.Combine(pictures, name + ".png"), new PngBitmapEncoderOptions());
        }

        public void Dispose() { Rig.Dispose(); Window.Exiting = true; Window.Close(); Settle(); }
    }

    private static void Idles(string folder)
    {
        using var s = new Screen(new Rig(folder, steamFolder));
        Equal("games are listed", "12 Not idling Press Start to collect cards.", $"{s.Model.Rows.Count} {s.Model.BannerTitle} {s.Model.BannerDetails}");
        Equal("no card yet", "- No cards recorded yet.", s.Model.SinceLastCard + " " + s.Model.LastCardHint);
        s.Press("StartButton");
        Equal("start", "1 Lantern Harbor Idling now Pause", $"{string.Join(",", s.Rig.Runner.Games)} {s.Model.BannerTitle} {s.Model.BannerState} {s.Model.StartText}");
        Equal("the row says so", "Idling", s.Model.Rows[0].State);
        Equal("time until the check", "10 min until the next check", s.Model.TimeLeft + " " + s.Model.TimeCaption);
        Equal("tray text", "Idling Lantern Harbor", s.Model.TrayText);
        s.Shot("light");
        s.Press("SkipButton");
        Equal("skip", "2 Clockwork Orchard Skipped", $"{string.Join(",", s.Rig.Runner.Games)} {s.Model.BannerTitle} {s.Model.Rows[0].State}");
        s.Press("StartButton");
        Equal("pause", " Paused Resume", $"{string.Join(",", s.Rig.Runner.Games)} {s.Model.BannerState} {s.Model.StartText}");
        Equal("no time while paused", false, s.Model.HasTimeLeft);
        s.Press("StartButton");

        s.Rig.Steam.Running = [(999, "Real Game")];
        Screen.Wait(s.Model.TickAsync());
        Equal("pauses while playing", "Paused while you play Real Game", s.Model.BannerState);
        s.Rig.Steam.Running = [];
        Screen.Wait(s.Model.TickAsync()); Screen.Wait(s.Model.TickAsync());
        Equal("and carries on", "Idling now", s.Model.BannerState);
        s.Rig.Steam.ProcessId = null;
        Screen.Wait(s.Model.TickAsync());
        Equal("waits for Steam", "Waiting for Steam, Steam is closed.", s.Model.BannerState + ", " + s.Model.Status);
        Equal("the message is visible", true, s.Window.FindControl<TextBlock>("StatusText").IsEffectivelyVisible);
        s.Rig.Steam.ProcessId = 100;

        s.Rig.Browser.Drops[1] = 0;
        s.Press("RefreshButton");
        Equal("refresh drops finished games", "11 Clockwork Orchard", $"{s.Model.Rows.Count} {s.Model.Rows[0].Name}");
        s.Window.Width = 620; s.Window.Height = 480; s.Shot("narrow");
        Button settings = s.Window.FindControl<Button>("SettingsButton");
        Equal("buttons fit the smallest window", true, settings.TranslatePoint(new Point(settings.Bounds.Width, 0), s.Window).Value.X <= 601);
        Equal("so does the search box", true, s.Window.FindControl<TextBox>("SearchBox").Bounds.Width > 80);
    }

    private static void SelectsAndMoves(string folder)
    {
        using var s = new Screen(new Rig(folder));
        s.Drag(s.Middle(s.Row(1)), s.Middle(s.Row(3)));
        Equal("dragging selects", "1,2,3", s.Selected);
        Equal("and moves nothing", "Lantern Harbor, Clockwork Orchard", s.Names(2));
        s.Shot("selected");
        s.Drag(s.Middle(s.Row(3)), s.Middle(s.Row(2)));
        Equal("a new drag starts over, upwards too", "2,3", s.Selected);
        s.Drag(s.Middle(s.Row(0)), s.Middle(s.Row(0)) + new Point(30, 0), RawInputModifiers.Control);
        Equal("Ctrl adds to it", "0,2,3", s.Selected);
        s.Click(s.Middle(s.Row(1)), keys: RawInputModifiers.Control);
        Equal("Ctrl+click too", "0,1,2,3", s.Selected);
        s.Click(s.Middle(s.Row(1)));
        s.Click(s.Middle(s.Row(3)), keys: RawInputModifiers.Shift);
        Equal("Shift selects a range", "1,2,3", s.Selected);
        s.Key(Key.Escape, PhysicalKey.Escape);
        Equal("Escape clears it", "", s.Selected);
        s.Drag(s.Middle(s.Row(1)), s.List.TranslatePoint(new Point(300, s.List.Bounds.Height + 20), s.Window).Value, hold: 2000);
        Equal("dragging past the end scrolls", "1,2,3,4,5,6,7,8,9,10,11", s.Selected);
        s.Press("ClearButton");
        s.List.Scroll.Offset = default; Screen.Settle();

        s.Click(s.Middle(s.Row(3)));
        s.Drag(s.Middle(s.Handle(0)), s.Middle(s.Handle(3)));
        Equal("dragging the dots moves a game", "Clockwork Orchard, Paper Knights, Starlight Courier, Lantern Harbor", s.Names(4));
        Equal("the selected game stays selected", "2 1 selected", s.Selected + " " + s.Model.SelectedText);
        Equal("the order is saved", "2,3,4,1", string.Join(",", Preferences.Load(Path.Combine(folder, "settings.json")).Order.Take(4)));
        s.Key(Key.Down, PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Equal("Alt+Down moves the selected game", "Clockwork Orchard, Paper Knights, Lantern Harbor, Starlight Courier", s.Names(4));
        s.Key(Key.Up, PhysicalKey.ArrowUp, RawInputModifiers.Alt); s.Key(Key.Up, PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Equal("and Alt+Up", "Clockwork Orchard, Starlight Courier, Paper Knights, Lantern Harbor", s.Names(4));
        s.Press("NextButton");
        Equal("idle next", "Starlight Courier, Clockwork Orchard 0", s.Names(2) + " " + s.Selected);
        Equal("already first", false, s.Model.CanIdleNext);
        s.Click(s.Middle(s.Row(2)));
        s.Press("NowButton");
        Equal("idle now", "3 Paper Knights", string.Join(",", s.Rig.Runner.Games) + " " + s.Model.BannerTitle);
        s.Press("ExcludeButton");
        Equal("excluding the current game switches", "4 Excluded Include", $"{string.Join(",", s.Rig.Runner.Games)} {s.Game("Paper Knights").State} {s.Model.ExcludeText}");
        s.Press("ExcludeButton");
        Equal("include", " Exclude", s.Game("Paper Knights").State + " " + s.Model.ExcludeText);

        s.Press("ClearButton");
        s.Click(s.Middle(s.Row(3)), MouseButton.Right);
        var menu = s.List.ContextMenu;
        Equal("right-click selects and opens the menu", "3 True", s.Selected + " " + menu.IsOpen);
        Equal("its choices", "Idle now, Idle next, -, Exclude, -, Open store page, Open card page, Open my inventory",
            string.Join(", ", menu.Items.Select(i => (i as MenuItem)?.Header ?? "-")));
        Equal("the store link", "steam://openurl/https://store.steampowered.com/app/1", menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Open store page").Tag);
        menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "Exclude").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close(); Screen.Run(50);
        Equal("choosing one works", "Excluded", s.Game("Lantern Harbor").State);
    }

    private static void Searches(string folder)
    {
        File.WriteAllText(Path.Combine(folder, "drops.jsonl"), $"{{\"Time\":\"{DateTimeOffset.Now.AddDays(-3):O}\",\"AppId\":1,\"Name\":\"Lantern Harbor\",\"Cards\":1}}\n");
        using var s = new Screen(new Rig(folder));
        Equal("the last card was days ago", "3 days", s.Model.SinceLastCard);
        s.Key(Key.F, PhysicalKey.F, RawInputModifiers.Control);
        s.Window.KeyTextInput("light"); Screen.Settle();
        Equal("Ctrl+F searches", "Starlight Courier, The Last Lighthouse 2 of 12", s.Names(9) + " " + s.Model.SearchCount);
        Equal("no moving while searching", false, s.Handle(0).IsEffectivelyVisible);
        s.Click(s.Middle(s.Row(1)));
        s.Press("NextButton");
        s.Key(Key.Escape, PhysicalKey.Escape); s.Key(Key.Escape, PhysicalKey.Escape);
        Equal("a found game can go first", "The Last Lighthouse, Lantern Harbor", s.Names(2));
        s.Model.Search = "zzz"; Screen.Settle();
        Equal("nothing found", "No games match your search.", s.Model.EmptyText);
        s.Model.Search = "";
        s.Window.FindControl<ComboBox>("OrderBox").SelectedIndex = 1; Screen.Run(50);
        Equal("fewest drops first", "Starlight Courier, Pocket Observatory", s.Names(2));
        Equal("an automatic order can't be changed", false, s.Handle(0).IsEffectivelyVisible);
        s.Window.FindControl<ComboBox>("OrderBox").SelectedIndex = 0; Screen.Run(50);
        Equal("my order is back", "The Last Lighthouse, Lantern Harbor", s.Names(2));
    }

    private static void ChangesSettings(string folder)
    {
        string file = Path.Combine(folder, "settings.json");
        using var s = new Screen(new Rig(folder));
        s.Press("StartButton");
        s.Press("SettingsButton");
        Equal("settings open", "True False", s.Settings.IsEffectivelyVisible + " " + s.List.IsEffectivelyVisible);
        s.Shot("settings");
        void Toggle(string name)
        {
            var toggle = s.Settings.FindControl<ToggleSwitch>(name);
            toggle.BringIntoView(); Screen.Settle();
            s.Click(s.Middle(toggle, 0.3)); Screen.Run(100);
        }
        Toggle("HoldSwitch");
        Equal("under 2 hours is left out", "Under 2 hours", s.Game("Rooftop Gardener").State);
        Equal("and saved", true, Preferences.Load(file).HoldRefundable);
        Toggle("WarmUpSwitch");
        Equal("warm-up starts several games", "4 Warming up", s.Rig.Runner.Games.Count + " " + s.Model.BannerState);
        Equal("warm-up title", "4 games", s.Model.BannerTitle);
        Toggle("WarmUpSwitch");
        Equal("and stops", 1, s.Rig.Runner.Games.Count);
        Toggle("StartupSwitch");
        Equal("start with Windows", true, s.Rig.StartsWithWindows);
        var always = s.Settings.FindControl<ToggleSwitch>("AlwaysIdleSwitch");
        Equal("always starting to idle is on by default", "True True", always.IsEffectivelyVisible + " " + always.IsChecked);
        always.BringIntoView(); Screen.Settle();
        s.Shot("settings-startup");
        Toggle("AlwaysIdleSwitch");
        Equal("it can be turned off", false, Preferences.Load(file).AlwaysStartIdling);

        Equal("no values at first", "False ", s.Model.ShowValues + " " + s.Model.Rows[0].Value);
        Toggle("ValuesSwitch"); Screen.Wait(s.Model.TickAsync());
        Equal("values in Steam's currency", "€0.12", s.Model.Rows[0].Value);
        Equal("no price", "-", s.Game("Rooftop Gardener").Value);
        s.Shot("settings-values");
        s.Settings.FindControl<ComboBox>("CurrencyBox").SelectedIndex = 1 + Currency.All.ToList().FindIndex(c => c.Code == "USD"); Screen.Run(100);
        Equal("in dollars", "$0.24", s.Model.Rows[0].Value);
        s.Settings.FindControl<ComboBox>("ThemeBox").SelectedIndex = 2; Screen.Run(100);
        Equal("the theme is saved", AppTheme.Dark, Preferences.Load(file).Theme);

        s.Key(Key.Escape, PhysicalKey.Escape);
        Equal("Escape goes back", true, s.List.IsEffectivelyVisible);
        s.Window.FindControl<ComboBox>("OrderBox").SelectedIndex = 3; Screen.Run(50);
        Equal("most valuable first", "Pocket Observatory", s.Names(1));
        s.Press("SettingsButton");
        Toggle("ValuesSwitch");
        Equal("without values, my order is back", "0 Lantern Harbor", s.Model.Order + " " + s.Names(1));
        s.Press("BackButton");

        s.Click(s.Middle(s.Row(0)));
        s.List.ScrollIntoView(11); Screen.Settle();
        s.Click(s.Middle(s.Row(11)));
        Equal("a left-out game can be allowed", "Allow", s.Model.ExcludeText);
        s.Press("ExcludeButton");
        Equal("allowed", "", s.Game("Rooftop Gardener").State);

        s.Model.Settings.StallHours = 7;
        s.Model.Dispose();
        Equal("a change just before exiting is saved", 7, Preferences.Load(file).StallHours);
    }

    private static void ShowsStats(string folder)
    {
        void Drop(int daysAgo, uint appId, int cards) => File.AppendAllText(Path.Combine(folder, "drops.jsonl"),
            $"{{\"Time\":\"{DateTimeOffset.Now.AddDays(-daysAgo):O}\",\"AppId\":{appId},\"Name\":\"{FakeBrowser.MadeUp[appId - 1].Name}\",\"Cards\":{cards},\"Minutes\":50,\"Timed\":true}}\n");
        foreach (var (ago, id, cards) in new[] { (30, 5u, 2), (12, 5u, 2), (10, 4u, 1), (9, 3u, 4), (7, 3u, 2), (6, 2u, 1), (5, 2u, 3), (4, 2u, 1), (3, 2u, 2), (1, 1u, 1), (0, 1u, 1), (0, 1u, 2) })
            Drop(ago, id, cards);
        using var s = new Screen(new Rig(folder, steamFolder, () => Task.FromResult("{\"tag_name\":\"v1.2.0\"}")));
        Equal("numbers", "3 27 min 15 h", $"{s.Model.CardsToday} {s.Model.PerCard} {s.Model.AllTimeLeft}");
        Equal("time since the last card", "0 min", s.Model.SinceLastCard);
        Equal("which one it was", true, s.Model.LastCardHint.StartsWith("Lantern Harbor (2 cards), "));
        Screen.Wait(s.Model.TickAsync());
        Equal("a new version is offered", "Version 1.2.0 is available True", s.Model.UpdateText + " " + s.Window.FindControl<Button>("UpdateButton").IsEffectivelyVisible);
        s.Window.Width = 620; s.Shot("narrow-update");
        Equal("no number is cut off", 0, s.Window.GetVisualDescendants().OfType<StackPanel>().Where(p => p.Classes.Contains("tile"))
            .SelectMany(p => p.Children.OfType<TextBlock>()).Count(t => t.TextLayout.TextLines.Any(l => l.HasCollapsed)));
        Equal("and leaves room to search", true, s.Window.FindControl<TextBox>("SearchBox").Bounds.Width > 80);
        s.Window.Width = 1010; Screen.Settle();
        s.Press("StatsButton");
        Equal("the chart", "0,2,0,1,4,0,2,1,3,1,2,0,1,3", string.Join(",", s.Model.Days.Select(d => d.Cards)));
        Equal("only the best day and today have numbers", "4,3", string.Join(",", s.Model.Days.Select(d => d.Number).Where(n => n != "")));
        Equal("latest first", "Lantern Harbor (2 cards)", s.Model.Latest[0].Name);
        Equal("all cards", true, s.Model.TotalText.StartsWith("11 cards in the last 7 days, 22 since "));
        s.Shot("stats");
        var days = s.Model.Days;
        Screen.Wait(s.Model.TickAsync());
        Equal("an open chart isn't replaced for nothing", true, ReferenceEquals(days, s.Model.Days));
        Application.Current.RequestedThemeVariant = ThemeVariant.Dark; s.Shot("stats-dark");
        s.Press("BackButton"); s.Press("StartButton"); s.Shot("dark");
        Application.Current.RequestedThemeVariant = ThemeVariant.Light;
    }

    private static void SignsIn(string folder)
    {
        var rig = new Rig(folder);
        rig.Browser.Account = null;
        using var s = new Screen(rig);
        Equal("signed out", "Card Idler Sign in False", $"{s.Model.BannerTitle} {s.Model.SignInText} {s.Window.FindControl<Button>("StartButton").IsEffectivelyVisible}");
        s.Shot("signed-out");
        s.Press("SettingsButton"); s.Press("BackButton");
        Equal("settings work signed out, search is hidden", "True False", s.Window.FindControl<Button>("SettingsButton").IsEffectivelyVisible + " " + s.Window.FindControl<TextBox>("SearchBox").IsEffectivelyVisible);
        s.Press("SignInButton");
        Equal("Steam's page is shown", "True True False", $"{rig.Browser.SignInShown} {s.Window.FindControl<Control>("Browser").IsEffectivelyVisible} {s.List.IsEffectivelyVisible}");
        rig.Browser.Load(""); Screen.Run(50);
        Equal("the user is still signing in", "True Sign in on Steam's page: steamcommunity.com", s.Model.SigningIn + " " + s.Model.Status);
        s.Shot("signing-in");
        s.Press("CancelButton");
        Equal("cancel", "False Sign-in cancelled.", s.Model.SigningIn + " " + s.Model.Status);
        s.Press("SignInButton");
        rig.Browser.Load(SignedIn); Screen.Run(100);
        Equal("signed in", "False 12 True", $"{s.Model.SigningIn} {s.Model.Rows.Count} {s.Model.CanStart}");
        s.Press("StartButton");
        s.Press("SettingsButton");
        var signOut = s.Settings.FindControl<Button>("SignOutButton");
        signOut.BringIntoView(); Screen.Settle();
        s.Press("SignOutButton", s.Settings);
        Equal("sign out", "0  Signed out. True", $"{s.Model.Rows.Count} {string.Join(",", rig.Runner.Games)} {s.Model.Status} {s.Model.ShowSignInButton}");
    }

    private static void ShowsPictures(string folder)
    {
        void Save(uint appId, string name, int width, int height)
        {
            string game = Path.Combine(folder, "appcache", "librarycache", appId.ToString());
            Directory.CreateDirectory(game);
            using var picture = new RenderTargetBitmap(new PixelSize(width, height));
            picture.Save(Path.Combine(game, name), new PngBitmapEncoderOptions());
        }
        Save(1, "header.jpg", 460, 215);
        Save(1, "library_hero.jpg", 1920, 620);
        Save(2, "header.jpg", 460, 215);
        Save(3, "header.jpg", 460, 215);
        File.WriteAllText(Path.Combine(folder, "appcache", "librarycache", "3", "header.jpg"), "not a picture");
        using var s = new Screen(new Rig(folder, folder));
        Equal("pictures from Steam's folder", "True True False False", string.Join(" ", s.Model.Rows.Take(4).Select(r => r.Tile.HasPicture)));
        Equal("a letter stands in", "P", s.Model.Rows[2].Tile.Letter);
        Equal("no picture at the top while stopped", false, s.Model.HasBannerPicture);
        s.Press("StartButton");
        Equal("the wide one while idling", 1280, s.Model.BannerPicture.PixelSize.Width);
        s.Press("SkipButton");
        Equal("the small one when there is no other", true, s.Model.HasBannerPicture);
    }

    private static void HidesToTray(string folder)
    {
        using var s = new Screen(new Rig(folder), start: false);
        int hidden = 0;
        s.Window.HiddenToTray += () => hidden++;
        s.Window.Close(); Screen.Settle();
        Equal("the X button hides the window", "False 1", s.Window.IsVisible + " " + hidden);
        Equal("explained once", "True False", s.Model.ShouldExplainTray() + " " + s.Model.ShouldExplainTray());
        s.Window.Show(); Screen.Settle();
        Equal("it can come back", true, s.Window.IsVisible);
        int exits = 0;
        s.Window.ExitRequested += () => exits++;
        var closeBox = s.Settings.FindControl<ComboBox>("CloseBox");
        Equal("the tray is the first choice", 0, closeBox.SelectedIndex);
        closeBox.SelectedIndex = 1;
        s.Window.Close(); Screen.Settle();
        Equal("the X button can exit, even right after choosing it", "1 1", exits + " " + hidden);
        Screen.Run(100);
        Equal("the choice is saved", true, Preferences.Load(Path.Combine(folder, "settings.json")).ExitOnClose);
        closeBox.SelectedIndex = 0; Screen.Run(100);
        s.Window.Close(); Screen.Settle();
        Equal("and back to the tray", "1 2 False", $"{exits} {hidden} {s.Window.IsVisible}");
        var about = new AboutWindow();
        about.Show(); Screen.Settle();
        Equal("about", true, about.FindControl<TextBlock>("NameText").Text.StartsWith("Card Idler"));
        if (pictures != null) about.CaptureRenderedFrame().Save(Path.Combine(pictures, "about.png"), new PngBitmapEncoderOptions());
        about.Close();
    }
}
