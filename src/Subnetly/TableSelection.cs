using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Subnetly;

public partial class MainWindow
{
    sealed class TableSelection
    {
        readonly DataGrid table;
        readonly string[] titles;
        readonly record struct Cell(AddressRow Row, AddressColumn Column);
        Cell? anchor, end;
        IPointer? dragPointer;
        readonly DispatcherTimer scroll = new() { Interval = TimeSpan.FromMilliseconds(40) };
        DataGridRowsPresenter? viewport;
        int gesture;
        Point start, pointer;
        Vector velocity;
        AddressRow[] marked = [];
        AddressColumn[] columns = [];

        public bool CellChanged { get; set; }
        public bool CommitCell() => table.CommitEdit();
        public bool IsPressed => dragPointer != null;
        public bool HasRange => marked.Length > 0;
        public IEnumerable<AddressRow> SelectedRows => HasRange ? marked : table.SelectedItems.Cast<AddressRow>();
        public event Action? RangeChanged;

        // A rectangle can span several cells even when DataGrid selects just one row.
        public AddressRow? SingleCellRow
        {
            get
            {
                if (HasRange) return marked.Length == 1 && columns.Length == 1 ? marked[0] : null;
                if (table.SelectedItems.Count != 1) return null;
                return anchor?.Row ?? (table.CurrentColumn is AddressColumn ? table.SelectedItem as AddressRow : null);
            }
        }

        AddressRow[] Rows => table.ItemsSource.Cast<AddressRow>().ToArray();
        AddressColumn[] Columns => table.Columns.Cast<AddressColumn>().OrderBy(c => c.DisplayIndex).ToArray();

        public TableSelection(DataGrid table, string[] titles)
        {
            this.table = table;
            this.titles = titles;
            scroll.Tick += (_, _) =>
            {
                if (viewport == null || dragPointer == null) return;
                viewport.RaiseEvent(new ScrollGestureEventArgs(gesture, velocity));
                table.UpdateLayout();
                ExtendAtPointer();
            };
            table.DetachedFromVisualTree += (_, _) => EndDrag();
            table.SelectionChanged += (_, _) =>
            {
                if (anchor != null) return;
                var selected = table.SelectedItems.Cast<AddressRow>().ToHashSet();
                if (selected.Count > 1) Mark(Rows.Where(selected.Contains).ToArray(), Columns);
                else if (marked.Length > 0) Reset();
            };
            table.AddHandler(PointerPressedEvent, Press, RoutingStrategies.Tunnel);
            table.AddHandler(PointerMovedEvent, (_, e) => Move(e), RoutingStrategies.Tunnel, true);
            table.AddHandler(PointerReleasedEvent, (_, e) =>
            {
                if (e.Pointer != dragPointer) return;
                Move(e);
                EndDrag();
            }, RoutingStrategies.Tunnel, true);
            table.PointerCaptureLost += (_, e) =>
            {
                if (e.Pointer == dragPointer && e.Pointer.Captured != table) EndDrag();
            };
        }

        public void SelectAll()
        {
            Reset();
            table.SelectAll();
            Mark(Rows, Columns);
        }

        public void Reset()
        {
            foreach (var row in marked) row.Highlight([]);
            marked = [];
            columns = [];
            anchor = end = null;
            EndDrag();
            RangeChanged?.Invoke();
        }

        void EndDrag()
        {
            var captured = dragPointer;
            dragPointer = null;
            StopScrolling();
            viewport = null;
            if (captured?.Captured == table) captured.Capture(null);
        }

        void StopScrolling()
        {
            if (!scroll.IsEnabled) return;
            scroll.Stop();
            viewport?.RaiseEvent(new ScrollGestureEndedEventArgs(gesture));
        }

        void Press(object? sender, PointerPressedEventArgs e)
        {
            var source = e.Source as Visual;
            if (source?.GetSelfAndVisualAncestors().Any(v => v is TextBox or ComboBox) == true ||
                source?.FindAncestorOfType<DataGridRow>()?.DataContext is not AddressRow row ||
                HitColumn(table, source) is not AddressColumn column) return;

            var target = new Cell(row, column);
            if (e.GetCurrentPoint(table).Properties.IsRightButtonPressed)
            {
                if (marked.Contains(row) && columns.Contains(column)) return;
                Reset();
                anchor = target;
                RangeChanged?.Invoke();
                return;
            }
            if (!e.GetCurrentPoint(table).Properties.IsLeftButtonPressed) return;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && anchor != null)
            {
                Extend(target);
                e.Handled = true;
                return;
            }
            Reset();
            if (e.KeyModifiers.HasFlag(Mod)) return;
            anchor = target;
            RangeChanged?.Invoke();
            viewport = source.FindAncestorOfType<DataGridRowsPresenter>();
            if (viewport == null) return;
            start = e.GetPosition(viewport);
            dragPointer = e.Pointer;
        }

