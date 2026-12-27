using Microsoft.Data.Sqlite;

namespace Subnetly;

public sealed partial class Store
{
    sealed record Checkpoint(SqliteConnection Database, long Id) : IDisposable
    {
        public void Dispose() => Database.Dispose();
    }

    readonly List<Checkpoint> undo = [], redo = [];
    long nextId, currentId, savedId;
    long revision;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    void ClearHistory()
    {
        foreach (var copy in undo.Concat(redo)) copy.Dispose();
        undo.Clear();
        redo.Clear();
    }

    private SqliteConnection Snapshot()
    {
        var copy = Connection("");
        try { copy.Open(); db.BackupDatabase(copy); return copy; }
        catch { copy.Dispose(); throw; }
    }

    private void CheckRevision()
    {
        var version = Scalar("PRAGMA data_version");
        if (version != revision) ClearHistory();
        revision = version;
    }

    public void Change(Action action)
    {
        CheckRevision();
        var before = new Checkpoint(Snapshot(), currentId);
        try { action(); }
        catch { before.Dispose(); throw; }
        foreach (var copy in redo) copy.Dispose();
        redo.Clear();
        undo.Add(before);
        currentId = ++nextId;
        Changed?.Invoke();
        int limit = (int)Math.Clamp(32 * 1024 * 1024 / Math.Max(1, Scalar("PRAGMA page_size") * Scalar("PRAGMA page_count")), 1, 20);
        while (undo.Count > limit) { undo[0].Dispose(); undo.RemoveAt(0); }
    }

    public void Step(bool forward)
    {
        CheckRevision();
        var source = forward ? redo : undo;
        if (source.Count == 0) return;
        var current = new Checkpoint(Snapshot(), currentId);
        try { source[^1].Database.BackupDatabase(db); }
        catch { current.Dispose(); throw; }
        currentId = source[^1].Id;
        source[^1].Dispose();
        source.RemoveAt(source.Count - 1);
        (forward ? undo : redo).Add(current);
        SaveView();
        revision = Scalar("PRAGMA data_version");
    }
}
