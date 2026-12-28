using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    public sealed class AddressRow : ObservableObject
    {
        public Entry Item { get; private set; } = null!;
        public string? VendorHint => Item.Mac.Length == 0 ? null : $"{Item.Mac}\n{T("Vendor")}  {MacVendor.Lookup(Item.Mac)}";
        public string[] Cells { get; private set; } = [];
        public IBrush?[] Highlights { get; private set; } = [];
        internal void Highlight(int[] indices)
        {
            // A new array makes Avalonia re-evaluate the indexed cell bindings.
            Highlights = new IBrush?[Cells.Length];
            Array.Fill(Highlights, Brushes.Transparent);
            foreach (int index in indices) Highlights[index] = Selection;
            OnPropertyChanged(nameof(Highlights));
        }
        public IBrush Tint { get; private set; } = Brushes.Transparent;
        public Signal? Indicator { get; private set; }
        internal void Update(Subnet subnet, Entry item, List<Parameter> fields, Signal? indicator)
        {
            Item = item;
            Indicator = indicator;
            OnPropertyChanged(nameof(Indicator));
            Cells = AddressProperties.Cells(item, T(Kind(subnet, item)), fields);
            if (Highlights.Length != Cells.Length) Highlights = Enumerable.Repeat<IBrush?>(Brushes.Transparent, Cells.Length).ToArray();
            int color = item.Address == subnet.Router ? 6 : !subnet.Net.Contains(item.Address) ? item.Address == subnet.Net.Start ? 4 : 5 : (int)item.Status;
            Tint = StateBrushes[color];
            OnPropertyChanged(nameof(Tint));
            OnPropertyChanged(nameof(Cells));
            OnPropertyChanged(nameof(VendorHint));
        }
    }

    void SaveViewPreferences()
    {
        try { vm.Data.SaveView(); }
        catch (Exception ex) { Error(this, ex); }
    }
    Action? fitCurrentColumns;
    Action? refreshTable;

    // Replacing ItemsSource resets both scrollbars. Keep a surviving visible IP
    // at the same screen height when a filter adds or removes rows above it.
    static void ReplaceRows(DataGrid table, List<AddressRow> rows)
    {
        var selected = table.SelectedItem as AddressRow;
        var column = table.CurrentColumn;
        var viewport = table.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();
        if (viewport == null || rows.Count == 0)
        {
            table.ItemsSource = rows;
            return;
        }
        var bars = table.GetVisualDescendants().OfType<ScrollBar>().ToArray();
        double Offset(Orientation axis) => bars.FirstOrDefault(b => b.Orientation == axis)?.Value ?? 0;
        var x = Offset(Orientation.Horizontal);
        var y = Offset(Orientation.Vertical);
        var anchor = viewport.GetVisualDescendants().OfType<DataGridRow>()
            .Where(r => r.DataContext is AddressRow item && rows.Contains(item))
            .OrderByDescending(r => r.DataContext == selected).FirstOrDefault();
        var item = anchor?.DataContext as AddressRow;
        var top = anchor?.TranslatePoint(default, viewport)?.Y;

        table.ItemsSource = rows;
        if (selected != null && rows.Contains(selected))
        {
            table.SelectedItem = selected;
            if (column != null) table.CurrentColumn = column;
        }
        table.UpdateLayout();
        var dy = y - Offset(Orientation.Vertical);
        if (item != null && top != null)
        {
            table.ScrollIntoView(item, null);
            table.UpdateLayout();
            var restored = viewport.GetVisualDescendants().OfType<DataGridRow>().FirstOrDefault(r => r.DataContext == item);
            if (restored?.TranslatePoint(default, viewport) is Point position) dy = position.Y - top.Value;
        }
        var delta = new Vector(x - Offset(Orientation.Horizontal), dy);
        if (delta == default) return;
        var gesture = ScrollGestureEventArgs.GetNextFreeId();
        viewport.RaiseEvent(new ScrollGestureEventArgs(gesture, delta));
        viewport.RaiseEvent(new ScrollGestureEndedEventArgs(gesture));
        table.UpdateLayout();
    }

    static Button TableCopyButton(DataGrid table, string key, Action copy) => Btn(key, () =>
    {
        copy();
        // DataGrid draws the current cell outline only while it has keyboard focus.
        table.Focus();
    });

    Control BuildTable(Subnet subnet, ContentControl columnFilters, Action updatePager)
    {
        var fields = vm.Data.Parameters();
        var widths = vm.Data.View.Widths;
        var pinned = vm.Data.View.Pinned;
        var titles = AddressProperties.Titles(fields);
        var table = new DataGrid
        {
            AutoGenerateColumns = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            IsReadOnly = false,
            ClipboardCopyMode = DataGridClipboardCopyMode.None,
            CanUserResizeColumns = true,
            CanUserReorderColumns = false,
            SelectionMode = DataGridSelectionMode.Extended,
            RowHeight = 34,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            HorizontalGridLinesBrush = Line,
            VerticalGridLinesBrush = Line
        };
        StyleSelection(table, cellsOnly: true);
        var selection = activeSelection = new TableSelection(table, titles);
        string[] keys = [.. AddressProperties.Columns.Select(k => "standard:" + k), .. fields.Select(f => "custom:" + f.Name)];
        var columnsByKey = new Dictionary<string, DataGridColumn>();
        var rows = vm.Visible().Select(e => { var r = new AddressRow(); r.Update(subnet, e, fields, Indicator(subnet, e)); return r; }).ToList();
        // Measure once per page, including rows outside the virtualized viewport.
        double[]? measured = null;
        void FitColumns()
        {
            var available = table.Bounds.Width;
            if (available <= 0) return;
            measured ??= keys.Select((key, i) =>
                ContentWidth(table, columnsByKey[key], rows.Select(row => row.Cells[i]))).ToArray();
            var sizes = FitWidths(keys, widths, available, measured);
            for (int i = 0; i < keys.Length; i++)
            {
                var column = columnsByKey[keys[i]];
                if (Math.Abs(column.Width.Value - sizes[i]) > .01)
                    column.Width = new DataGridLength(sizes[i]);
            }

            // Keep a scrollable area even when the saved frozen columns are wider than the window.
            var frozen = 0;
            double space = available;
            foreach (var i in Enumerable.Range(0, keys.Length).Where(i => pinned.Contains(keys[i])))
            {
                space -= sizes[i];
                if (space < 80 && sizes.Sum() > available) break;
                frozen++;
            }
            if (table.FrozenColumnCount != frozen) table.FrozenColumnCount = frozen;
        }
        foreach (int i in Enumerable.Range(0, titles.Length).OrderByDescending(i => pinned.Contains(keys[i])))
        {
            var key = keys[i];
            var header = new TextBlock { Text = titles[i] };
            var pin = new MenuItem { Header = T(pinned.Contains(key) ? "UnpinColumn" : "PinColumn") };
            var menu = new ContextMenu();
            menu.Items.Add(pin);
            var reset = new MenuItem { Header = T("AutoWidth") };
            menu.Items.Add(reset);
            menu.Opening += (_, _) => reset.IsEnabled = widths.ContainsKey(key);
            reset.Click += (_, _) =>
            {
                widths.Remove(key);
                SaveViewPreferences();
                FitColumns();
            };
            header.AttachedToVisualTree += (_, _) =>
            {
                var columnHeader = header.FindAncestorOfType<DataGridColumnHeader>();
                if (columnHeader != null) columnHeader.ContextMenu = menu;
            };
            pin.Click += (_, _) =>
            {
                selection.Reset();
                if (!pinned.Remove(key)) pinned.Add(key);
                SaveViewPreferences();
                table.FrozenColumnCount = 0;
                var ordered = keys.OrderByDescending(pinned.Contains).Select(k => columnsByKey[k]).ToArray();
                for (int columnIndex = 0; columnIndex < ordered.Length; columnIndex++) ordered[columnIndex].DisplayIndex = columnIndex;
                FitColumns();
                pin.Header = T(pinned.Contains(key) ? "UnpinColumn" : "PinColumn");
            };
            var col = new AddressColumn(i, i < AddressProperties.Columns.Length ? null : fields[i - AddressProperties.Columns.Length])
            {
                Header = header,
                MinWidth = 65,
                Width = new DataGridLength(65),
                IsReadOnly = i == 0,
                CanUserSort = false
            };
            columnsByKey.Add(key, col);
            table.Columns.Add(col);
        }
        var indices = keys.Select((key, i) => (key, i)).ToDictionary(x => columnsByKey[x.key], x => x.i);
        fitCurrentColumns = FitColumns;
        table.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) FitColumns();
        };
        EnableSizing(table, (row, col) => ((AddressRow)row).Cells[indices[col]], col =>
        {
            widths[keys[indices[col]]] = col.Width.Value;
            FitColumns();
            SaveViewPreferences();
            RefreshNativeCommands();
        });
        var column = new ComboBox { ItemsSource = titles, SelectedIndex = 2, Width = 135 };
        var query = new TextBox { Watermark = T("Column"), Width = 132 };
        bool Match(AddressRow r) => column.SelectedIndex < 0 || r.Cells[column.SelectedIndex].Contains(Value(query), StringComparison.OrdinalIgnoreCase);
        void Filter()
        {
            selection.Reset();
            table.ItemsSource = rows.Where(Match).ToList();
        }
        column.SelectionChanged += (_, _) => Filter();
        query.TextChanged += (_, _) => Filter();
        Filter();
        bool CanRelease(AddressRow row) => subnet.Net.Contains(row.Item.Address) && row.Item != new Entry(row.Item.Address);
        IEnumerable<AddressRow> ReleasableRows() => selection.SelectedRows.Where(CanRelease);
        void RefreshBatch(Entry[] changes, int[]? clearedColumns = null)
        {
            checkingDevices?.Cancel();
            foreach (var entry in changes)
                if (entry.Status == State.Available) signals.Remove(entry.Address);
            if (inspector.Content != null && changes.FirstOrDefault(e => e.Address == editingAddress) is { } updated)
                RefreshInspector(subnet, updated, clearedColumns);
            refreshTable?.Invoke();
            UpdateCheckButton();
            UpdateHistory();
        }
        void Release()
        {
            var selected = ReleasableRows().Select(r => new Entry(r.Item.Address)).ToArray();
            if (selected.Length == 0) return;
            Form("Batch", Stack(Label(T("BatchAsk")), Label($"{subnet.Net}    {selected.Length}", 16, true)),
                () => vm.Data.Change(() => vm.Data.Import(subnet, selected)), "Release", refresh: () => RefreshBatch(selected));
        }
        void ClearSelection()
        {
            if (!selection.HasRange && selection.SingleCellRow == null) return;
            var (targets, columns) = selection.Range(false);
            try
            {
                var changes = (from row in targets
                               where CanRelease(row)
                               let updated = AddressProperties.ClearCells(row.Item, columns, fields)
                               where updated != row.Item
                               select updated).ToArray();
                if (changes.Length == 0) return;
                vm.Data.Change(() => vm.Data.Import(subnet, changes));
                RefreshBatch(changes, columns);
            }
            catch (Exception ex) { Error(this, ex); }
        }
        var copyCells = TableCopyButton(table, "CopyCells", () => CopySelection(false));
        var copyHeaders = TableCopyButton(table, "CopyHeaders", () => CopySelection(true));
        ToolTip.SetTip(copyCells, Hint("CopyCells"));
        ToolTip.SetTip(copyHeaders, Hint("CopyHeaders"));
        var copyIp = TableCopyButton(table, "Copy", () =>
        {
            if (selection.SingleCellRow is { } row) Copy(row.Item.IP);
        });
        var copyDetails = TableCopyButton(table, "CopyProperties", () =>
        {
            if (selection.SingleCellRow is { } row) CopyProperties(subnet, row.Item);
        });
        var batch = Btn("Batch", Release);
        ToolTip.SetTip(batch, T("Multi"));
        void UpdateCopyButtons()
        {
            var single = selection.SingleCellRow != null;
            copyIp.IsEnabled = copyDetails.IsEnabled = single;
            copyCells.IsEnabled = copyHeaders.IsEnabled = single || selection.HasRange;
        }
        selection.RangeChanged += UpdateSelection;
        table.CurrentCellChanged += (_, _) => UpdateCopyButtons();
        void UpdateSelection()
        {
            UpdateCopyButtons();
            var count = ReleasableRows().Count();
            batch.IsEnabled = count > 0;
            batch.Content = $"{T("Batch")} ({count})";
        }
        table.SelectionChanged += (_, _) => { UpdateSelection(); if (table.SelectedItems.Count != 1) inspector.Content = null; };
        UpdateSelection();
        var error = Label("");
        error.IsVisible = false;
        var editCell = EnableCellEditing(table, subnet, fields, error, selection);
        void CopySelection(bool headers)
        {
            if (selection.CopyText(headers) is { } text) Copy(text);
        }
        AttachTableKeys(table, editCell, selection, CopySelection, ClearSelection);
        object? doubleTap = null;
        DataGridColumn? contextColumn = null;
        table.AddHandler(PointerPressedEvent, (_, e) =>
        {
            doubleTap = null;
            if (e.GetCurrentPoint(table).Properties.IsRightButtonPressed)
                contextColumn = HitColumn(table, e.Source as Visual);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        void Activate(object? source, bool open)
        {
            if (selection.HasRange || !open && inspector.Content == null) return;
            if (source is not Control c || c.FindAncestorOfType<DataGridRow>()?.DataContext is not AddressRow row ||
                table.SelectedItems.Count > 1) return;
            if (inspector.Content == null || editingAddress != row.Item.Address)
                Inspect(subnet, row.Item, false);
            if (table.CurrentColumn is { } column && indices.TryGetValue(column, out int index))
                FocusField(index, selection);
        }
        table.Tapped += (_, e) => Activate(e.Source, false);
        // DoubleTapped can arrive on the second press. Wait for release so a drag
        // cannot open the inspector and move columns under the pointer.
        table.DoubleTapped += (_, e) =>
        {
            if (selection.IsPressed) doubleTap = e.Source;
            else Activate(e.Source, true);
        };
        table.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (doubleTap != null) Activate(doubleTap, true);
            doubleTap = null;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        table.LoadingRow += (_, e) =>
        {
            if (e.Row.DataContext is not AddressRow r) return;
            if (e.Row.Tag == null) { e.Row.Bind(BackgroundProperty, new Binding(nameof(AddressRow.Tint))); e.Row.Tag = true; }
            DataGridColumn? ContextColumn() => contextColumn ?? table.CurrentColumn;
            var menu = new ContextMenu();
            menu.Closed += (_, _) => contextColumn = null;
            foreach (var key in new[] { "CopyCells", "CopyHeaders", "PasteTable", "-", "Copy", "CopyProperties", "-", "EditCell", "Edit", "Release", "Batch" })
            {
                if (key == "-") { menu.Items.Add(new Separator()); continue; }
                var action = new MenuItem { Header = T(key), InputGesture = Shortcuts.GetValueOrDefault(key) };
                if (key == "EditCell")
                {
                    menu.Opening += (_, _) => action.IsEnabled = ContextColumn()?.IsReadOnly == false && subnet.Net.Contains(r.Item.Address);
                }
                action.Click += (_, _) =>
                {
                    if (key == "Batch") Release();
                    else if (key == "PasteTable") _ = PasteTable(true);
                    else if (key == "CopyCells" || key == "CopyHeaders") CopySelection(key == "CopyHeaders");
                    else if (key == "Copy") Copy(r.Item.IP);
                    else if (key == "CopyProperties") CopyProperties(subnet, r.Item);
                    else if (key == "EditCell") { if (ContextColumn() is { } target) editCell(target, r); }
                    else if (key == "Edit") Inspect(subnet, r.Item, true);
                    else if (CanRelease(r)) SaveAddress(subnet, new(r.Item.Address));
                };
                menu.Items.Add(action);
            }
            e.Row.ContextMenu = menu;
        };
        refreshTable = () =>
        {
            if (vm.Compact) updatePager();
            // Keep the viewport and cell selection when editing does not change the visible IPs.
            var previous = rows.ToDictionary(r => r.Item.Address);
            rows.Clear();
            foreach (var item in vm.Visible())
            {
                var row = previous.GetValueOrDefault(item.Address) ?? new AddressRow();
                if (row.Item != item) row.Update(subnet, item, fields, Indicator(subnet, item));
                rows.Add(row);
            }
            var visible = rows.Where(Match).ToList();
            if (!table.ItemsSource.Cast<AddressRow>().SequenceEqual(visible))
            {
                selection.Reset();
                ReplaceRows(table, visible);
            }
            UpdateUsage(subnet);
            measured = null;
            FitColumns();
            UpdateSelection();
        };
        columnFilters.Content = Flow(column, query);
        var panel = new DockPanel { Margin = new Thickness(18, 0, 18, 0) };
        var actions = new WrapPanel
        {
            Margin = new Thickness(0, 8, 0, 0),
            ItemSpacing = 8,
            LineSpacing = 6,
            Children = { copyCells, copyHeaders, copyIp, copyDetails, batch }
        };
        Attach(panel, actions, Dock.Bottom);
        Attach(panel, error, Dock.Bottom);
        panel.Children.Add(table);
        return panel;
    }
}
