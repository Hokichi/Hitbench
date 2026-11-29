using Hitbench.Services.FileSystem;
using System.Net;
using System.Net.Http;

namespace Hitbench.Test.Services;

public sealed class OHsUpdateDiscoveryTests
{
    private const string DownloadRoot = "https://github.com/Hokichi/Hitbench/releases/download/";
    private const string InstalledTag = "1.0.1-official";
    private const string NewerTag = "1.0.2-official";
    private const string FixedName = "hitbench-latest.zip";
    private const string VersionedName = "Hitbench-1.0.2-official-win-x64.zip";
    private const string FixedUrl = DownloadRoot + NewerTag + "/" + FixedName;
    private const string VersionedUrl = DownloadRoot + NewerTag + "/" + VersionedName;

    [Test]
    public async Task DiscoversFixedNameRelease()
    {
        using var http = Client([OHsUpdateTestData.Release(NewerTag, "2026-11-29T01:00:00Z",
            assets: [OHsUpdateTestData.Asset(FixedName, FixedUrl)])]);
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), InstalledTag, new string('b', 40));
        var release = await service.CheckAsync(default);

        Assert.That(release, Is.Not.Null);
        Assert.That(release!.Version.Tag, Is.EqualTo(NewerTag));
        Assert.That(release.SourceCommit, Is.EqualTo(OHsUpdateTestData.Commit));
        Assert.That(release.AssetUri.AbsoluteUri, Is.EqualTo(FixedUrl));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PrefersFixedNameAsset(bool fixedFirst)
    {
        var fixedAsset = OHsUpdateTestData.Asset(FixedName, FixedUrl);
        var versionedAsset = OHsUpdateTestData.Asset(VersionedName, VersionedUrl);
        using var http = Client([OHsUpdateTestData.Release(NewerTag, "2026-11-29T01:00:00Z",
            assets: fixedFirst ? [fixedAsset, versionedAsset] : [versionedAsset, fixedAsset])]);
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), InstalledTag, OHsUpdateTestData.Commit);

        Assert.That((await service.CheckAsync(default))?.AssetUri.AbsoluteUri, Is.EqualTo(FixedUrl));
    }

    [TestCase(DownloadRoot + InstalledTag + "/" + FixedName, 100)]
    [TestCase(VersionedUrl, 100)]
    [TestCase(FixedUrl, 0)]
    [TestCase(FixedUrl, "100")]
    public async Task FallsBackToVersionedAsset(string invalidFixedUrl, object fixedSize)
    {
        using var http = Client([OHsUpdateTestData.Release(NewerTag, "2026-11-29T01:00:00Z",
            assets: [OHsUpdateTestData.Asset(FixedName, invalidFixedUrl, fixedSize), OHsUpdateTestData.Asset(VersionedName, VersionedUrl, 200)])]);
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), InstalledTag, OHsUpdateTestData.Commit);
        var release = await service.CheckAsync(default);

        Assert.That(release, Is.Not.Null);
        Assert.That(release!.AssetUri.AbsoluteUri, Is.EqualTo(VersionedUrl));
        Assert.That(release.AssetSize, Is.EqualTo(200));
    }

    [TestCase("https://github.com/Hokichi/Hitbench/releases/latest/download/" + FixedName)]
    [TestCase(DownloadRoot + InstalledTag + "/" + FixedName)]
    [TestCase("https://example.com/Hokichi/Hitbench/releases/download/" + NewerTag + "/" + FixedName)]
    [TestCase("https://github.com/Hokichi/osuHitsounder/releases/download/" + NewerTag + "/" + FixedName)]
    [TestCase("http://github.com/Hokichi/Hitbench/releases/download/" + NewerTag + "/" + FixedName)]
    [TestCase("https://github.com:444/Hokichi/Hitbench/releases/download/" + NewerTag + "/" + FixedName)]
    [TestCase("https://user@github.com/Hokichi/Hitbench/releases/download/" + NewerTag + "/" + FixedName)]
    [TestCase(FixedUrl + "?download=1")]
    [TestCase(FixedUrl + "#download")]
    public async Task IgnoresInvalidFixedNameUrls(string assetUrl)
    {
        using var http = new HttpClient(new OHsUpdateHttpHandler((request, _) =>
        {
            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/repos/Hokichi/Hitbench/releases"));
            return Task.FromResult(OHsUpdateTestData.Json(new[] { OHsUpdateTestData.Release(NewerTag, "2026-11-29T01:00:00Z",
                assets: [OHsUpdateTestData.Asset(FixedName, assetUrl)]) }));
        }));
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), InstalledTag, OHsUpdateTestData.Commit);

        Assert.That(await service.CheckAsync(default), Is.Null);
    }

    [Test]
    public async Task PrefersNewerReleaseAcrossAssetFormats()
    {
        using var http = Client([
            OHsUpdateTestData.Release(NewerTag, "2026-11-29T01:00:00Z",
                assets: [OHsUpdateTestData.Asset(FixedName, FixedUrl)]),
            OHsUpdateTestData.Release("1.0.3-official", "2026-11-30T01:00:00Z", id: 2)
        ]);
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), InstalledTag, OHsUpdateTestData.Commit);

        Assert.That((await service.CheckAsync(default))?.Version.Tag, Is.EqualTo("1.0.3-official"));
    }

    [Test]
    public async Task DiscoversNewerBetaFromCurrentRepository()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new OHsUpdateHttpHandler((request, _) =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            return Task.FromResult(uri switch
            {
                "https://api.github.com/repos/Hokichi/Hitbench/releases?per_page=100&page=1" => OHsUpdateTestData.Json(new[]
                {
                    OHsUpdateTestData.Release("0.0.2-beta", "2026-11-06T07:34:38Z"),
                    OHsUpdateTestData.Release("0.0.3-beta", "2026-11-09T02:53:26Z")
                }),
                "https://api.github.com/repos/Hokichi/Hitbench/git/ref/tags/0.0.3-beta" =>
                    OHsUpdateTestData.Json(new { @object = new { type = "commit", sha = OHsUpdateTestData.Commit } }),
                _ => throw new AssertionException($"Unexpected update request: {uri}")
            });
        }));
        var result = await new OHsUpdateService(http, "unused", Path.GetTempPath(), "0.0.2-beta", OHsUpdateTestData.Commit).CheckAsync(default);
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Version.Tag, Is.EqualTo("0.0.3-beta"));
        Assert.That(result.SourceCommit, Is.EqualTo(OHsUpdateTestData.Commit));
        Assert.That(result.AssetUri.AbsoluteUri, Is.EqualTo("https://github.com/Hokichi/Hitbench/releases/download/0.0.3-beta/Hitbench-0.0.3-beta-win-x64.zip"));
        Assert.That(requests, Has.Count.EqualTo(2));
    }

    [TestCase("https://github.com/Hokichi/osuHitsounder/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://github.com/Other/Hitbench/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://example.com/Hokichi/Hitbench/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.3/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.4-beta/Other.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip?download=1")]
    public async Task IgnoresInvalidAssetUrls(string assetUrl)
    {
        var requests = 0;
        using var http = new HttpClient(new OHsUpdateHttpHandler((_, _) =>
        {
            requests++;
            return Task.FromResult(OHsUpdateTestData.Json(new[] { OHsUpdateTestData.Release("1.2.4-beta", "2026-11-09T00:00:00Z", assetUrl: assetUrl) }));
        }));
        var result = await new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit).CheckAsync(default);
        Assert.That(result, Is.Null);
        Assert.That(requests, Is.EqualTo(1));
    }

    [Test]
    public void RejectsLegacyPaginationBeforeRequestingNextPage()
    {
        var requests = 0;
        using var http = new HttpClient(new OHsUpdateHttpHandler((_, _) =>
        {
            requests++;
            var response = OHsUpdateTestData.Json(Array.Empty<object>());
            response.Headers.Add("Link", "<https://api.github.com/repos/Hokichi/osuHitsounder/releases?per_page=100&page=2>; rel=\"next\"");
            return Task.FromResult(response);
        }));
        Assert.ThrowsAsync<InvalidDataException>(() => new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit).CheckAsync(default));
        Assert.That(requests, Is.EqualTo(1));
    }

    [Test]
    public async Task SamePublicationTimeUsesReleaseIdAsDeterministicTieBreak()
    {
        using var http = Client([OHsUpdateTestData.Release("1.2.4-beta", "2026-11-03T00:00:00Z", 5), OHsUpdateTestData.Release("1.2.4-hotfix", "2026-11-03T00:00:00Z", 6)]);
        Assert.That((await new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit).CheckAsync(default))!.Version.Tag, Is.EqualTo("1.2.4-hotfix"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ResolvesAnnotatedTagsButRejectsCycles(bool cycle)
    {
        var tagReads = 0;
        using var http = new HttpClient(new OHsUpdateHttpHandler((request, _) =>
        {
            Assert.That(request.RequestUri!.Host, Is.EqualTo("api.github.com"));
            Assert.That(request.RequestUri.AbsolutePath, Does.StartWith("/repos/Hokichi/Hitbench/"));
            var path = request.RequestUri!.AbsolutePath;
            if (path.Contains("/git/"))
            {
                tagReads++;
                return Task.FromResult(OHsUpdateTestData.Json(new { @object = new { type = path.Contains("/git/ref/") || cycle ? "tag" : "commit", sha = OHsUpdateTestData.Commit } }));
            }
            return Task.FromResult(OHsUpdateTestData.Json(new[] { OHsUpdateTestData.Release("1.2.4-beta", "2026-11-03T00:00:00Z") }));
        }));
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit);
        if (cycle) Assert.ThrowsAsync<InvalidDataException>(() => service.CheckAsync(default));
        else Assert.That((await service.CheckAsync(default))!.SourceCommit, Is.EqualTo(OHsUpdateTestData.Commit));
        Assert.That(tagReads, Is.LessThanOrEqualTo(9));
    }

    [Test]
    public void MalformedResponseAndCancellationAreOwnedByCaller()
    {
        using var http = new HttpClient(new OHsUpdateHttpHandler((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("invalid json") });
        }));
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit);
        Assert.CatchAsync<System.Text.Json.JsonException>(() => service.CheckAsync(default));
        Assert.CatchAsync<OperationCanceledException>(() => service.CheckAsync(new CancellationToken(true)));
    }

    [TestCase("1.2.4-beta", "2026-11-02T00:00:00Z", "1.2.4-beta")]
    [TestCase("1.2.3-beta", "2026-11-03T00:00:00Z", "1.2.3-beta")]
    [TestCase("1.2.3-hotfix", "2026-10-01T00:00:00Z", null)]
    [TestCase("1.2.2", "2026-11-03T00:00:00Z", null)]
    [TestCase("1.2.3", "2026-11-03T00:00:00Z", null)]
    public async Task ComparesNumericThenPublicationTime(string tag, string published, string? expected)
    {
        using var http = Client([OHsUpdateTestData.Release("1.2.3", "2026-11-01T00:00:00Z", asset: false), OHsUpdateTestData.Release(tag, published, 2)]);
        var service = new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit);
        Assert.That((await service.CheckAsync(default))?.Version.Tag, Is.EqualTo(expected));
    }

    [TestCase("1.2.3-beta", null)]
    [TestCase("1.2.4-beta", "1.2.4-beta")]
    public async Task MissingInstalledReleaseOnlyPermitsHigherNumeric(string tag, string? expected)
    {
        using var http = Client([OHsUpdateTestData.Release(tag, "2026-11-03T00:00:00Z")]);
        Assert.That((await new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit).CheckAsync(default))?.Version.Tag, Is.EqualTo(expected));
    }

    [Test]
    public async Task PaginatesAndIgnoresDraftsAndMissingAssets()
    {
        var pages = 0;
        using var http = new HttpClient(new OHsUpdateHttpHandler((request, _) =>
        {
            Assert.That(request.RequestUri!.Host, Is.EqualTo("api.github.com"));
            Assert.That(request.RequestUri.AbsolutePath, Does.StartWith("/repos/Hokichi/Hitbench/"));
            if (request.RequestUri!.AbsolutePath.Contains("/git/ref/")) return Task.FromResult(OHsUpdateTestData.Json(new { @object = new { type = "commit", sha = OHsUpdateTestData.Commit } }));
            pages++;
            var response = pages == 1 ? OHsUpdateTestData.Json(new[] { OHsUpdateTestData.Release("1.2.4", "2026-11-01T00:00:00Z") }) :
                OHsUpdateTestData.Json(new[] { OHsUpdateTestData.Release("1.3.0-beta", "2026-11-02T00:00:00Z"), OHsUpdateTestData.Release("9.0.0", "2026-11-03T00:00:00Z", draft: true), OHsUpdateTestData.Release("8.0.0", "2026-11-03T00:00:00Z", asset: false) });
            if (pages == 1) response.Headers.Add("Link", "<https://api.github.com/repos/Hokichi/Hitbench/releases?per_page=100&page=2>; rel=\"next\"");
            return Task.FromResult(response);
        }));
        var result = await new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit).CheckAsync(default);
        Assert.That(result!.Version.Tag, Is.EqualTo("1.3.0-beta"));
        Assert.That(result.SourceCommit, Is.EqualTo(OHsUpdateTestData.Commit));
        Assert.That(pages, Is.EqualTo(2));
    }

    [Test]
    public async Task UnversionedDevelopmentBuildDoesNotCallNetwork()
    {
        using var http = new HttpClient(new OHsUpdateHttpHandler((_, _) => throw new AssertionException("Unexpected network call.")));
        Assert.That(await new OHsUpdateService(http, "unused", Path.GetTempPath(), null, null).CheckAsync(default), Is.Null);
    }

    [Test]
    public void NetworkFailuresRemainObservableToOwner()
    {
        using var http = new HttpClient(new OHsUpdateHttpHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden))));
        Assert.ThrowsAsync<HttpRequestException>(() => new OHsUpdateService(http, "unused", Path.GetTempPath(), "1.2.3", OHsUpdateTestData.Commit).CheckAsync(default));
    }

    private static HttpClient Client(object[] releases) => new(new OHsUpdateHttpHandler((request, _) => Task.FromResult(
        request.RequestUri!.AbsolutePath.Contains("/git/ref/") ? OHsUpdateTestData.Json(new { @object = new { type = "commit", sha = OHsUpdateTestData.Commit } }) : OHsUpdateTestData.Json(releases))));
}