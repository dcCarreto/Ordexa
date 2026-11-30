using System.Net;
using System.Security.Cryptography;

namespace Ordexa.Core.Tests;

public class UpdaterTests : IDisposable
{
    private static readonly Version Current = new(1, 0, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "OrdexaUpdaterTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private static string Release(string tag = "v1.2.0", string name = "Ordexa-Setup-1.2.0.exe", string? digest = null,
        string url = "https://github.com/o/r/releases/download/v1.2.0/Ordexa-Setup-1.2.0.exe", bool prerelease = false, bool draft = false) =>
        $$"""
        {"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}},
         "assets":[{"name":"notes.txt","digest":"sha256:{{new string('0', 64)}}","browser_download_url":"https://x/notes.txt"},
                   {"name":"{{name}}","digest":"{{digest ?? "sha256:" + new string('a', 64)}}","browser_download_url":"{{url}}"}]}
        """;

    [Fact]
    public void Newer_release_with_its_installer_is_found()
    {
        var update = Updater.Parse(Release(), Current);
        Assert.NotNull(update);
        Assert.Equal(new Version(1, 2, 0), update.Version);
        Assert.EndsWith("Ordexa-Setup-1.2.0.exe", update.Installer.AbsoluteUri);
        Assert.Equal(new string('a', 64), update.Sha256);
    }

    [Theory]
    [InlineData("v1.0.0")]      // same
    [InlineData("1.0")]         // same, written shorter
    [InlineData("v0.9.9")]      // older
    [InlineData("nightly")]     // not a version
    public void Same_older_or_odd_tags_are_not_updates(string tag) => Assert.Null(Updater.Parse(Release(tag), Current));

    [Fact]
    public void Drafts_prereleases_and_releases_without_a_checkable_installer_are_ignored()
    {
        Assert.Null(Updater.Parse(Release(prerelease: true), Current));
        Assert.Null(Updater.Parse(Release(draft: true), Current));
        Assert.Null(Updater.Parse(Release(name: "Ordexa-1.2.0.zip"), Current));
        Assert.Null(Updater.Parse(Release(digest: ""), Current));                       // no SHA-256 listed
        Assert.Null(Updater.Parse(Release(digest: "sha256:xyz"), Current));
        Assert.Null(Updater.Parse(Release(url: "http://example.com/Ordexa-Setup-1.2.0.exe"), Current)); // not https
        Assert.NotNull(Updater.Parse(Release(url: "http://localhost:8765/Ordexa-Setup-1.2.0.exe"), Current)); // test stand-in
        Assert.Null(Updater.Parse("[]", Current));
        Assert.Null(Updater.Parse("""{"tag_name":"v2.0.0"}""", Current));
    }

    [Fact]
    public async Task Download_is_checked_kept_and_reused()
    {
        var bytes = "installer bytes"u8.ToArray();
        var handler = new Handler(bytes);
        using var http = new HttpClient(handler);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "Ordexa-Setup-1.1.0.exe"), "older update");
        var update = new Update(new Version(1, 2, 0), new Uri("https://x/Ordexa-Setup-1.2.0.exe"), Convert.ToHexStringLower(SHA256.HashData(bytes)));

        var path = await Updater.DownloadAsync(http, update, _dir);
        Assert.Equal(bytes, File.ReadAllBytes(path!));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_dir))); // the older one is gone
        Assert.Equal(1, handler.Requests);

        Assert.Equal(path, await Updater.DownloadAsync(http, update, _dir)); // "later", then asked again: not downloaded twice
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task Download_that_does_not_match_is_thrown_away()
    {
        using var http = new HttpClient(new Handler("tampered"u8.ToArray()));
        var update = new Update(new Version(1, 2, 0), new Uri("https://x/Ordexa-Setup-1.2.0.exe"), new string('a', 64));
        Assert.Null(await Updater.DownloadAsync(http, update, _dir));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task No_release_yet_is_not_an_error()
    {
        using var http = new HttpClient(new Handler([], HttpStatusCode.NotFound));
        Assert.Null(await Updater.CheckAsync(http, new Uri("https://api.github.com/repos/o/r/releases/latest"), Current));
    }

    private sealed class Handler(byte[] body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(body) });
        }
    }
}
