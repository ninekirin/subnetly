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
        var naming = Stack(Label(T("NameFrom")), names);
        naming.IsVisible = false;
        body.Children.Add(naming);
        var summary = Stack();
        body.Children.Add(summary);
        var dialog = Dialog("ReadExcel", body, 510);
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
                var result = await Task.Run(() => WorkbookImport.Read(input, bits, nameColumn));
                if (request != version) return;
                if (plan == null && result.NameColumns.Count > 0)
                {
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
                var preview = Stack();
                foreach (var block in result.Blocks.Take(300))
                    preview.Children.Add(Label($"{block.Subnet.Folder}   {block.Subnet.Name}   {block.Subnet.Net}   ·   {block.Entries.Count}"));
                summary.Children.Add(new ScrollViewer { Content = preview, MaxHeight = 230 });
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
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = T("ImportNew"),
            DefaultExtension = "subnetly",
            SuggestedFileName = Path.GetFileNameWithoutExtension(input) + ".subnetly",
            FileTypeChoices = [new FilePickerFileType("Subnetly") { Patterns = ["*.subnetly"] }]
        });
        if (file?.TryGetLocalPath() is not string path) return;
        IsEnabled = false;
        try
        {
            await Task.Run(() => plan.Create(path));
            vm.Open(new(path));
            filterText = "";
            Build();
        }
        finally { IsEnabled = true; }
    }
}
