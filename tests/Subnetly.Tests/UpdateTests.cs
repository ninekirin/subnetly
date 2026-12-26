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
