using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static Subnetly.Texts;

namespace Subnetly.Tests;

public partial class DocumentSaveTests
{
    static MenuItem Item(MainWindow window, string key)
    {
        var button = window.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, T("Data")));
        return ((MenuFlyout)button.Flyout!).Items.OfType<MenuItem>().Single(m => Equals(m.Header, T(key)));
    }

    static void Choose(MainWindow window, string key)
    {
        Item(window, key).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    static async Task Respond(MainWindow window, string key)
    {
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(window.OwnedWindows);
        var buttons = dialog.GetLogicalDescendants().OfType<Button>().ToArray();
        Assert.Equal(new[] { T("Save"), T("Discard"), T("Cancel") }, buttons.Select(b => b.Content));
        buttons.Single(b => Equals(b.Content, T(key))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }

    [AvaloniaFact]
    public void AutoSaveAppearsOnlyInTitleAndTracksSaveAsAndClose()
    {
        using var vm = new Workspace(new Store(FileName, true));
        var window = new MainWindow(vm);
        window.Show();
        try
        {
            Assert.Equal($"[{T("AutoSave")}] original.subnetly", window.Title);
            Choose(window, "AutoSave");
            Assert.Equal("original.subnetly", window.Title);
            Choose(window, "AutoSave");
            Assert.Equal($"[{T("AutoSave")}] original.subnetly", window.Title);
            window.ChooseDocumentPath = () => Task.FromResult<string?>(CopyName);
            Choose(window, "SaveAs");
            Assert.Equal($"[{T("AutoSave")}] saved.subnetly", window.Title);
            Choose(window, "CloseFile");
            Assert.Equal("Subnetly", window.Title);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task FailedFirstSaveKeepsTheUntitledDocumentAndCanRetry()
    {
        using var vm = new Workspace(new Store(FileName, true));
        vm.SetAutoSave(false);
        vm.Open(Store.Untitled());
        vm.Data.Change(() => vm.Data.Save(Office));
        var window = new MainWindow(vm);
        window.Show();
        window.ChooseDocumentPath = () => Task.FromResult<string?>(Path.Combine(dir.FullName, "missing", "draft.subnetly"));
        window.Close();
        await Respond(window, "Save");
        Assert.True(window.IsVisible);
        Assert.True(vm.IsDirty);
        Assert.True(vm.IsUntitled);
        var error = Assert.Single(window.OwnedWindows);
        Assert.Contains(error.GetLogicalDescendants().OfType<TextBlock>(), label => label.Text == T("SaveFailed"));
        error.Close();
        Dispatcher.UIThread.RunJobs();
        window.ChooseDocumentPath = () => Task.FromResult<string?>(CopyName);
        Choose(window, "AutoSave");
        Assert.True(vm.Options.AutoSave);
        Assert.True(Item(window, "AutoSave").IsChecked);
        Assert.Equal($"[{T("AutoSave")}] saved.subnetly", window.Title);
        Assert.False(vm.IsDirty);
        using var saved = new Store(CopyName);
        Assert.Single(saved.Subnets());
        window.Close();
    }

    [AvaloniaFact]
    public async Task UntitledCancelAndSaveOnCloseKeepDraftUntilSaveSucceeds()
    {
        using var vm = new Workspace(new Store(FileName, true));
        var window = new MainWindow(vm);
        window.Show();
        Assert.True(Item(window, "AutoSave").IsChecked);
        Choose(window, "AutoSave");
        Assert.False(Item(window, "AutoSave").IsChecked);
        Assert.False(vm.Options.AutoSave);
        Choose(window, "New");
        Assert.True(vm.IsUntitled);
        Assert.Equal(T("Untitled"), window.Title);
        Assert.False(Item(window, OperatingSystem.IsMacOS() ? "Finder" : "Reveal").IsEnabled);
        vm.Data.Change(() => vm.Data.Save(Office));
        Assert.EndsWith("*", window.Title);
        Choose(window, "CloseFile");
        await Respond(window, "Cancel");
        Assert.True(vm.IsDirty);
        window.ChooseDocumentPath = () => Task.FromResult<string?>(null);
        Choose(window, "CloseFile");
        await Respond(window, "Save");
        Assert.True(vm.IsDirty);
        Assert.Single(vm.Data.Subnets());
        Choose(window, "AutoSave");
        Assert.False(vm.Options.AutoSave);
        Assert.False(Item(window, "AutoSave").IsChecked);
        window.ChooseDocumentPath = () => Task.FromResult<string?>(CopyName);
        Choose(window, "CloseFile");
        await Respond(window, "Save");
        Assert.False(vm.IsOpen);
        Assert.Equal("Subnetly", window.Title);
        using var saved = new Store(CopyName);
        Assert.Equal("Office", Assert.Single(saved.Subnets()).Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task SaveShortcutAndUndoUpdateTitleAndDiscardOnExitLeavesFileUntouched()
    {
        using var vm = new Workspace(new Store(FileName, true));
        vm.SetAutoSave(false);
        var window = new MainWindow(vm);
        window.Show();
        vm.Data.Change(() => vm.Data.Save(Office));
        var mod = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        window.KeyPressQwerty(PhysicalKey.S, mod);
        window.KeyReleaseQwerty(PhysicalKey.S, mod);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("original.subnetly", window.Title);
        vm.Data.Step(false);
        Assert.EndsWith("*", window.Title);
        vm.Data.Step(true);
        Assert.Equal("original.subnetly", window.Title);
        vm.Data.Step(false);
        window.Close();
        await Respond(window, "Cancel");
        Assert.True(window.IsVisible);
        Assert.Empty(vm.Data.Subnets());
        window.Close();
        await Respond(window, "Discard");
        Assert.False(window.IsVisible);
        using var saved = new Store(FileName);
        Assert.Single(saved.Subnets());
    }

    [AvaloniaFact]
    public async Task OpenAnotherFileCanBeCancelledOrDiscarded()
    {
        using var vm = new Workspace(new Store(FileName, true));
        vm.Data.Save(Office);
        vm.Select(vm.Data.Subnets().Single());
        vm.SetAutoSave(false);
        var window = new MainWindow(vm);
        window.Show();
        using (var other = new Store(CopyName, true)) other.Save(Office with { Name = "Other" });
        var subnet = vm.Current!;
        vm.Data.Change(() => vm.Data.Save(subnet with { Name = "Draft" }));
        var pending = window.OpenDatabase(CopyName);
        await Respond(window, "Cancel");
        await pending;
        Assert.Equal("Draft", vm.Data.Subnets().Single().Name);
        pending = window.OpenRecent(CopyName);
        await Respond(window, "Discard");
        await pending;
        Assert.Equal("Other", vm.Current!.Name);
        Assert.False(vm.IsDirty);
        using var original = new Store(FileName);
        Assert.Equal("Office", original.Subnets().Single().Name);
        window.Close();
    }
}

public partial class TableEditingTests
{
    [AvaloniaFact]
    public async Task ManualSaveIncludesTheActiveCellAndMarksDraftAndUndo()
    {
        using var sheet = new Sheet();
        var vm = (Workspace)sheet.Window.DataContext!;
        vm.SetAutoSave(false);
        sheet.Click(2, 2);
        sheet.Press(PhysicalKey.F2);
        var editor = Assert.Single(sheet.Table.GetVisualDescendants().OfType<TextBox>());
        editor.Text = "EV-003";
        Sheet.Flush();
        Assert.EndsWith("*", sheet.Window.Title);
        sheet.Press(PhysicalKey.Escape);
        Assert.False(vm.IsDirty);
        Assert.DoesNotContain("*", sheet.Window.Title);
        sheet.Press(PhysicalKey.F2);
        Assert.Single(sheet.Table.GetVisualDescendants().OfType<TextBox>()).Text = "EV-004";
        sheet.Press(PhysicalKey.S, Modifier);
        Assert.False(vm.IsDirty);
        Assert.DoesNotContain("*", sheet.Window.Title);
        using var disk = new Store(vm.Data.Path);
        Assert.Equal("EV-004", disk.Entries(sheet.Subnet).Single().Host);
        sheet.Press(PhysicalKey.Z, Modifier);
        Assert.EndsWith("*", sheet.Window.Title);
        Assert.Equal("EV-004", disk.Entries(sheet.Subnet).Single().Host);
        sheet.Press(PhysicalKey.W, Modifier);
        var dialog = Assert.Single(sheet.Window.OwnedWindows);
        dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, T("Discard")))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Assert.False(vm.IsOpen);
    }

    [AvaloniaFact]
    public void ManualSaveIncludesInspectorDraftAndKeepsTheFileOpen()
    {
        using var sheet = new Sheet();
        var vm = (Workspace)sheet.Window.DataContext!;
        vm.SetAutoSave(false);
        sheet.Click(2, 2);
        sheet.Click(2, 2);
        var box = sheet.Window.GetLogicalDescendants().OfType<TextBox>().Single(b => b.Text == "EV-02");
        box.Text = "EV-05";
        Sheet.Flush();
        Assert.EndsWith("*", sheet.Window.Title);
        sheet.Press(PhysicalKey.S, Modifier);
        using var disk = new Store(vm.Data.Path);
        Assert.Equal("EV-05", disk.Entries(sheet.Subnet).Single().Host);
        Assert.DoesNotContain("*", sheet.Window.Title);
    }
}
