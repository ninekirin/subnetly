using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    TableSelection? activeSelection;

    async Task PasteTable(bool readClipboard)
    {
        if (vm.Current is not { } subnet || activeSelection == null || !vm.Table) return;
        var (rows, columns) = activeSelection.Range(true);
        var targets = rows.Select(r => r.Item.Address).ToArray();
        var fields = vm.Data.Parameters();
        var titles = AddressProperties.Titles(fields);
        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto"), RowSpacing = 12, Margin = new(18) };
        var dialog = new Window
        {
            Title = $"{T("PasteTitle")}   {subnet.Net}",
            Content = body,
            Width = 840,
            Height = 558,
            MinWidth = 540,
            MinHeight = 390,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var input = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = 108,
            Watermark = T("PasteHint"),
            VerticalContentAlignment = VerticalAlignment.Top
        };
        var header = new CheckBox { Content = T("FirstHeader") };
        var skip = new CheckBox { Content = T("SkipOccupied") };
        var preview = new ContentControl();
        var message = Label("");
        var apply = Btn("Apply", () => dialog.Close(true), true);
        apply.IsEnabled = false;
        var footer = new DockPanel();
        Attach(footer, Row(Btn("Cancel", () => dialog.Close(false)), apply), Dock.Right);
        footer.Children.Add(message);
        foreach (var item in new Control[] { input, Flow(header, skip), preview, footer })
        {
            Grid.SetRow(item, body.Children.Count);
            body.Children.Add(item);
        }

        TablePaste? plan = null;
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        bool detect = true;
        void Preview()
        {
            delay.Stop();
            try
            {
                var records = TablePaste.Parse(input.Text ?? "");
                if (detect)
                {
                    detect = false;
                    header.IsChecked = records.Count != 0 && TablePaste.HasHeader(records[0], fields);
                    delay.Stop();
                }
                plan = TablePaste.Preview(vm.Data, subnet, fields, records, header.IsChecked == true,
                    skip.IsChecked == true, targets, columns);
                preview.Content = plan.Changes.Count == 0 ? null : PastePreview(plan, fields, titles);
                message.Text = records.Count == 0 ? "" : string.Format(T("PasteSummary"), plan.Changes.Count, plan.Skipped);
                apply.IsEnabled = plan.Changes.Count != 0;
            }
            catch (FormatException ex) { message.Text = ex.Message; }
            catch (Exception ex) { Error(dialog, ex); }
        }
        void Schedule(bool autoDetect)
        {
            detect = autoDetect;
            plan = null;
            apply.IsEnabled = false;
            message.Text = "";
            preview.Content = null;
            delay.Stop();
            delay.Start();
        }
        delay.Tick += (_, _) => Preview();
        input.TextChanging += (_, _) => Schedule(true);
        header.IsCheckedChanged += (_, _) => Schedule(false);
        skip.IsCheckedChanged += (_, _) => Schedule(false);
        dialog.Opened += async (_, _) =>
        {
            input.Focus();
            if (!readClipboard || dialog.Clipboard == null) return;
            try
            {
                var text = await dialog.Clipboard.TryGetTextAsync();
                if (dialog.IsVisible && string.IsNullOrEmpty(input.Text) && text != null)
                {
                    input.Text = text;
                    input.SelectAll();
                    Preview();
                }
            }
            catch (Exception ex) { if (dialog.IsVisible) Error(dialog, ex); }
        };
        dialog.Closed += (_, _) => delay.Stop();
        CloseOnEscape(dialog);
        if (!await dialog.ShowDialog<bool>(this) || plan == null) return;
        try
        {
            plan.Apply(vm.Data, subnet);
            checkingDevices?.Cancel();
            foreach (var change in plan.Changes)
            {
                var entry = change.After;
                if (Workspace.Effective(subnet, entry) == State.Available) signals.Remove(entry.Address);
                if (inspector.Content != null && editingAddress == entry.Address) Inspect(subnet, entry, false);
            }
            UpdateHistory();
            UpdateCheckButton();
            refreshTable?.Invoke();
        }
        catch (Exception ex) { Error(this, ex); }
    }

    static DataGrid PastePreview(TablePaste plan, List<Parameter> fields, string[] titles)
    {
        string[] Display(Entry entry) => AddressProperties.Cells(entry, T(entry.Status.ToString()), fields);
        var changes = plan.Changes.Select(change =>
        {
            var before = Display(change.Before);
            var after = Display(change.After);
            return new PasteRow(plan.Columns.Select(i => new PasteCell(before[i], after[i])).ToArray());
        }).ToArray();
        var grid = new DataGrid
        {
            IsReadOnly = true,
            AutoGenerateColumns = false,
            CanUserReorderColumns = false,
            CanUserResizeColumns = true,
            RowHeight = 34,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            VerticalGridLinesBrush = Line,
            HorizontalGridLinesBrush = Line,
            ItemsSource = changes
        };
        StyleSelection(grid, cellsOnly: true);
        var sample = new TextBlock { FontSize = Math.Max(15, grid.FontSize), FontFamily = grid.FontFamily, FontWeight = FontWeight.SemiBold };
        for (int i = 0; i < plan.Columns.Length; i++)
        {
            var column = new PasteColumn(i)
            {
                Header = titles[plan.Columns[i]],
                CanUserSort = false,
                MinWidth = 90,
                Binding = new Binding($"Cells[{i}].Text")
            };
            grid.Columns.Add(column);
            column.Width = new DataGridLength(Math.Min(600, ContentWidth(grid, column, changes.Take(256).Select(c => c.Cells[i].Text), sample)));
        }
        grid.FrozenColumnCount = 1;
        EnableSizing(grid, (item, col) => ((PasteRow)item).Cells[col.DisplayIndex].Text);
        return grid;
    }

    sealed record PasteRow(PasteCell[] Cells);

    readonly struct PasteCell
    {
        readonly bool changed;
        public string Text { get; }
        public IBrush Background => changed ? Selection : Brushes.Transparent;
        public FontWeight Weight => changed ? FontWeight.SemiBold : FontWeight.Normal;

        public PasteCell(string before, string after)
        {
            changed = before != after;
            Text = changed && before.Length > 0 ? $"{before} → {after}" : after;
        }
    }

    sealed class PasteColumn(int index) : DataGridTextColumn
    {
        protected override Control GenerateElement(DataGridCell cell, object dataItem)
        {
            var text = base.GenerateElement(cell, dataItem);
            cell.Bind(BackgroundProperty, new Binding($"Cells[{index}].Background"));
            text.Bind(TextBlock.FontWeightProperty, new Binding($"Cells[{index}].Weight"));
            return text;
        }
    }
}
