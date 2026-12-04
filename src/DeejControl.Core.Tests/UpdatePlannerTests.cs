using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class UpdatePlannerTests
{
    // Shape of GET /repos/{owner}/{repo}/releases/latest (trimmed to the fields we read).
    private const string LatestJson = """
        {
          "tag_name": "v1.0.42",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "id": 101,
              "name": "DeejControl-linux-x64.tar.gz",
              "url": "https://api.github.com/repos/o/r/releases/assets/101",
              "size": 1000,
              "digest": "sha256:aaaa"
            },
            {
              "id": 102,
              "name": "DeejControl-win-x64.zip",
              "url": "https://api.github.com/repos/o/r/releases/assets/102",
              "size": 2000,
              "digest": null
            }
          ]
        }
        """;

    [Fact]
    public void FindUpdate_NewerReleaseOnLinux_PicksTheLinuxArchive()
    {
        var release = GitHubRelease.Parse(LatestJson);

        var update = UpdatePlanner.FindUpdate(release, new Version(1, 0, 41), "linux-x64");

        Assert.NotNull(update);
        Assert.Equal(new Version(1, 0, 42), update!.Version);
        Assert.Equal("DeejControl-linux-x64.tar.gz", update.AssetName);
        Assert.Equal("https://api.github.com/repos/o/r/releases/assets/101", update.AssetApiUrl);
        Assert.Equal("aaaa", update.Sha256);
    }

    [Fact]
    public void FindUpdate_NewerReleaseOnWindows_PicksTheZipWithoutDigest()
    {
        var release = GitHubRelease.Parse(LatestJson);

        var update = UpdatePlanner.FindUpdate(release, new Version(1, 0, 3), "win-x64");

        Assert.Equal("DeejControl-win-x64.zip", update!.AssetName);
        Assert.Null(update.Sha256);
    }

    [Fact]
    public void FindUpdate_SameVersion_ReturnsNull()
    {
        var release = GitHubRelease.Parse(LatestJson);

        Assert.Null(UpdatePlanner.FindUpdate(release, new Version(1, 0, 42), "linux-x64"));
    }

    [Fact]
    public void FindUpdate_LocalBuildAheadOfRelease_ReturnsNull()
    {
        // A build from a branch ahead of main has a higher commit count: never "downgrade" it.
        var release = GitHubRelease.Parse(LatestJson);

        Assert.Null(UpdatePlanner.FindUpdate(release, new Version(1, 0, 50), "linux-x64"));
    }

    [Fact]
    public void FindUpdate_NoAssetForThisPlatform_ReturnsNull()
    {
        var release = GitHubRelease.Parse(LatestJson);

        Assert.Null(UpdatePlanner.FindUpdate(release, new Version(1, 0, 0), "osx-arm64"));
    }

    [Theory]
    [InlineData("""{"tag_name":"nightly","assets":[]}""")]
    [InlineData("""{"tag_name":"v1.0.99","draft":true,"assets":[]}""")]
    [InlineData("""{"tag_name":"v1.0.99","prerelease":true,"assets":[]}""")]
    public void FindUpdate_UnusableRelease_ReturnsNull(string json)
    {
        var release = GitHubRelease.Parse(json);

        Assert.Null(UpdatePlanner.FindUpdate(release, new Version(1, 0, 0), "linux-x64"));
    }

    [Theory]
    [InlineData("1.0.42", 1, 0, 42)]
    [InlineData("1.0.42+9b34adf", 1, 0, 42)]   // InformationalVersion carries the commit
    [InlineData("v1.0.42", 1, 0, 42)]
    public void ParseVersion_AcceptsTagsAndInformationalVersions(string text, int major, int minor, int build)
    {
        Assert.Equal(new Version(major, minor, build), UpdatePlanner.ParseVersion(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nightly")]
    public void ParseVersion_Garbage_ReturnsNull(string text)
    {
        Assert.Null(UpdatePlanner.ParseVersion(text));
    }
}
