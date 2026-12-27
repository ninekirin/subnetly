using Avalonia.Data;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    async Task ImportExcel()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new()
        {
            Title = T("ReadExcel"),
            FileTypeFilter = [new FilePickerFileType("Excel") { Patterns = ["*.xlsx", "*.xls"] }]
        });
        var input = files.FirstOrDefault()?.TryGetLocalPath();
        if (input == null) return;
        var body = Stack(Label(Path.GetFileName(input), 16, true));
        var automatic = new CheckBox { Content = T("AutoCidr"), IsChecked = true };
        body.Children.Add(automatic);
        var prefix = Field(body, "Prefix", "24");
        prefix.IsEnabled = false;
        var names = new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var groups = new ComboBox { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var naming = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 12 };
        naming.Children.Add(Stack(Label(T("GroupFrom")), groups));
        var nameSelection = Stack(Label(T("NameFrom")), names);
        Grid.SetColumn(nameSelection, 1);
        naming.Children.Add(nameSelection);
        naming.IsVisible = false;
        body.Children.Add(naming);
        var summary = Stack();
        body.Children.Add(summary);
        var dialog = Dialog("ReadExcel", body, 660);
        var save = Btn("ImportNew", () => dialog.Close(true), true);
        save.IsEnabled = false;
        body.Children.Add(Row(Btn("Cancel", () => dialog.Close(false)), save));
        WorkbookImport? plan = null;
        int version = 0;
        async Task Preview()
        {
            var request = ++version;
            save.IsEnabled = false;
            summary.Children.Clear();
            if (!int.TryParse(Value(prefix), out int bits) || bits is < 0 or > 32) { summary.Children.Add(Label(T("Invalid"))); return; }
            if (automatic.IsChecked == true) bits = -1;
            summary.Children.Add(Label(T("Reading")));
            try
            {
                await Task.Delay(200);
                if (request != version) return;
                var nameColumn = names.SelectedIndex > 0 ? names.SelectedItem as string : null;
                var groupColumn = groups.SelectedIndex > 0 ? groups.SelectedItem as string : null;
                var result = await Task.Run(() => WorkbookImport.Read(input, bits, nameColumn, groupColumn));
                if (request != version) return;
                if (plan == null && result.NameColumns.Count > 0)
                {
                    groups.ItemsSource = result.NameColumns.Prepend(T("SheetName")).ToArray();
                    groups.SelectedIndex = 0;
                    groups.SelectionChanged += async (_, _) => await Preview();
                    names.ItemsSource = result.NameColumns.Prepend(T("Unnamed")).ToArray();
                    names.SelectedIndex = 0;
                    names.SelectionChanged += async (_, _) => await Preview();
                    naming.IsVisible = true;
                }
                plan = result;
                automatic.IsEnabled = result.Inferred; prefix.IsEnabled = result.Inferred && automatic.IsChecked != true;
                summary.Children.Clear();
                summary.Children.Add(Label($"{T("Subnets")}   {result.Blocks.Count()}      {T("Records")}   {result.Count}      {T("Fields")}   {result.Fields.Count()}"));
                summary.Children.Add(Label($"{T("Duplicates")}   {result.Duplicates}      {T("Skipped")}   {result.Skipped}"));
                summary.Children.Add(PreviewTable(result));
                save.IsEnabled = true;
            }
            catch
            {
                if (request != version) return;
                summary.Children.Clear();
                summary.Children.Add(Label(T("InvalidWorkbook")));
            }
        }
        automatic.IsCheckedChanged += async (_, _) => { prefix.IsEnabled = automatic.IsChecked != true; if (!prefix.IsEnabled) prefix.Text = "24"; await Preview(); };
        prefix.TextChanged += async (_, _) => await Preview();
        dialog.Closed += (_, _) => version++;
        dialog.Opened += async (_, _) => await Preview();
        if (!await dialog.ShowDialog<bool>(this) || plan == null) return;
        if (!await CanLeaveDocument()) return;
        if (!vm.Options.AutoSave)
        {
            var draft = Store.Untitled();
            try { draft.Change(() => plan.Populate(draft)); }
            catch { draft.Dispose(); throw; }
            vm.Open(draft);
            filterText = "";
            Build();
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = T("ImportNew"),
            DefaultExtension = "subnetly",
            SuggestedFileName = Path.GetFileNameWithoutExtension(input),
            FileTypeChoices = [new FilePickerFileType("Subnetly") { Patterns = ["*.subnetly"] }]
        });
        if (file?.TryGetLocalPath() is not string selected) return;
        var path = WorkbookImport.Destination(selected);
        var replace = File.Exists(path);
        if (replace && path != selected)
        {
            var confirm = Stack(Label(T("ReplaceAsk")), Label(Path.GetFileName(path), 14, true));
            var prompt = Dialog("ReadExcel", confirm);
            confirm.Children.Add(Row(Btn("Cancel", () => prompt.Close(false)), Btn("Replace", () => prompt.Close(true), true)));
            if (!await prompt.ShowDialog<bool>(this)) return;
        }
        IsEnabled = false;
        try
        {
            try { await Task.Run(() => plan.Create(path, replace)); }
            catch (FileVersionException error)
            {
                IsEnabled = true;
                if (!await ConfirmUpgrade(path, error)) return;
                IsEnabled = false;
                await Task.Run(() => plan.Create(path, replace, upgrade: true));
            }
            vm.Open(new(path));
            filterText = "";
            Build();
        }
        finally { IsEnabled = true; }
    }

    internal static DataGrid PreviewTable(WorkbookImport plan)
    {
        var table = new DataGrid
        {
            CanUserReorderColumns = false,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserResizeColumns = true,
            Height = 250,
            RowHeight = 34,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = Line,
            ItemsSource = plan.Blocks.ToList()
        };
        StyleSelection(table);
        void Add(string title, string property, double width) => table.Columns.Add(new DataGridTextColumn
        {
            Header = T(title),
            Binding = new Binding(property),
            Width = new DataGridLength(width),
            MinWidth = 65,
            CanUserSort = false
        });
        Add("Group", "Subnet.Folder", 150);
        Add("Name", "Subnet.Name", 185);
        Add("Cidr", "Subnet.Net", 165);
        Add("Records", "Entries.Count", 90);
        EnableSizing(table, (row, col) =>
        {
            var block = (WorkbookImport.Block)row;
            return col.DisplayIndex switch
            {
                0 => block.Subnet.Folder,
                1 => block.Subnet.Name,
                2 => block.Subnet.Net.ToString(),
                _ => block.Entries.Count.ToString()
            };
        });
        return table;
    }
}
