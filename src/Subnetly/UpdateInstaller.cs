using System.Diagnostics;

namespace Subnetly;

internal static class UpdateInstaller
{
    const string Prefix = ".subnetly-update-";
    const string Cleanup = "SUBNETLY_FINISHED_UPDATE";
    static string Executable => OperatingSystem.IsWindows() ? "Subnetly.exe" : "Subnetly";

    internal static DirectoryInfo CreateStage()
    {
        var bin = new DirectoryInfo(AppContext.BaseDirectory);
        if (!File.Exists(Path.Combine(bin.FullName, OperatingSystem.IsWindows() ? "coreclr.dll" :
                OperatingSystem.IsMacOS() ? "libcoreclr.dylib" : "libcoreclr.so")) ||
            !string.Equals(Environment.ProcessPath, Path.Combine(bin.FullName, Executable),
                OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        var root = OperatingSystem.IsMacOS() ? Bundle(bin).Parent! : bin;
        return root.CreateSubdirectory(Prefix + Guid.NewGuid().ToString("N"));
    }

    static DirectoryInfo Bundle(DirectoryInfo bin)
    {
        if (bin.Name != "MacOS" || bin.Parent?.Name != "Contents" ||
            bin.Parent.Parent is not { } app || !app.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            || app.FullName.Contains("/AppTranslocation/", StringComparison.Ordinal)) throw new IOException();
        return app;
    }

    internal static async Task Start(DirectoryInfo stage, CancellationToken token)
    {
        var package = Path.Combine(stage.FullName, "package");
        token.ThrowIfCancellationRequested();
        if (OperatingSystem.IsMacOS())
        {
            var app = Bundle(new DirectoryInfo(AppContext.BaseDirectory));
            SwapBundle(app.FullName, Path.Combine(package, "Subnetly.app"), () =>
            {
                using var launch = Process.Start(new ProcessStartInfo("/usr/bin/open")
                { ArgumentList = { "-n", app.FullName } }) ?? throw new IOException();
                launch.WaitForExit();
                if (launch.ExitCode != 0) throw new IOException();
            });
            Discard(stage);
            return;
        }

        // The verified new executable runs outside the installation until the old runtime releases its files.
        using var helper = Process.Start(new ProcessStartInfo(Path.Combine(package, Executable))
        {
            WorkingDirectory = package,
            ArgumentList = { "--apply-update", Environment.ProcessId.ToString() }
        }) ?? throw new IOException();
        var ready = Path.Combine(stage.FullName, "ready");
        for (var i = 0; i < 200 && !helper.HasExited; i++)
        {
            if (File.Exists(ready))
            {
                token.ThrowIfCancellationRequested();
                File.WriteAllText(Path.Combine(stage.FullName, "commit"), "");
                return;
            }
            await Task.Delay(100, token);
        }
        throw new IOException();
    }

    internal static void SwapBundle(string target, string source, Action launch)
    {
        if (Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories)
            .Any(path => Path.GetFileName(path).Contains(".subnetly", StringComparison.OrdinalIgnoreCase))) throw new IOException();
        var previous = target + "." + Guid.NewGuid().ToString("N") + ".old";
        Directory.Move(target, previous);
        try
        {
            Directory.Move(source, target);
            try { launch(); }
            catch { Directory.Move(target, source); throw; }
        }
        catch { Directory.Move(previous, target); throw; }
        Discard(new DirectoryInfo(previous));
    }

    internal static void ReplaceFiles(string package, string target, string previous, Action launch)
    {
        Directory.CreateDirectory(previous);
        var changed = new Stack<(string Path, string? Old)>();
        try
        {
            // Only replace files shipped in the archive. Never replace the containing directory.
            if (Directory.EnumerateDirectories(package).Any()) throw new InvalidDataException();
            foreach (var file in Directory.EnumerateFiles(package))
            {
                var name = Path.GetFileName(file);
                if (name.Contains(".subnetly", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                var path = Path.Combine(target, name);
                if (Directory.Exists(path)) throw new IOException();
                string? old = null;
                if (File.Exists(path))
                {
                    old = Path.Combine(previous, name);
                    File.Move(path, old);
                }
                changed.Push((path, old));
                File.Copy(file, path);
            }
            launch();
        }
        catch
        {
            foreach (var (path, old) in changed)
            {
                if (old == null) File.Delete(path);
                else File.Move(old, path, true);
            }
            throw;
        }
    }

    static bool IsStage(string name) => name.StartsWith(Prefix, StringComparison.Ordinal)
        && Guid.TryParseExact(name[Prefix.Length..], "N", out _);

    internal static void Apply(int parentId)
    {
        var package = new DirectoryInfo(AppContext.BaseDirectory);
        if (package.Name != "package" || package.Parent is not { } stage || !IsStage(stage.Name)) return;
        var root = stage.Parent!.FullName;
        var exe = Path.Combine(root, Executable);
        using var parent = Process.GetProcessById(parentId);
        if (!string.Equals(parent.MainModule?.FileName, exe, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return;
        File.WriteAllText(Path.Combine(stage.FullName, "ready"), "");
        if (!parent.WaitForExit(60000) || !File.Exists(Path.Combine(stage.FullName, "commit"))) return;
        void Launch(bool failed)
        {
            var start = new ProcessStartInfo(exe) { WorkingDirectory = root };
            start.Environment[Cleanup] = stage.Name;
            if (failed) start.ArgumentList.Add("--update-failed");
            using var app = Process.Start(start) ?? throw new IOException();
        }
        try { ReplaceFiles(package.FullName, root, Path.Combine(stage.FullName, "previous"), () => Launch(false)); }
        catch
        {
            // Leave any unrestored originals in place for manual recovery.
            if (!Directory.EnumerateFiles(Path.Combine(stage.FullName, "previous")).Any()) Launch(true);
            else Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = root, ArgumentList = { "--update-failed" } });
        }
    }

    internal static void CleanupStage()
    {
        var name = Environment.GetEnvironmentVariable(Cleanup);
        if (name == null || !IsStage(name)) return;
        Environment.SetEnvironmentVariable(Cleanup, null);
        var stage = new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, name));
        if (!File.Exists(Path.Combine(stage.FullName, "commit")) || stage.LinkTarget != null) return;
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 20; i++)
            {
                await Task.Delay(500);
                Discard(stage);
                if (!Directory.Exists(stage.FullName)) break;
            }
        });
    }

    internal static void Discard(DirectoryInfo directory)
    {
        try { directory.Delete(true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
