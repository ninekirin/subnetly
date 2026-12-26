using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using System.Globalization;
using static Subnetly.Texts;
using static Subnetly.Network;

namespace Subnetly;

public partial class MainWindow
{
    static Window Dialog(string key, Control body, int width = 410)
    {
        var w = new Window
        {
            Title = T(key),
            Width = width,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 760,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer { Content = new Border { Padding = new Thickness(22), Child = body } }
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        return w;
    }

    static async void Error(Window owner, Exception ex)
    {
        var msg = Label(T(ex is FileVersionException ? "NewerFormat" : ex is ExcelLimitException ? "ExcelLimit" : ex is FormatException ? "Invalid" : "Error"));
        msg.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var panel = Stack(msg);
        var d = Dialog("SubnetlyTitle", panel);
        panel.Children.Add(Btn("Close", d.Close));
        await d.ShowDialog(owner);
    }

    void Form(string key, StackPanel body, Action apply, string submit = "Save")
    {
        var d = Dialog(key, body);
        var save = Btn(submit, () =>
        {
            try { apply(); d.Close(); Build(); }
            catch (Exception ex) { Error(d, ex); }
        }, true);
        save.IsDefault = true;
        if (submit == "Save")
        {
            ToolTip.SetTip(save, Hint("Save"));
            d.KeyDown += (_, e) =>
            {
                if (!Shortcuts["Save"].Matches(e)) return;
                e.Handled = true;
                save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            };
        }
        body.Children.Add(Row(Btn("Cancel", d.Close), save));
        _ = d.ShowDialog(this);
    }

    static TextBox Field(StackPanel panel, string key, string value = "")
    {
        var input = new TextBox { Text = value };
        panel.Children.Add(Label(T(key)));
        panel.Children.Add(input);
        return input;
    }

    static string Value(TextBox b) => b.Text?.Trim() ?? "";

    void SubnetForm(Subnet? s, string? folder = null)
    {
        var body = Stack();
        var groups = vm.Data.Subnets().Select(n => n.Folder).Where(g => g != "").Distinct().Prepend("").ToList();
        var choices = new ComboBox
        {
            ItemsSource = groups.Select(g => g == "" ? T("Ungrouped") : g).Append(T("NewGroup")).ToArray(),
            SelectedIndex = groups.IndexOf(folder ?? s?.Folder ?? vm.Current?.Folder ?? ""),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var group = new TextBox { IsVisible = false, Watermark = T("NewGroup") };
        choices.SelectionChanged += (_, _) => group.IsVisible = choices.SelectedIndex == groups.Count;
        body.Children.Add(Label(T("Group")));
        body.Children.Add(choices);
        body.Children.Add(group);
        var name = Field(body, "Name", s?.Name ?? "");
        var cidr = Field(body, "Cidr", s?.Net.ToString() ?? "");
        var gateway = Field(body, "Gateway", s?.Gateway ?? "");
        var vlan = Field(body, "Vlan", s?.Vlan ?? "");
        var notes = Field(body, "Notes", s?.Notes ?? "");
        Form(s == null ? "Add" : "Edit", body, () =>
        {
            var selected = choices.SelectedIndex == groups.Count ? Value(group) : groups[choices.SelectedIndex];
            if (choices.SelectedIndex == groups.Count && selected == "") throw new FormatException();
            var item = new Subnet(s?.Id ?? 0, selected, Value(name), new(Value(cidr)), Value(gateway), Value(vlan), Value(notes));
            vm.Data.Change(() => vm.Select(item with { Id = vm.Data.Save(item) }));
            filterText = "";
        });
    }

    void DeleteSubnet(Subnet s) => Form("Delete", Stack(Label(s.Net.ToString(), 18, true), Label(T("Confirm"))),
        () => { vm.Data.Change(() => vm.Data.Delete(s)); vm.Select(vm.Data.Subnets().FirstOrDefault()); }, "Delete");

    void DefaultApp()
    {
        var key = OperatingSystem.IsMacOS() ? "AssociateMac" : OperatingSystem.IsWindows() ? "AssociateWindows" : "AssociateLinux";
        var hint = Label(T(key));
        hint.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var body = Stack(hint);
        var dialog = Dialog("DefaultApp", body, 480);
        var script = Path.Combine(AppContext.BaseDirectory, "register-subnetly.sh");
        if (OperatingSystem.IsLinux() && File.Exists(script))
        {
            var apply = Btn("SetDefault", () => { }, true);
            apply.Click += async (_, _) =>
            {
                apply.IsEnabled = false;
                try
                {
                    var start = new ProcessStartInfo("/bin/sh") { ArgumentList = { script }, UseShellExecute = false };
                    using var process = Process.Start(start)!;
                    await process.WaitForExitAsync();
                    if (process.ExitCode != 0) throw new IOException();
                    hint.Text = T("Associated");
                }
                catch (Exception ex)
                {
                    apply.IsEnabled = true;
                    if (dialog.IsVisible) Error(dialog, ex);
                }
            };
            body.Children.Add(apply);
        }
        body.Children.Add(Btn("Close", dialog.Close));
        _ = dialog.ShowDialog(this);
    }

    void Settings()
    {
        var languages = new ComboBox
        {
            ItemsSource = new[] { T("System") }.Concat(Languages.Select(l => CultureInfo.GetCultureInfo(l).NativeName)).ToArray(),
            SelectedIndex = Array.IndexOf(Languages, vm.Options.Language) + 1
        };
        var theme = new ComboBox { ItemsSource = new[] { T("System"), T("Light"), T("Dark") }, SelectedIndex = vm.Options.Theme };
        var auto = new CheckBox { Content = T("AutoCheck"), IsChecked = vm.Options.AutoCheck };
        Form("Settings", Stack(Label(T("Language")), languages, Label(T("Theme")), theme, auto),
            () => vm.Configure(languages.SelectedIndex <= 0 ? "" : Languages[languages.SelectedIndex - 1], theme.SelectedIndex, auto.IsChecked == true));
    }

    void About()
    {
        var body = Stack(Label($"Subnetly   {typeof(App).Assembly.GetName().Version!.ToString(3)}", 22, true), Label(T("Tag")), Label(T("Brand")));
        if (vm.IsOpen) body.Children.Add(Label($"{T("FileFormat")}  {vm.Data.FileFormat}"));
        var d = Dialog("About", body);
        body.Children.Add(Btn("Close", d.Close));
        _ = d.ShowDialog(this);
    }

    static void ShowVendor(StackPanel panel, TextBox mac)
    {
        var result = new SelectableTextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 13 };
        void Update()
        {
            var vendor = MacVendor.Lookup(Value(mac));
            result.IsVisible = vendor.Length > 0;
            result.Text = $"{T("Vendor")}  {vendor}";
        }
        panel.Children.Add(result);
        mac.TextChanged += (_, _) => Update();
        Update();
    }

    void VendorLookup()
    {
        var body = Stack();
        var mac = Field(body, "Mac");
        ShowVendor(body, mac);
        body.Children.Add(Label(T("VendorSource"), 12));
        var dialog = Dialog("LookupVendor", body);
        dialog.Opened += (_, _) => mac.Focus();
        body.Children.Add(Btn("Close", dialog.Close));
        _ = dialog.ShowDialog(this);
    }

    void Calculator()
    {
        var body = Stack();
        var input = Field(body, "Cidr", vm.Current?.Net.ToString() ?? "");
        var results = Stack();
        body.Children.Add(results);
        void Update()
        {
            results.Children.Clear();
            if (Value(input) == "") return;
            try
            {
                var n = new Network(Value(input));
                var keys = new[] { "Network", "Mask", "Wildcard", "Broadcast", "First", "Last", "Total", "Usable" };
                string[] values = [Ip(n.Start), Ip(n.Mask), Ip(n.Total - 1), Ip(n.End), Ip(n.First), Ip(n.Last), n.Total.ToString(), n.Usable.ToString()];
                for (int i = 0; i < keys.Length; i++)
                    results.Children.Add(Row(new TextBlock { Text = T(keys[i]), Width = 150 }, new SelectableTextBlock { Text = values[i] }));
            }
            catch (FormatException) { results.Children.Add(Label(T("Invalid"))); }
        }
        input.TextChanged += (_, _) => Update();
        Update();
        _ = Dialog("Calc", body).ShowDialog(this);
    }

    async Task<bool> ConfirmUpgrade(string path, FileVersionException error, bool restoring)
    {
        if (error.Version is < 0 or > Store.FormatVersion) throw error;
        var warning = Label(string.Format(T("UpgradeWarning"), error.Version, Store.FormatVersion));
        warning.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var note = Label(T(restoring ? "UpgradeCopy" : "UpgradeBackup"));
        note.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        var body = Stack(Label(Path.GetFileName(path), 16, true), warning, note);
        var dialog = Dialog("Upgrade", body, 460);
        body.Children.Add(Row(Btn("Cancel", () => dialog.Close(false)), Btn("Upgrade", () => dialog.Close(true), true)));
        return await dialog.ShowDialog<bool>(this);
    }

    internal async Task OpenDatabase(string path, string? restoreTo = null)
    {
        try
        {
            Store Open(bool upgrade)
            {
                if (restoreTo == null) return upgrade ? Store.Upgrade(path) : new Store(path);
                Store.RestoreCopy(path, restoreTo, upgrade);
                return new Store(restoreTo);
            }
            Store store;
            try { store = Open(false); }
            catch (FileVersionException error)
            {
                if (!await ConfirmUpgrade(path, error, restoreTo != null)) return;
                store = Open(true);
            }
            vm.Open(store);
            Build();
        }
        catch (Exception ex) { Error(this, ex); }
    }

    async void FileAction(string key)
    {
        try
        {
            if (key == "Reveal")
            {
                var pathToFile = Path.GetFullPath(vm.Data.Path);
                var launch = OperatingSystem.IsMacOS()
                    ? new ProcessStartInfo("/usr/bin/open") { ArgumentList = { "-R", pathToFile } }
                    : OperatingSystem.IsWindows()
                        ? new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{pathToFile}\"" }
                        : new ProcessStartInfo("xdg-open") { ArgumentList = { Path.GetDirectoryName(pathToFile)! } };
                using var process = Process.Start(launch);
                return;
            }
            if (key == "ReadExcel") { await ImportExcel(); return; }
            var exporting = key is "Excel" or "Export";
            var subnet = vm.Current;
            var database = vm.IsOpen ? vm.Data.Path : "";
            if (exporting && subnet == null) return;
            var ext = key switch { "Excel" => "xlsx", "Import" or "Export" => "csv", _ => "subnetly" };
            var type = new FilePickerFileType(ext) { Patterns = [$"*.{ext}"] };
            string? source = null;
            if (key is "Open" or "Import" or "Restore")
            {
                var pick = await StorageProvider.OpenFilePickerAsync(new() { Title = T(key), FileTypeFilter = [type] });
                source = pick.FirstOrDefault()?.TryGetLocalPath();
                if (source == null) return;
                if (key == "Open") { await OpenDatabase(source); return; }
                if (key == "Import")
                {
                    using var reader = File.OpenText(source);
                    vm.Data.Change(() => vm.Data.Import(vm.Current!, Csv.Read(reader), preserveDetails: true));
                    Build();
                    return;
                }
            }
            string titleKey = "Cidr";
            if (key == "Excel")
            {
                var keys = AddressExport.TitleKeys.Concat(vm.Data.Parameters().Select(f => "@" + f.Name)).ToArray();
                var choice = new ComboBox { ItemsSource = keys.Select(k => k.StartsWith('@') ? k[1..] : T(k)).ToArray(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
                var body = Stack(Label(T("SheetTitle")), choice, Label(T("SheetHint")));
                var prompt = Dialog("Excel", body, 480);
                body.Children.Add(Row(Btn("Cancel", () => prompt.Close(false)), Btn("Save", () => prompt.Close(true), true)));
                if (!await prompt.ShowDialog<bool>(this)) return;
                titleKey = keys[choice.SelectedIndex];
            }
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = T(key),
                DefaultExtension = ext,
                FileTypeChoices = [type],
                SuggestedFileName = key == "Excel" ? Path.GetFileNameWithoutExtension(database) + ".xlsx" : exporting ? $"Subnetly-{subnet!.Net.ToString().Replace('/', '-')}.{ext}" : null
            });
            var path = file?.TryGetLocalPath();
            if (path == null) return;
            switch (key)
            {
                case "New": vm.Open(new Store(path, true)); Build(); break;
                case "Backup": vm.Data.Backup(path); break;
                case "Restore":
                    await OpenDatabase(source!, path); break;
                case "Excel":
                case "Export":
                    await Task.Run(() =>
                    {
                        using var sourceDb = new Store(database);
                        AddressExport.Save(path, sourceDb, key == "Excel" ? null : subnet, titleKey);
                    });
                    break;
            }
        }
        catch (Exception ex) { Error(this, ex); }
    }
}
