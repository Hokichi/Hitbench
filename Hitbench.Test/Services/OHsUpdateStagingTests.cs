using Hitbench.Resources.DataModels;
using Hitbench.Services.FileSystem;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace Hitbench.Test.Services;

public sealed class OHsUpdateStagingTests
{
    private const string FixedNameUrl = "https://github.com/Hokichi/Hitbench/releases/download/1.2.4-beta/hitbench-latest.zip";
    private string root = null!;

    [SetUp] public void SetUp() => root = Directory.CreateTempSubdirectory("hitbench-stage-test-").FullName;

    [TearDown] public void TearDown() => Directory.Delete(root, true);

    [TestCase("https://github.com/Hokichi/osuHitsounder/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://github.com/Other/Hitbench/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://example.com/Hokichi/Hitbench/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.3/Hitbench-1.2.4-beta-win-x64.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.4-beta/Other.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.4-beta/Hitbench-1.2.4-beta-win-x64.zip?download=1")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/latest/download/hitbench-latest.zip")]
    [TestCase("https://github.com/Hokichi/Hitbench/releases/download/1.2.3/hitbench-latest.zip")]
    public void RejectsInvalidAssetUrlsBeforeDownload(string assetUrl)
    {
        var bytes = OHsUpdateTestData.Archive();
        var requests = 0;
        using var http = new HttpClient(new OHsUpdateHttpHandler((_, _) =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }));
        var release = OHsUpdateTestData.Candidate(bytes.Length) with { AssetUri = new(assetUrl) };
        Assert.ThrowsAsync<InvalidDataException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(release, new InlineProgress<double>(_ => { }), default));
        Assert.That(requests, Is.Zero);
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DownloadsVerifiedPayloadWithoutTouchingInstallation(bool singleFile)
    {
        var bytes = OHsUpdateTestData.Archive(singleFile: singleFile);
        using var http = Client(bytes);
        var values = new List<double>();
        var progress = new InlineProgress<double>(values.Add);
        var release = OHsUpdateTestData.Candidate(bytes.Length, "sha256:" + Convert.ToHexString(SHA256.HashData(bytes)));
        if (singleFile) release = release with { AssetUri = new(FixedNameUrl) };
        var staged = await new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(release, progress, default);
        Assert.That(File.Exists(Path.Combine(staged.PayloadDirectory, "Hitbench.exe")), Is.True);
        Assert.That(staged.Files, Does.Contain("hitbench-release.json"));
        foreach (var file in new[] { "Hitbench.dll", "Hitbench.runtimeconfig.json", "Hitbench.deps.json" })
            Assert.That(staged.Files.Contains(file), Is.EqualTo(!singleFile));
        Assert.That(File.Exists(Path.Combine(root, "Hitbench.exe")), Is.False);
        Assert.That(values[^1], Is.EqualTo(100));
        Assert.That(values, Is.Ordered);
    }

