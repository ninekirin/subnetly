using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Subnetly;

internal sealed record ReleaseUpdate(Version Version, string Rid, Uri Download, string Digest, long Size)
{
    const string Repository = "ninekirin/subnetly";
    internal const string ReleasePage = $"https://github.com/{Repository}/releases/latest";
    internal static readonly Version Current = Version.Parse(typeof(App).Assembly.GetName().Version!.ToString(3));
    static HttpClient Connect(bool useSystemProxy) => new(new HttpClientHandler { UseProxy = useSystemProxy })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    internal static ReleaseUpdate? Parse(JsonElement release, string rid, Version current)
    {
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var tag = release.GetProperty("tag_name").GetString()!;
        var number = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(number, out var version) || version.Build < 0 || version.Revision >= 0 ||
            version.ToString() != number || version <= current) return null;
        var fileName = $"Subnetly-{version}-{rid}.zip";
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != fileName) continue;
            var url = $"https://github.com/{Repository}/releases/download/{tag}/{fileName}";
            var hash = asset.GetProperty("digest").GetString();
            var size = asset.GetProperty("size").GetInt64();
            if (asset.GetProperty("browser_download_url").GetString() != url ||
                hash is not { Length: 71 } || !hash.StartsWith("sha256:", StringComparison.Ordinal) ||
                !hash[7..].All(char.IsAsciiHexDigit) || size is <= 0 or > 536870912)
                throw new InvalidDataException();
            return new(version, rid, new Uri(url), hash[7..], size);
        }
        throw new InvalidDataException();
    }

    internal static Task<ReleaseUpdate?> Latest(bool useSystemProxy, CancellationToken token) =>
        Task.Run(async () =>
    {
        using var client = Connect(useSystemProxy);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd($"Subnetly/{Current}");
        using var response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        var os = OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsWindows() ? "win" : "linux";
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return Parse(json.RootElement, $"{os}-{arch}", Current);
    }, token);

    internal async Task<string> Install(string folder, bool useSystemProxy, CancellationToken token)
    {
        var stage = Directory.CreateDirectory(Path.Combine(folder, $".subnetly-{Guid.NewGuid():N}"));
        try
        {
            var archive = Path.Combine(stage.FullName, "update.zip");
            using var client = Connect(useSystemProxy);
            using var response = await client.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = File.Create(archive))
                await CopyVerified(input, output, token);

            var target = Path.Combine(folder, $"Subnetly-{Version}-{Rid}");
            var extracted = Path.Combine(stage.FullName, "package");
            var mac = Rid.StartsWith("osx-", StringComparison.Ordinal);
            var entry = mac ? "Subnetly.app" : OperatingSystem.IsWindows() ? "Subnetly.exe" : "Subnetly";
            await Task.Run(() =>
            {
                if (mac)
                {
                    // Managed assemblies in Contents/MacOS carry signatures in extended attributes.
                    RunTool("/usr/bin/ditto", "-x", "-k", archive, extracted);
                    RunTool("/usr/bin/codesign", "--verify", "--deep", "--strict", Path.Combine(extracted, entry));
                }
                else ZipFile.ExtractToDirectory(archive, extracted);
                var bin = mac ? Path.Combine(extracted, entry, "Contents", "MacOS") : extracted;
                var assembly = AssemblyName.GetAssemblyName(Path.Combine(bin, "Subnetly.dll"));
                if (assembly.Name != "Subnetly" || assembly.Version?.ToString(3) != Version.ToString() ||
                    !File.Exists(Path.Combine(bin, OperatingSystem.IsWindows() ? "Subnetly.exe" : "Subnetly")))
                    throw new InvalidDataException();
                if (!OperatingSystem.IsWindows())
                {
                    var exe = Path.Combine(bin, "Subnetly");
                    File.SetUnixFileMode(exe, File.GetUnixFileMode(exe) | UnixFileMode.UserExecute);
                }
                token.ThrowIfCancellationRequested();
                Directory.Move(extracted, target);
            }, token);
            return Path.Combine(target, entry);
        }
        finally { stage.Delete(true); }
    }

    static void RunTool(string path, params string[] arguments)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = false };
        foreach (var arg in arguments) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidDataException();
    }

    internal async Task CopyVerified(Stream input, Stream output, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long count = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            count += read;
            if (count > Size) throw new InvalidDataException();
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token);
        }
        if (count != Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
}
