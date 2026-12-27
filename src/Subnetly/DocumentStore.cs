using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Subnetly;

internal sealed class FileChangedException : IOException;

public sealed partial class Store
{
    // With auto save off, all commands (including undo and imports) use a private
    // SQLite database. The original connection is only a destination for Save.
    SqliteConnection? disk;
    long diskRevision;
    DateTime diskWrite;
    string? savedView;
    bool viewChanged;
    internal event Action? Changed;
    internal bool Manual => disk != null || Path.Length == 0;
    internal bool IsDirty => Manual && (currentId != savedId || viewChanged);

    static long DataVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA data_version";
        return (long)cmd.ExecuteScalar()!;
    }

    void MarkSaved()
    {
        savedId = currentId;
        savedView = JsonSerializer.Serialize(View);
        viewChanged = false;
        if (disk != null)
        {
            diskRevision = DataVersion(disk);
            diskWrite = File.GetLastWriteTimeUtc(Path);
        }
        revision = DataVersion(db);
        Changed?.Invoke();
    }

    internal void SetManual(bool manual)
    {
        if (manual == Manual) return;
        if (manual)
        {
            CheckRevision();
            var working = Snapshot();
            disk = db;
            db = working;
        }
        else
        {
            SaveDocument();
            db.Dispose();
            db = disk!;
            disk = null;
        }
        MarkSaved();
    }

    internal void SaveDocument()
    {
        if (!Manual) return;
        if (disk == null) throw new InvalidOperationException();
        if (!IsDirty) return;
        if (!File.Exists(Path) || File.GetLastWriteTimeUtc(Path) != diskWrite || DataVersion(disk) != diskRevision)
            throw new FileChangedException();
        db.BackupDatabase(disk);
        MarkSaved();
    }

    internal void SaveDocumentAs(string path)
    {
        if (Path.Length != 0 && Preferences.PathComparer.Equals(
                System.IO.Path.GetFullPath(Path), System.IO.Path.GetFullPath(path)))
        {
            SaveDocument();
            return;
        }
        WriteCopy(path);
        var destination = Connection(path);
        try { destination.Open(); }
        catch { destination.Dispose(); throw; }
        if (Manual)
        {
            disk?.Dispose();
            disk = destination;
        }
        else
        {
            db.Dispose();
            db = destination;
        }
        Path = path;
        MarkSaved();
    }

    internal Store ExportSnapshot()
    {
        var copy = Untitled();
        try { CopyTo(copy); return copy; }
        catch { copy.Dispose(); throw; }
    }
}
