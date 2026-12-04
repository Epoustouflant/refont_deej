using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace DeejControl.Services;

/// <summary>
/// Talks to GitHub for the auto-updater: asks for the latest release (conditional request
/// with ETag, so a 304 costs nothing against the API rate limit) and downloads + verifies +
/// extracts our archive into a staging directory. Swapping the install directory and
/// restarting is the app's job (it depends on the OS and on the process lifetime).
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string DefaultRepository = "Epoustouflant/refont_deej";

    private readonly HttpClient _http;
    private readonly string _repo;
    private readonly string? _token;
    private readonly Version _current;
    private readonly string _rid;

    private string? _etag;
    private GitHubRelease? _lastRelease;

    public UpdateService(HttpClient http, string repository, string? token, Version current, string rid)
    {
        _http = http;
        _repo = repository;
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
        _current = current;
        _rid = rid;
    }

    public Version CurrentVersion => _current;

    /// <summary>The last check got a 404: no release yet, or a private repo without (valid) token.</summary>
    public bool LastCheckNotFound { get; private set; }

    /// <summary>The newer release for this platform, or null (none, same version, no release yet).</summary>
    public async Task<AvailableUpdate?> CheckAsync(CancellationToken ct)
    {
        using var req = NewRequest($"https://api.github.com/repos/{_repo}/releases/latest", "application/vnd.github+json");
        if (_etag != null && _lastRelease != null)
            req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(_etag));

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        LastCheckNotFound = resp.StatusCode == HttpStatusCode.NotFound;
        if (resp.StatusCode == HttpStatusCode.NotModified && _lastRelease != null)
            return UpdatePlanner.FindUpdate(_lastRelease, _current, _rid);
        if (resp.StatusCode == HttpStatusCode.NotFound)
            return null; // no release published yet (or no access: private repo without token)
        resp.EnsureSuccessStatusCode();

        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        _lastRelease = GitHubRelease.Parse(json);
        _etag = resp.Headers.ETag?.ToString();
        return UpdatePlanner.FindUpdate(_lastRelease, _current, _rid);
    }

    /// <summary>
    /// Downloads the archive, checks its SHA-256 (when GitHub gives one) and extracts it into
    /// <paramref name="stagingDir"/>, emptied first. On any failure the staging dir is removed.
    /// </summary>
    public async Task DownloadAndStageAsync(AvailableUpdate update, string stagingDir, CancellationToken ct)
    {
        var archive = Path.Combine(Path.GetTempPath(), $"deej-update-{Guid.NewGuid():N}-{update.AssetName}");
        try
        {
            // The asset API URL answers with a redirect to a signed download URL; HttpClient
            // drops the Authorization header on that redirect, as the storage host requires.
            using (var req = NewRequest(update.AssetApiUrl, "application/octet-stream"))
            using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = File.Create(archive);
                await src.CopyToAsync(dst, ct).ConfigureAwait(false);
            }

            if (update.Sha256 != null)
            {
                string actual;
                await using (var f = File.OpenRead(archive))
                    actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, ct).ConfigureAwait(false));
                if (!string.Equals(actual, update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Checksum mismatch for {update.AssetName}: expected {update.Sha256}, got {actual}");
            }

            if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true);
            Directory.CreateDirectory(stagingDir);

            if (update.AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipFile.ExtractToDirectory(archive, stagingDir, overwriteFiles: true);
            }
            else
            {
                // TarFile keeps the Unix modes, so DeejControl stays executable.
                await using var f = File.OpenRead(archive);
                await using var gz = new GZipStream(f, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gz, stagingDir, overwriteFiles: true, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
            throw;
        }
        finally
        {
            try { File.Delete(archive); } catch { }
        }
    }

    private HttpRequestMessage NewRequest(string url, string accept)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("DeejControl", _current.ToString()));
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (_token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return req;
    }

    public void Dispose() => _http.Dispose();
}
