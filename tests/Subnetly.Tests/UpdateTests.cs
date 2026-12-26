using System.Text.Json;
using System.Security.Cryptography;

namespace Subnetly.Tests;

public class UpdateTests
{
    static JsonElement Release(string version, bool preview = false, string owner = "ninekirin")
    {
        var file = $"Subnetly-{version}-osx-arm64.zip";
        return JsonSerializer.SerializeToElement(new
        {
            tag_name = $"v{version}",
            prerelease = preview,
            draft = false,
            assets = new[] { new { name = file, size = 3,
                digest = "sha256:" + Convert.ToHexString(SHA256.HashData("abc"u8)),
                browser_download_url = $"https://github.com/{owner}/subnetly/releases/download/v{version}/{file}" } }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PortableUpdatePreservesUnrelatedFilesAndRollsBackOnLaunchError(bool fail)
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var target = temp.CreateSubdirectory("installed").FullName;
            var source = temp.CreateSubdirectory("package").FullName;
            var previous = Path.Combine(temp.FullName, "previous");
            File.WriteAllText(Path.Combine(target, "data.subnetly"), "inventory");
            var program = Path.Combine(target, "Subnetly.dll");
            File.WriteAllText(program, "old");
            File.WriteAllText(Path.Combine(source, "Subnetly.dll"), "new");
            File.WriteAllText(Path.Combine(source, "new.dll"), "extra");
            void Install() => UpdateInstaller.ReplaceFiles(source, target, previous, () =>
            {
                Assert.Equal("new", File.ReadAllText(program));
                if (fail) throw new IOException();
            });
            if (fail) Assert.Throws<IOException>(Install);
            else Install();
            Assert.Equal(fail ? "old" : "new", File.ReadAllText(program));
            Assert.Equal(!fail, File.Exists(Path.Combine(target, "new.dll")));
            Assert.Equal("inventory", File.ReadAllText(Path.Combine(target, "data.subnetly")));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void MacBundleKeepsOriginalPathAndProtectsEmbeddedData()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var target = temp.CreateSubdirectory("My App.app").FullName;
            var source = temp.CreateSubdirectory("Subnetly.app").FullName;
            var program = Path.Combine(target, "program");
            var data = Path.Combine(target, "data.subnetly");
            File.WriteAllText(data, "inventory");
            File.WriteAllText(program, "old");
            File.WriteAllText(Path.Combine(source, "program"), "new");
            Assert.Throws<IOException>(() => UpdateInstaller.SwapBundle(target, source, () => { }));
            Assert.Equal("inventory", File.ReadAllText(data));
            File.Delete(data);
            Assert.Throws<IOException>(() => UpdateInstaller.SwapBundle(target, source, () => throw new IOException()));
            Assert.Equal("old", File.ReadAllText(program));
            UpdateInstaller.SwapBundle(target, source, () => Assert.Equal("new", File.ReadAllText(program)));
            Assert.Single(temp.GetDirectories());
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void OccupiedTargetStopsPortableUpdate()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var target = temp.CreateSubdirectory("installed");
            var source = temp.CreateSubdirectory("package");
            target.CreateSubdirectory("busy.dll");
            File.WriteAllText(Path.Combine(source.FullName, "busy.dll"), "new");
            var launched = false;
            Assert.ThrowsAny<IOException>(() => UpdateInstaller.ReplaceFiles(source.FullName, target.FullName,
                Path.Combine(temp.FullName, "previous"), () => launched = true));
            Assert.False(launched);
        }
        finally { temp.Delete(true); }
    }

    [Theory]
    [InlineData("0.9.0", "0.10.0", true)]
    [InlineData("0.10.0", "0.10.1", true)]
    [InlineData("0.10.1", "0.11.0", true)]
    [InlineData("0.10.0", "0.9.0", false)]
    [InlineData("0.10.1", "0.10.1", false)]
    public void StableNumericVersions(string current, string next, bool newer) =>
        Assert.Equal(newer, ReleaseUpdate.Parse(Release(next), "osx-arm64", Version.Parse(current)) != null);

    [Fact]
    public async Task ValidateOriginPlatformAndDownload()
    {
        var current = new Version(0, 9, 0);
        Assert.Null(ReleaseUpdate.Parse(Release("0.10.0", true), "osx-arm64", current));
        Assert.Throws<InvalidDataException>(() => ReleaseUpdate.Parse(Release("0.10.0"), "win-arm64", current));
        Assert.Throws<InvalidDataException>(() => ReleaseUpdate.Parse(Release("0.10.0", owner: "other"), "osx-arm64", current));
        var update = ReleaseUpdate.Parse(Release("0.10.0"), "osx-arm64", current)!;
        await update.CopyVerified(new MemoryStream("abc"u8.ToArray()), Stream.Null, default);
        foreach (var text in new[] { "ab", "xyz", "abcd" })
            await Assert.ThrowsAsync<InvalidDataException>(() => update.CopyVerified(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)), Stream.Null, default));
    }
}
