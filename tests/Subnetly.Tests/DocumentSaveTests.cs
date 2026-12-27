using System.Text.Json;

namespace Subnetly.Tests;

public partial class DocumentSaveTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory();
    string FileName => Path.Combine(dir.FullName, "original.subnetly");
    string CopyName => Path.Combine(dir.FullName, "saved.subnetly");
    static Subnet Office => new(0, "A", "Office", new("10.0.0.0/24"));
    public void Dispose() => dir.Delete(true);

    [Fact]
    public void ManualModeIsolatesEditsAndTracksTheSavedPointAcrossBranches()
    {
        using var vm = new Workspace(new Store(FileName, true));
        var db = vm.Data;
        db.Change(() => db.Save(Office));
        Assert.True(vm.Options.AutoSave);
        vm.SetAutoSave(false);
        var subnet = db.Subnets().Single();
        var original = File.ReadAllBytes(FileName);
        db.Change(() => db.Save(subnet, new Entry(subnet.Net.First, State.Assigned, "first")));
        Assert.True(vm.IsDirty);
        Assert.Equal(original, File.ReadAllBytes(FileName));
        using (var export = db.ExportSnapshot()) Assert.Equal("first", export.Entries(subnet).Single().Host);
        vm.SaveDocument();
        Assert.False(vm.IsDirty);
        db.Step(false);
        Assert.True(vm.IsDirty);
        db.Step(true);
        Assert.False(vm.IsDirty);
        db.Step(false);
        db.Change(() => db.Save(subnet, new Entry(subnet.Net.First, State.Assigned, "second")));
        Assert.True(vm.IsDirty);
        vm.CloseFile();
        using var disk = new Store(FileName);
        Assert.Equal("first", disk.Entries(subnet).Single().Host);
    }

    [Fact]
    public void UntitledSaveAndReenableKeepTheSameHistoryAndRememberOnlyRealPaths()
    {
        using var vm = new Workspace(new Store(FileName, true));
        vm.SetAutoSave(false);
        vm.Open(Store.Untitled());
        Assert.True(vm.IsUntitled);
        var db = vm.Data;
        db.Change(() => db.Save(Office));
        Assert.True(vm.IsDirty);
        db.Step(false);
        Assert.False(vm.IsDirty);
        db.Step(true);
        Assert.True(vm.IsDirty);
        Assert.Equal([FileName], vm.Options.RecentFiles!);
        Assert.False(File.Exists(CopyName));
        vm.SaveDocument(CopyName);
        Assert.Equal(CopyName, vm.Options.FileName);
        Assert.False(vm.IsDirty);
        db.Step(false);
        Assert.True(vm.IsDirty);
        using (var saved = new Store(CopyName)) Assert.Single(saved.Subnets());
        vm.SetAutoSave(true);
        Assert.False(vm.IsDirty);
        using var reopened = new Store(CopyName);
        Assert.Empty(reopened.Subnets());
        db.Step(true);
        Assert.Single(reopened.Subnets());
        Assert.True(JsonSerializer.Deserialize<Preferences>("{}")!.AutoSave);
        Assert.False(JsonSerializer.Deserialize<Preferences>(JsonSerializer.Serialize(vm.Options with { AutoSave = false }))!.AutoSave);
    }

    [Fact]
    public void SaveConflictPreservesManualChangesAndAllowsSaveAs()
    {
        using var vm = new Workspace(new Store(FileName, true));
        vm.SetAutoSave(false);
        vm.Data.Change(() => vm.Data.Save(Office));
        using var writer = new Store(FileName);
        writer.Save(Office with { Name = "Other" });
        Assert.Throws<FileChangedException>(() => vm.SaveDocument());
        Assert.True(vm.IsDirty);
        vm.SaveDocument(CopyName);
        Assert.False(vm.IsDirty);
        Assert.Equal("Other", writer.Subnets().Single().Name);
        using var copy = new Store(CopyName);
        Assert.Equal("Office", copy.Subnets().Single().Name);
        vm.Data.View.HideAvailable = true;
        vm.Data.SaveView();
        Assert.True(vm.IsDirty);
        vm.SaveDocument();
        using var settings = new Store(CopyName);
        Assert.True(settings.View.HideAvailable);
    }
}
