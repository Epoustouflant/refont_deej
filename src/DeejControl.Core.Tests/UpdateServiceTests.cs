using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class UpdateServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "deej-update-tests-" + Guid.NewGuid().ToString("N"));

    public UpdateServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    /// <summary>Records requests and answers from a queue.</summary>
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static string ReleaseJson(string tag, string? digest) => $$"""
        {"tag_name":"{{tag}}","assets":[{"name":"DeejControl-linux-x64.tar.gz",
          "url":"https://api.github.com/repos/o/r/releases/assets/7","size":10,
          "digest":{{(digest == null ? "null" : $"\"sha256:{digest}\"")}}}]}
        """;

    private static HttpResponseMessage Json(string body, string? etag = null)
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (etag != null) r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
        return r;
    }

    private static UpdateService Service(FakeHandler handler, string? token = null, string rid = "linux-x64") =>
        new(new HttpClient(handler), "o/r", token, new Version(1, 0, 1), rid);

    [Fact]
    public async Task CheckAsync_NewerRelease_ReturnsItAndQueriesLatestReleaseWithToken()
    {
        var handler = new FakeHandler(_ => Json(ReleaseJson("v1.0.5", null)));
        using var svc = Service(handler, token: "secret");

        var update = await svc.CheckAsync(CancellationToken.None);

        Assert.Equal(new Version(1, 0, 5), update!.Version);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("https://api.github.com/repos/o/r/releases/latest", req.RequestUri!.ToString());
        Assert.Equal("Bearer", req.Headers.Authorization!.Scheme);
        Assert.Equal("secret", req.Headers.Authorization.Parameter);
        Assert.NotEmpty(req.Headers.UserAgent); // GitHub rejects requests without one
    }

    [Fact]
    public async Task CheckAsync_WithoutToken_SendsNoAuthorization()
    {
        var handler = new FakeHandler(_ => Json(ReleaseJson("v1.0.5", null)));
        using var svc = Service(handler);

        await svc.CheckAsync(CancellationToken.None);

        Assert.Null(handler.Requests[0].Headers.Authorization);
    }

    [Fact]
    public async Task CheckAsync_SecondCall_IsConditionalAndReusesTheReleaseOn304()
    {
        var calls = 0;
        var handler = new FakeHandler(_ => calls++ == 0
            ? Json(ReleaseJson("v1.0.5", null), "\"abc\"")
            : new HttpResponseMessage(HttpStatusCode.NotModified));
        using var svc = Service(handler);

        await svc.CheckAsync(CancellationToken.None);
        var second = await svc.CheckAsync(CancellationToken.None);

        Assert.Equal("\"abc\"", handler.Requests[1].Headers.IfNoneMatch.Single().Tag);
        Assert.Equal(new Version(1, 0, 5), second!.Version);
    }

    [Fact]
    public async Task CheckAsync_NoReleaseYet_ReturnsNull()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var svc = Service(handler);

        Assert.Null(await svc.CheckAsync(CancellationToken.None));
        Assert.True(svc.LastCheckNotFound);
    }

    private static byte[] TarGz(string fileName, string content, UnixFileMode mode)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gz))
        {
            var entry = new PaxTarEntry(TarEntryType.RegularFile, fileName)
            {
                Mode = mode,
                DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content)),
            };
            tar.WriteEntry(entry);
        }
        return ms.ToArray();
    }

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    [Fact]
    public async Task DownloadAndStageAsync_ExtractsTheArchiveAsOctetStream()
    {
        var archive = TarGz("DeejControl", "binary", UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
        using var svc = Service(handler, token: "secret");
        var update = new AvailableUpdate(new Version(1, 0, 5), "DeejControl-linux-x64.tar.gz",
            "https://api.github.com/repos/o/r/releases/assets/7", archive.Length, Sha(archive));
        var staging = Path.Combine(_dir, "staging");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, "leftover"), "from an earlier attempt");

        await svc.DownloadAndStageAsync(update, staging, CancellationToken.None);

        Assert.Equal("binary", File.ReadAllText(Path.Combine(staging, "DeejControl")));
        Assert.False(File.Exists(Path.Combine(staging, "leftover")));
        Assert.Equal("application/octet-stream", handler.Requests[0].Headers.Accept.Single().MediaType);
        Assert.Equal("secret", handler.Requests[0].Headers.Authorization!.Parameter);
        if (!OperatingSystem.IsWindows())
            Assert.True(File.GetUnixFileMode(Path.Combine(staging, "DeejControl")).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task DownloadAndStageAsync_ChecksumMismatch_ThrowsAndLeavesNothingStaged()
    {
        var archive = TarGz("DeejControl", "binary", UnixFileMode.UserRead);
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
        using var svc = Service(handler);
        var update = new AvailableUpdate(new Version(1, 0, 5), "DeejControl-linux-x64.tar.gz",
            "https://api.github.com/repos/o/r/releases/assets/7", archive.Length, new string('0', 64));
        var staging = Path.Combine(_dir, "staging");

        await Assert.ThrowsAsync<InvalidDataException>(() => svc.DownloadAndStageAsync(update, staging, CancellationToken.None));

        Assert.False(Directory.Exists(staging));
    }

    [Fact]
    public async Task DownloadAndStageAsync_Zip_ExtractsTheArchive()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry("DeejControl.exe").Open()))
            w.Write("exe");
        var archive = ms.ToArray();
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) });
        using var svc = Service(handler, rid: "win-x64");
        var update = new AvailableUpdate(new Version(1, 0, 5), "DeejControl-win-x64.zip",
            "https://api.github.com/repos/o/r/releases/assets/8", archive.Length, null);
        var staging = Path.Combine(_dir, "staging");

        await svc.DownloadAndStageAsync(update, staging, CancellationToken.None);

        Assert.Equal("exe", File.ReadAllText(Path.Combine(staging, "DeejControl.exe")));
    }
}
