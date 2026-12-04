using System.Text.Json;

namespace DeejControl.Services;

/// <summary>One downloadable file of a GitHub release.</summary>
public sealed record GitHubAsset(string Name, string ApiUrl, long Size, string? Digest);

/// <summary>The fields of a GitHub release the updater reads (GET .../releases/latest).</summary>
public sealed record GitHubRelease(string TagName, bool Draft, bool Prerelease, IReadOnlyList<GitHubAsset> Assets)
{
    public static GitHubRelease Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var assets = new List<GitHubAsset>();
        if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in arr.EnumerateArray())
            {
                assets.Add(new GitHubAsset(
                    Str(a, "name") ?? "",
                    Str(a, "url") ?? "",
                    a.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0,
                    Str(a, "digest")));
            }
        }
        return new GitHubRelease(Str(root, "tag_name") ?? "", Bool(root, "draft"), Bool(root, "prerelease"), assets);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

/// <summary>An update to install: the archive for this platform and its expected checksum.</summary>
public sealed record AvailableUpdate(Version Version, string AssetName, string AssetApiUrl, long Size, string? Sha256);

/// <summary>
/// Pure decision logic of the auto-updater (no network, no disk): is the latest release newer
/// than the running build, and which archive is ours. Release archives are named
/// <c>DeejControl-&lt;rid&gt;.tar.gz</c> (Linux) or <c>DeejControl-&lt;rid&gt;.zip</c> (Windows);
/// tags are <c>v&lt;major&gt;.&lt;minor&gt;.&lt;build&gt;</c> (see .github/workflows/release.yml).
/// </summary>
public static class UpdatePlanner
{
    public static string AssetNameFor(string rid) =>
        rid.StartsWith("win", StringComparison.OrdinalIgnoreCase) ? $"DeejControl-{rid}.zip" : $"DeejControl-{rid}.tar.gz";

    public static AvailableUpdate? FindUpdate(GitHubRelease release, Version current, string rid)
    {
        if (release.Draft || release.Prerelease) return null;
        var version = ParseVersion(release.TagName);
        if (version == null || version <= current) return null;

        var wanted = AssetNameFor(rid);
        var asset = release.Assets.FirstOrDefault(a => string.Equals(a.Name, wanted, StringComparison.OrdinalIgnoreCase));
        if (asset == null || string.IsNullOrEmpty(asset.ApiUrl)) return null;

        string? sha = null;
        if (asset.Digest != null && asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            sha = asset.Digest["sha256:".Length..];

        return new AvailableUpdate(version, asset.Name, asset.ApiUrl, asset.Size, sha);
    }

    /// <summary>"v1.0.42", "1.0.42" or "1.0.42+commit" → 1.0.42 ; anything else → null.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var cut = s.IndexOfAny(['+', '-']);
        if (cut >= 0) s = s[..cut];
        if (!Version.TryParse(s, out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
    }
}
