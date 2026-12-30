using System.Runtime.InteropServices;

namespace CardIdler;

/// <summary>
/// A details list that selects rows by dragging over them and shares its width between columns.
/// Windows' own list treats a drag differently depending on whether it starts on text, so left
/// clicks are handled here instead.
/// </summary>
public sealed class RowListView : ListView
{
    private const int WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_MOUSEMOVE = 0x200, WM_CAPTURECHANGED = 0x215;
    private const int MK_LBUTTON = 1, MK_SHIFT = 4, MK_CONTROL = 8;
    private const int LVM_GETSELECTIONMARK = 0x1042, LVM_SETSELECTIONMARK = 0x1043;

    [DllImport("user32", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    private readonly List<(int Minimum, double Share)> columnSizes = [];
    private readonly System.Windows.Forms.Timer scrollTimer = new() { Interval = 50 };
    private bool changingSelection;

    private int dragStart = -1; // row where the drag started; the row count when below the last row
    private int dragY;
    private bool dragSelects; // false when Ctrl+dragging from a selected row, which deselects
    private HashSet<int> dragBase = []; // rows that were selected before, kept with Ctrl

    /// <summary>Raised once per user change, not once per row.</summary>
    public event Action SelectionChanged;

    public RowListView()
    {
        View = View.Details;
        FullRowSelect = true;
        MultiSelect = true;
        HideSelection = false;
        HeaderStyle = ColumnHeaderStyle.Nonclickable;
        DoubleBuffered = true; // no flicker while resizing or updating
        // Keeps scrolling while the mouse is held still past an edge.
        scrollTimer.Tick += (_, _) => { if (dragY < 0 || dragY >= ClientSize.Height) DragTo(dragY); };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) scrollTimer.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Adds a column with a minimum width and a share of any extra space.</summary>
    public void AddColumn(string text, int minimum, double share, HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        columnSizes.Add((minimum, share));
        // Starts without a width, so the others are narrowed first. Otherwise Windows shows a sideways scrollbar and leaves it there.
        Columns.Add(text, 0, alignment);
        FitColumns(ClientSize.Width);
    }

    public void RemoveLastColumn()
    {
        // The column first: removing it can resize the list, which needs a size for every column.
        Columns.RemoveAt(Columns.Count - 1);
        columnSizes.RemoveAt(columnSizes.Count - 1);
        FitColumns(ClientSize.Width);
    }

    /// <summary>Changes rows or selection without raising SelectionChanged.</summary>
    public void UpdateRows(Action change)
    {
        // With an image list, Windows Forms loses track of rows that were added before the list has a window.
        if (!IsHandleCreated) CreateHandle();
        changingSelection = true;
        BeginUpdate();
        try
        {
            change();
        }
        finally
        {
            EndUpdate();
            changingSelection = false;
        }
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        FitColumns(ClientSize.Width);
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        // Narrow the columns before the list, or Windows shows a sideways scrollbar and leaves it there.
        if (width < Width) FitColumns(ClientSize.Width - (Width - width));
        base.SetBoundsCore(x, y, width, height, specified);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitColumns(ClientSize.Width);
    }

    private void FitColumns(int available)
    {
        if (!IsHandleCreated || columnSizes.Count == 0) return;
        double scale = DeviceDpi / 96.0;
        double extra = Math.Max(0, available - columnSizes.Sum(c => c.Minimum * scale));
        double shares = columnSizes.Sum(c => c.Share);
        for (int i = 0; i < Columns.Count; i++)
        {
            int width = (int)(columnSizes[i].Minimum * scale + extra * columnSizes[i].Share / shares);
            if (Columns[i].Width != width) Columns[i].Width = width;
        }
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        if (!changingSelection) SelectionChanged?.Invoke();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyData != (Keys.Control | Keys.A)) return;
        SelectWhere(_ => true);
        e.SuppressKeyPress = true;
    }

    protected override void WndProc(ref Message m)
    {
        int y = (short)((long)m.LParam >> 16), keys = (int)((long)m.WParam & 0xFFFF);
        switch (m.Msg)
        {
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK:
                Focus();
                Press(y, (keys & MK_CONTROL) != 0, (keys & MK_SHIFT) != 0);
                return; // not passed on, or Windows would start its own drag
            case WM_MOUSEMOVE when dragStart >= 0:
                if ((keys & MK_LBUTTON) != 0) DragTo(y);
                else EndDrag();
                return; // not passed on: Windows Forms releases the mouse on every move
            case WM_LBUTTONUP or WM_CAPTURECHANGED:
                EndDrag();
                break;
        }
        base.WndProc(ref m);
    }

    private void Press(int y, bool ctrl, bool shift)
    {
        if (Items.Count == 0) return;
        int row = GetRowAt(y);
        dragBase = ctrl ? SelectedIndices.Cast<int>().ToHashSet() : [];
        dragSelects = !dragBase.Contains(row);

        // Windows remembers where a Shift selection starts; using that keeps Shift with the arrow keys in step.
        int mark = (int)SendMessage(Handle, LVM_GETSELECTIONMARK, 0, 0);
        dragStart = shift && mark >= 0 && mark < Items.Count ? mark : row;
        if (row < Items.Count) FocusedItem = Items[row];
        Capture = true;
        scrollTimer.Start();
        DragTo(y);
    }

    private void DragTo(int y)
    {
        dragY = y;
        int row = GetRowAt(y);
        int first = Math.Min(dragStart, row), last = Math.Max(dragStart, row);
        SelectWhere(i => i >= first && i <= last ? dragSelects : dragBase.Contains(i));
        if (dragStart < Items.Count) SendMessage(Handle, LVM_SETSELECTIONMARK, 0, dragStart); // changing rows moves it
        EnsureVisible(Math.Min(row, Items.Count - 1)); // scrolls when dragging past the edge
    }

    private void EndDrag()
    {
        if (dragStart < 0) return;
        dragStart = -1;
        scrollTimer.Stop();
        Capture = false;
    }

    private void SelectWhere(Func<int, bool> choose)
    {
        List<ListViewItem> changed = Items.Cast<ListViewItem>().Where(item => item.Selected != choose(item.Index)).ToList();
        if (changed.Count == 0) return;
        UpdateRows(() => changed.ForEach(item => item.Selected = !item.Selected));
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// The row at a height in the list: one beyond the visible rows when past an edge,
    /// and the row count when below the last row.
    /// </summary>
    private int GetRowAt(int y)
    {
        int top = TopItem?.Index ?? 0;
        Rectangle bounds = Items[top].Bounds;
        int row = top + (int)Math.Floor((y - bounds.Top) / (double)bounds.Height);
        int lastVisible = top + (ClientSize.Height - bounds.Top) / bounds.Height;
        return Math.Clamp(Math.Clamp(row, top - 1, Math.Max(top, lastVisible)), 0, Items.Count);
    }
}
