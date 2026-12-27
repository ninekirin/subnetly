using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static Subnetly.Texts;

namespace Subnetly;

public partial class MainWindow
{
    MenuItem? autoSaveItem;
    Button? fileMenu;
    Button? editorSave;
    Func<bool>? editorChanged;
    bool closingApproved, confirmingExit, saving;
    internal Func<Task<string?>> ChooseDocumentPath { get; set; }

    string DocumentName => vm.IsUntitled ? T("Untitled") : Path.GetFileName(vm.Data.Path);
    bool DraftChanged => inspector.Content != null && editorChanged?.Invoke() == true;
    bool Unsaved => vm.IsOpen && !vm.Options.AutoSave && (vm.IsDirty || DraftChanged || activeSelection?.CellChanged == true);

    void UpdateTitle()
    {
        Title = vm.IsOpen ? DocumentName + (Unsaved ? " *" : "") : "Subnetly";
    }

    TextBlock CreateAutoSaveStatus()
    {
        autoSaveStatus = Label("");
        autoSaveStatus.Opacity = .8;
        RefreshAutoSaveStatus();
        return autoSaveStatus;
    }

    void RefreshAutoSaveStatus()
    {
        var visible = vm.IsOpen && !vm.IsUntitled && vm.Options.AutoSave;
        autoSaveStatus.IsVisible = visible;
        autoSaveStatus.Text = visible ? string.Format(T("AutoSaveStatus"), DocumentName) : "";
        ToolTip.SetTip(autoSaveStatus, visible ? vm.Data.Path : null);
        statusBar.IsVisible = vm.Current != null || visible;
    }

    void RefreshFileCommands()
    {
        UpdateTitle();
        RefreshAutoSaveStatus();
        if (fileMenu != null) ToolTip.SetTip(fileMenu, vm.IsOpen && !vm.IsUntitled ? vm.Data.Path : null);
        if (autoSaveItem != null) autoSaveItem.IsChecked = vm.Options.AutoSave;
        if (editorSave != null) editorSave.Content = T(vm.Options.AutoSave ? "Save" : "Apply");
        RefreshRecentMenus();
        RefreshNativeCommands();
    }

    async Task<string?> PickDocumentPath()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = T("SaveAs"),
            DefaultExtension = "subnetly",
            SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName),
            FileTypeChoices = [new FilePickerFileType("Subnetly") { Patterns = ["*.subnetly"] }]
        });
        if (file?.TryGetLocalPath() is not { } path) return null;
        var destination = WorkbookImport.Destination(path);
        if (File.Exists(destination) && destination != path)
        {
            var body = Stack(Label(T("ReplaceAsk")), Label(Path.GetFileName(destination)));
            var prompt = Dialog("SaveAs", body);
            body.Children.Add(Row(Btn("Cancel", () => prompt.Close(false)), Btn("Replace", () => prompt.Close(true), true)));
            if (!await prompt.ShowDialog<bool>(this)) return null;
        }
        return destination;
    }

    bool CommitEditors()
    {
        if (activeSelection?.CommitCell() == false) return false;
        return !DraftChanged || saveEditor?.Invoke() == true;
    }

    async Task<bool> SaveFile(bool saveAs = false)
    {
        if (saving || !vm.IsOpen) return false;
        saving = true;
        try
        {
            if (!CommitEditors()) return false;
            string? destination = null;
            if (saveAs || vm.IsUntitled)
            {
                destination = await ChooseDocumentPath();
                if (destination == null) return false;
            }
            vm.SaveDocument(destination);
            RefreshFileCommands();
            return true;
        }
        catch (Exception ex)
        {
            Error(this, ex, ex is FileChangedException ? "FileChanged" : "SaveFailed");
            return false;
        }
        finally { saving = false; }
    }

    async Task ToggleAutoSave()
    {
        try
        {
            var enable = !vm.Options.AutoSave;
            if (enable && vm.IsOpen && !await SaveFile()) return;
            vm.SetAutoSave(enable);
        }
        catch (Exception ex) { Error(this, ex, "SaveFailed"); }
        finally { RefreshFileCommands(); }
    }

    enum SaveChoice { Cancel, Save, Discard }

    async Task<bool> CanLeaveDocument(Window? owner = null)
    {
        if (saving) return false;
        if (!vm.IsOpen) return true;
        if (vm.Options.AutoSave) return CommitEditors();
        if (!Unsaved) return true;
        var question = new TextBlock { Text = string.Format(T("SaveChanges"), DocumentName), TextWrapping = TextWrapping.Wrap };
        var body = Stack(question);
        var prompt = Dialog("SubnetlyTitle", body, 440);
        var save = Btn("Save", () => prompt.Close(SaveChoice.Save), true);
        save.IsDefault = true;
        body.Children.Add(Row(save, Btn("Discard", () => prompt.Close(SaveChoice.Discard)),
            Btn("Cancel", () => prompt.Close(SaveChoice.Cancel))));
        var choice = await prompt.ShowDialog<SaveChoice>(owner ?? this);
        return choice == SaveChoice.Discard || choice == SaveChoice.Save && await SaveFile();
    }

    // macOS Quit and the window close button can initiate the same shutdown.
    // Cancel the first request while the modal dialog is open, then resume once.
    internal bool DeferExit(Action resume)
    {
        if (closingApproved || !vm.IsOpen) return false;
        if (confirmingExit || saving || !IsEnabled) return true;
        if (vm.Options.AutoSave) return !CommitEditors();
        if (!Unsaved) return false;
        confirmingExit = true;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (!await CanLeaveDocument()) return;
                closingApproved = true;
                resume();
            }
            finally { confirmingExit = closingApproved = false; }
        });
        return true;
    }
}