    [TestCase("../escaped")]
    [TestCase("/rooted")]
    [TestCase("C:/absolute")]
    [TestCase("appsettings.json")]
    [TestCase("data.json")]
    [TestCase("projects/a/file")]
    [TestCase("saved/sample.wav")]
    [TestCase("Hitbench.exe:evil")]
    [TestCase("alias. /evil")]
    [TestCase("HITBENCH.EXE")]
    public void RejectsUnsafeEntries(string entry)
    {
        var bytes = OHsUpdateTestData.Archive(extra: entry);
        using var http = Client(bytes);
        Assert.ThrowsAsync<InvalidDataException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(OHsUpdateTestData.Candidate(bytes.Length), new InlineProgress<double>(_ => { }), default));
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    [TestCase(1, null, false, "Update size mismatch.")]
    [TestCase(0, "sha256:0000", false, "Update checksum mismatch.")]
    [TestCase(0, null, true, "Update identity mismatch.")]
    public void RejectsSizeDigestAndIdentityMismatch(int extraSize, string? digest, bool wrongVersion, string expectedMessage)
    {
        var bytes = OHsUpdateTestData.Archive(version: wrongVersion ? "9.9.9" : "1.2.4-beta");
        using var http = Client(bytes);
        var release = OHsUpdateTestData.Candidate(bytes.Length + extraSize, digest);
        if (extraSize == 0) release = release with { AssetUri = new(FixedNameUrl) };
        var error = Assert.ThrowsAsync<InvalidDataException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(release, new InlineProgress<double>(_ => { }), default));
        Assert.That(error!.Message, Is.EqualTo(expectedMessage));
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    [Test]
    public void CancellationAfterFirstBytesRemovesPartialDownload()
    {
        var bytes = OHsUpdateTestData.Archive();
        using var http = Client(bytes);
        using var cancellation = new CancellationTokenSource();
        var values = new List<double>();
        Assert.CatchAsync<OperationCanceledException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(OHsUpdateTestData.Candidate(bytes.Length), new InlineProgress<double>(value => { values.Add(value); cancellation.Cancel(); }), cancellation.Token));
        Assert.That(values, Does.Not.Contain(100));
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    [Test]
    public async Task ReleasePackageFixturePassesRealStagingValidation()
    {
        var package = Environment.GetEnvironmentVariable("HITBENCH_TEST_UPDATE_ARCHIVE");
        var version = package is null ? "1.2.4-beta" : "9.8.7-beta";
        var commit = package is null ? OHsUpdateTestData.Commit : Environment.GetEnvironmentVariable("HITBENCH_TEST_UPDATE_COMMIT")!;
        var bytes = package is null ? OHsUpdateTestData.Archive() : await File.ReadAllBytesAsync(package);
        using var http = Client(bytes);
        OHsReleaseVersion.TryParse(version, out var parsed);
        var release = OHsUpdateTestData.Candidate(bytes.Length) with
        {
            Version = parsed!,
            SourceCommit = commit,
            AssetUri = new($"https://github.com/Hokichi/Hitbench/releases/download/{version}/Hitbench-{version}-win-x64.zip")
        };
        var service = new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit);
        var staged = await service.StageAsync(release, new InlineProgress<double>(_ => { }), default);
        Assert.That(staged.Version, Is.EqualTo(version));
        Assert.That(staged.Files, Does.Contain("Hitbench.exe"));
        Assert.That(staged.Files, Does.Not.Contain("appsettings.json"));
        service.Discard(staged);
        Assert.That(Directory.Exists(staged.Workspace), Is.False);
    }

    [Test]
    public void RejectsWrongCommitMissingApplicationAndLinkedEntries()
    {
        foreach (var bytes in new[] { OHsUpdateTestData.Archive(commit: new string('b', 40)), OHsUpdateTestData.Archive(missing: "Hitbench.exe"), OHsUpdateTestData.Archive(linked: true), new byte[100] })
        {
            using var http = Client(bytes);
            Assert.ThrowsAsync<InvalidDataException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
                .StageAsync(OHsUpdateTestData.Candidate(bytes.Length), new InlineProgress<double>(_ => { }), default));
            Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
        }
    }

    [Test]
    public void RejectsMissingManifestAndCleansWorkspace()
    {
        using var stream = new MemoryStream();
        stream.Write(OHsUpdateTestData.Archive(singleFile: true));
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, true))
            archive.GetEntry("hitbench-release.json")!.Delete();
        var bytes = stream.ToArray();
        using var http = Client(bytes);
        Assert.ThrowsAsync<FileNotFoundException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(OHsUpdateTestData.Candidate(bytes.Length), new InlineProgress<double>(_ => { }), default));
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RejectsManifestInventoryMismatchAndCleansWorkspace(bool missingListedFile)
    {
        using var stream = new MemoryStream();
        stream.Write(OHsUpdateTestData.Archive());
        stream.Position = 0;
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, true))
        {
            if (missingListedFile) archive.GetEntry("Hitbench.dll")!.Delete();
            else archive.CreateEntry("unlisted.dll");
        }
        var bytes = stream.ToArray();
        using var http = Client(bytes);
        Assert.ThrowsAsync<InvalidDataException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(OHsUpdateTestData.Candidate(bytes.Length), new InlineProgress<double>(_ => { }), default));
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    [Test]
    public async Task UnicodeAndApostropheWorkspacePathsArePreserved()
    {
        var temporary = Directory.CreateDirectory(Path.Combine(root, "ไทย's folder")).FullName;
        var bytes = OHsUpdateTestData.Archive();
        using var http = Client(bytes);
        var service = new OHsUpdateService(http, root, temporary, "1.2.3", OHsUpdateTestData.Commit);
        var staged = await service.StageAsync(OHsUpdateTestData.Candidate(bytes.Length), new InlineProgress<double>(_ => { }), default);
        Assert.That(File.Exists(Path.Combine(staged.PayloadDirectory, "Hitbench.exe")), Is.True);
        service.Discard(staged);
        Assert.That(Directory.GetFileSystemEntries(temporary), Is.Empty);
    }

    [Test]
    public void CancellationLeavesNoStaging()
    {
        using var http = Client(OHsUpdateTestData.Archive());
        Assert.CatchAsync<OperationCanceledException>(() => new OHsUpdateService(http, root, root, "1.2.3", OHsUpdateTestData.Commit)
            .StageAsync(OHsUpdateTestData.Candidate(100), new InlineProgress<double>(_ => { }), new CancellationToken(true)));
        Assert.That(Directory.GetFileSystemEntries(root), Is.Empty);
    }

    private static HttpClient Client(byte[] bytes) => new(new OHsUpdateHttpHandler((_, _) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) })));
}