        void Move(PointerEventArgs e)
        {
            // macOS may omit the left-button flag on drag events. Track the initiating pointer instead.
            if (e.Pointer != dragPointer || anchor == null || viewport == null) return;
            pointer = e.GetPosition(viewport);
            if (end == null && Math.Abs(pointer.X - start.X) + Math.Abs(pointer.Y - start.Y) < 4) return;
            if (!table.IsKeyboardFocusWithin) table.Focus();
            e.Pointer.Capture(table);
            e.Handled = true;
            ExtendAtPointer();

            // Keep scrolling while the pointer stays at the edge, even outside the grid.
            static double Speed(double position, double extent) =>
                Math.Clamp(position - extent + 24, 0, 36) - Math.Clamp(24 - position, 0, 36);
            velocity = new(Speed(pointer.X, viewport.Bounds.Width), Speed(pointer.Y, viewport.Bounds.Height));
            if (velocity == default) StopScrolling();
            else if (!scroll.IsEnabled)
            {
                gesture = ScrollGestureEventArgs.GetNextFreeId();
                scroll.Start();
            }
        }

        void ExtendAtPointer()
        {
            if (viewport == null) return;
            var size = viewport.Bounds.Size;
            if (size.Width < 36 || size.Height < 36) return;
            // Stay inside the rows, clear of the overlay scrollbars.
            var point = new Point(Math.Clamp(pointer.X, 2, size.Width - 17), Math.Clamp(pointer.Y, 2, size.Height - 17));
            if (viewport.InputHitTest(point) is not Visual source ||
                source.FindAncestorOfType<DataGridRow>()?.DataContext is not AddressRow row ||
                HitColumn(table, source) is not AddressColumn column) return;
            var target = new Cell(row, column);
            if (target != (end ?? anchor)) Extend(target);
        }

        void Extend(Cell target)
        {
            if (anchor is not { } first) return;
            var rows = Rows;
            int x = first.Column.DisplayIndex, y = Array.IndexOf(rows, first.Row);
            int u = target.Column.DisplayIndex, v = Array.IndexOf(rows, target.Row);
            if (y < 0 || v < 0) { Reset(); return; }
            end = target;
            Mark(rows[Math.Min(y, v)..(Math.Max(y, v) + 1)], Columns[Math.Min(x, u)..(Math.Max(x, u) + 1)]);
        }

        void Mark(AddressRow[] next, AddressColumn[] nextColumns)
        {
            foreach (var previous in marked.Except(next)) previous.Highlight([]);
            var indexes = nextColumns.Select(c => c.Index).ToArray();
            var changed = columns.SequenceEqual(nextColumns) ? next.Except(marked) : next;
            foreach (var row in changed) row.Highlight(indexes);
            marked = next;
            columns = nextColumns;
            RangeChanged?.Invoke();
        }

        public void Navigate(KeyEventArgs e)
        {
            if (e.KeyModifiers != KeyModifiers.Shift)
            {
                Reset();
                return;
            }
            if (table.SelectedItem is not AddressRow row || table.CurrentColumn is not AddressColumn column) return;
            anchor ??= new Cell(row, column);
            var current = end ?? anchor.Value;
            var rows = Rows;
            int y = Array.IndexOf(rows, current.Row) + (e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0);
            int x = current.Column.DisplayIndex + (e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0);
            e.Handled = true;
            if (x < 0 || x >= table.Columns.Count || y < 0 || y >= rows.Length) return;
            var next = new Cell(rows[y], Columns[x]);
            Extend(next);
            table.ScrollIntoView(next.Row, next.Column);
        }

        public (AddressRow[] Rows, int[] Columns) Range(bool extend)
        {
            if (marked.Length > 0)
                return (marked, columns.Select(c => c.Index).ToArray());
            var row = anchor?.Row ?? table.SelectedItem as AddressRow;
            var col = anchor?.Column ?? table.CurrentColumn as AddressColumn;
            if (extend)
                return (Rows.SkipWhile(r => r != row).ToArray(), Columns.Skip(col?.DisplayIndex ?? 0).Select(c => c.Index).ToArray());
            return row == null || col == null ? ([], []) : ([row], [col.Index]);
        }

        public string? CopyText(bool headers)
        {
            var (rows, cols) = Range(false);
            if (rows.Length == 0) return null;
            string Line(string[] values) => AddressProperties.Row(cols.Select(i => values[i]));
            var lines = rows.Select(r => Line(r.Cells));
            return string.Join(Environment.NewLine, headers ? lines.Prepend(Line(titles)) : lines);
        }
    }
}
