using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Selection;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CardIdler.Steam;

namespace CardIdler;

public sealed partial class MainWindow : Window
{
    private enum Drag { None, Pressed, Selecting, Moving }

    private readonly MainModel model;
    private readonly DispatcherTimer edgeTimer;
    private Drag drag;
    private GameRow moved;
    private Point pressedAt;
    private double lastY;
    private int anchor, reached;
    private List<int> selectedBefore = [];

    public MainWindow(MainModel model)
    {
        this.model = model;
        DataContext = model;
        InitializeComponent();
        edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        edgeTimer.Tick += (_, _) => ScrollAtEdge();
        model.SelectionLost += SelectRows;
        List.AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        List.AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        List.AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        List.PointerCaptureLost += (_, e) => { if (e.Source == List) EndDrag(); };
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
    }

    /// <summary>Set to really close the window. Otherwise the X button hides it or asks to exit.</summary>
    public bool Exiting { get; set; }
    public event Action HiddenToTray;
    public event Action ExitRequested;

    public void ShowBrowser(CommunityBrowser browser)
    {
        browser.Window = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        Browser.Attach(browser);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (Exiting || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        e.Cancel = true;
        if (model.Settings.ExitOnClose)
        {
            Dispatcher.UIThread.Post(() => ExitRequested?.Invoke()); // after this closing has been cancelled
            return;
        }
        Hide();
        HiddenToTray?.Invoke();
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control && model.OnGames)
        {
            List.UnselectAll(); // the search box is hidden while games are selected
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else if (e.Key == Key.Escape && model.OnOtherPage) model.Page = Page.Games;
        else if (e.Key == Key.Escape && model.HasSelection) List.UnselectAll();
        else if (e.Key == Key.Escape && model.OnGames && model.Search != "") model.Search = "";
        else if (e.Key is Key.Up or Key.Down && e.KeyModifiers == KeyModifiers.Alt && model.HasSelection) _ = model.MoveSelectedAsync(e.Key == Key.Up ? -1 : 1);
        else return;
        e.Handled = true;
    }

    // ---- Selecting and moving rows with the mouse

    private void SelectRows(IReadOnlyList<int> rows)
    {
        using (List.Selection.BatchUpdate())
        {
            List.Selection.Clear();
            foreach (int row in rows) List.Selection.Select(row);
        }
    }

    // Dragging the dots at the start of a row moves it; dragging anywhere else selects rows.
    private void OnPressed(object sender, PointerPressedEventArgs e)
    {
        EndDrag();
        var parents = (e.Source as Visual)?.GetSelfAndVisualAncestors().ToList();
        if (parents == null || !e.GetCurrentPoint(List).Properties.IsLeftButtonPressed || parents.OfType<ScrollBar>().Any()) return;
        pressedAt = e.GetPosition(List);
        lastY = pressedAt.Y;

        if (model.CanDragRows && parents.OfType<Border>().FirstOrDefault(b => b.Classes.Contains("handle"))?.DataContext is GameRow row)
        {
            moved = row;
            drag = Drag.Moving;
            e.Pointer.Capture(List);
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) return; // the list's own way to select a range
        bool add = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        selectedBefore = add ? List.Selection.SelectedIndexes.ToList() : [];
        anchor = RowAt(lastY);
        reached = -1;
        drag = Drag.Pressed;
        if (!add && !parents.OfType<ListBoxItem>().Any()) List.UnselectAll(); // the empty space below the rows
    }

    private void OnMoved(object sender, PointerEventArgs e)
    {
        if (drag == Drag.None) return;
        Point now = e.GetPosition(List);
        lastY = now.Y;
        if (drag == Drag.Pressed)
        {
            // A shaky click isn't a drag.
            if (Math.Abs(now.Y - pressedAt.Y) < 6 && Math.Abs(now.X - pressedAt.X) < 6) return;
            e.Pointer.Capture(List);
            drag = Drag.Selecting;
        }
        edgeTimer.Start();
        FollowPointer();
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerReleasedEventArgs e)
    {
        bool dragged = drag is Drag.Selecting or Drag.Moving;
        EndDrag();
        if (!dragged) return;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (drag == Drag.Moving) model.SaveOrder();
        drag = Drag.None;
        moved = null;
        edgeTimer.Stop();
    }

    private void FollowPointer()
    {
        int row = RowAt(lastY);
        if (row < 0) return;
        if (drag == Drag.Moving) model.MoveRow(moved.AppId, model.Rows[row].AppId);
        if (drag != Drag.Selecting || row == reached || anchor < 0) return;
        reached = row;
        SelectRows(selectedBefore.Union(Enumerable.Range(Math.Min(anchor, row), Math.Abs(anchor - row) + 1)).ToList());
    }

    /// <summary>The row at this height in the list, or the nearest one that is visible.</summary>
    private int RowAt(double y)
    {
        int nearest = -1;
        double best = double.MaxValue, target = Math.Clamp(y, 0, Math.Max(0, List.Bounds.Height - 1));
        foreach (Control row in List.GetRealizedContainers())
        {
            if (row.TranslatePoint(default, List)?.Y is not double top) continue;
            double bottom = top + row.Bounds.Height;
            double distance = target < top ? top - target : target >= bottom ? target - bottom + 1 : 0;
            if (distance >= best) continue;
            best = distance;
            nearest = List.IndexFromContainer(row);
        }
        return nearest;
    }

    private void ScrollAtEdge()
    {
        const double edge = 20, step = 10;
        double by = lastY < edge ? -step : lastY > List.Bounds.Height - edge ? step : 0;
        if (by == 0 || List.Scroll is not { } scroll) return;
        double y = Math.Clamp(scroll.Offset.Y + by, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        if (y == scroll.Offset.Y) return;
        scroll.Offset = new Vector(scroll.Offset.X, y);
        List.UpdateLayout();
        FollowPointer();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => model.Select(List.SelectedItems.OfType<GameRow>());

    private void OnRowMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
    {
        RowMenu.Items.Clear();
        foreach (var entry in model.GetMenu())
        {
            if (entry is not { } choice)
            {
                RowMenu.Items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = choice.Text, Tag = choice.Url };
            item.Click += (_, _) => { if (choice.Url != null) WebLink.Open(choice.Url); else _ = choice.Action(); };
            RowMenu.Items.Add(item);
        }
        e.Cancel = RowMenu.Items.Count == 0;
    }

    // ---- Buttons

    private void OnStart(object sender, RoutedEventArgs e) => _ = model.StartOrPauseAsync();
    private void OnSkip(object sender, RoutedEventArgs e) => _ = model.SkipAsync();
    private void OnSignIn(object sender, RoutedEventArgs e) => _ = model.SignInAsync();
    private void OnRefresh(object sender, RoutedEventArgs e) => _ = model.RefreshAsync();
    private void OnUpdate(object sender, RoutedEventArgs e) => WebLink.Open(Websites.DownloadPage);
    private void OnStats(object sender, RoutedEventArgs e) => model.Page = Page.Stats;
    private void OnSettings(object sender, RoutedEventArgs e) => model.Page = Page.Settings;
    private void OnBack(object sender, RoutedEventArgs e) => model.Page = Page.Games;
    private void OnIdleNow(object sender, RoutedEventArgs e) => _ = model.IdleNowAsync();
    private void OnClearSelection(object sender, RoutedEventArgs e) => List.UnselectAll();
    private void OnExclude(object sender, RoutedEventArgs e) => _ = model.ChangeExcludedAsync();

    private async void OnIdleNext(object sender, RoutedEventArgs e)
    {
        await model.IdleNextAsync();
        if (List.Selection.SelectedIndexes.Count > 0) List.ScrollIntoView(List.Selection.SelectedIndexes.Min());
    }
}
