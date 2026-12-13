using Hitbench.Services.FileSystem;

namespace Hitbench.Test.Services;

public sealed class OHsBeatmapImportReaderTests
{
    private readonly OHsBeatmapImportReader reader = new();

    [Test]
    public async Task OnlyReferencedFiles()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("soft-hitclap5.wav");
        fixture.Audio("soft-hitclap6.wav");
        fixture.Audio("soft-hitclap.wav");
        const string hits = "0,0,1003,5,8\n0,0,1217,1,8";
        var path = fixture.Write("0,500,4,2,5,100,1,0", hits);
        var tracks = await reader.ReadAsync(path, default);
        Assert.That(tracks.Single().RelativePath, Is.EqualTo("soft-hitclap5.wav"));
        Assert.That(tracks.Single().Timestamps, Is.EqualTo(new[] { 1003, 1217 }));
        path = fixture.Write("0,500,4,2,0,100,1,0", hits);
        Assert.That(await reader.ReadAsync(path, default), Is.Empty);
    }

    [TestCase(1008, "soft-hitclap5.wav")]
    [TestCase(1009, "soft-hitclap.wav")]
    public async Task TimingLookahead(int change, string expected)
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("soft-hitclap5.wav");
        fixture.Audio("soft-hitclap.wav");
        var path = fixture.Write($"0,500,4,2,1,100,1,0\n{change},-50,4,2,5,100,0,0", "0,0,1003,1,8");
        var track = (await reader.ReadAsync(path, default)).Single();
        Assert.That(track.RelativePath, Is.EqualTo(expected));
        Assert.That(track.Timestamps, Is.EqualTo(new[] { 1003 }));
    }

    [TestCase(0, true)]
    [TestCase(3, false)]
    public async Task NamedSamplesAndLayers(int mode, bool layered)
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("Soft-hitnormal.wav");
        fixture.Audio("drum-hitclap7.ogg");
        fixture.Audio("drum-hitclap7.wav");
        fixture.Audio("audio/Mix.ogg");
        var path = fixture.Write("0,500,4,2,1,100,1,0", """
            0,0,1003,1,8,0:3:7:0:
            0,0,1003,1,8,0:3:7:0:
            0,0,1003,1,8,0:0:0:0:Audio\Mix.OGG
            0,0,1217,1,8,0:3:9:0:missing.wav
            0,0,1003,1,0
            """, $"Mode:{mode}");
        fixture.Audio("Soft-hitnormal7.wav");
        var tracks = await reader.ReadAsync(path, default);
        var expected = new List<string> { "audio/Mix.ogg", "drum-hitclap7.wav" };
        expected.Add("Soft-hitnormal.wav");
        if (layered) expected.Add("Soft-hitnormal7.wav");
        Assert.That(tracks.Select(t => t.RelativePath), Is.EqualTo(expected));
        Assert.That(tracks.Select(t => t.Timestamps), Is.All.EqualTo(new[] { 1003 }));
    }

    [Test]
    public async Task SliderEdgesKeepAbsoluteTime()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("soft-hitnormal.wav");
        fixture.Audio("drum-hitclap5.wav");
        fixture.Audio("soft-sliderslide.wav");
        var path = fixture.Write("0,500,4,2,1,100,1,0\n810,-50,4,2,1,100,0,0\n1337,-100,4,2,5,100,0,0",
            "0,0,1003,2,0,L|150:0,3,133.4,0|8|0|8,0:0|0:3|0:0|0:3");
        var tracks = await reader.ReadAsync(path, default);
        Assert.That(tracks.Select(track => track.RelativePath), Is.EqualTo(new[] { "soft-hitnormal.wav", "drum-hitclap5.wav" }));
        Assert.That(tracks[0].Timestamps, Is.EqualTo(new[] { 1003 }));
        Assert.That(tracks[1].Timestamps, Is.EqualTo(new[] { 1337, 2004 }));

        path = fixture.Write("0,500,4,2,1,100,1,0\n810,-50,4,2,1,100,0,0",
            "0,0,1003,2,0,L|150:0,3,133.4");
        Assert.That((await reader.ReadAsync(path, default)).Single().Timestamps,
            Is.EqualTo(new[] { 1003, 1337, 1670, 2004 }));
    }

    [Test]
    public async Task SliderEdgeAtExactHalfMillisecondRoundsUp()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("soft-hitnormal.wav");
        var path = fixture.Write("0,500,4,2,1,100,1,0", "0,0,1003,2,0,L|150:0,7,0.1", difficulty: "SliderMultiplier:7");
        Assert.That((await reader.ReadAsync(path, default)).Single().Timestamps, Is.EqualTo(new[] { 1003, 1004 }));
    }

    [Test]
    public async Task SpinnerAndHold()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("mix.wav");
        var path = fixture.Write("", "0,0,1321,128,0,1611:0:0:0:0:mix.wav\n0,0,1700,8,0,2400,0:0:0:0:mix.wav");
        Assert.That((await reader.ReadAsync(path, default)).Single().Timestamps, Is.EqualTo(new[] { 1321, 2400 }));
    }

    [TestCase("0,0,1003,1,8,0:0:0:0:../outside.wav")]
    [TestCase("0,0,1003,1,8,0:0:0:0:C:/outside.wav")]
    [TestCase("0,0,wrong,1,8")]
    public void UnsafeOrMalformedInput(string row)
    {
        using var fixture = new OHsBeatmapImportFixture();
        var path = fixture.Write("0,500,4,2,1,100,1,0", row);
        Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadAsync(path, default));
    }

    [Test]
    public async Task ResolvesSafeDotPrefixedNames()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio(".samples/.mix.wav");
        var path = fixture.Write("", "0,0,1003,1,0,0:0:0:0:.samples/.mix.wav");
        Assert.That((await reader.ReadAsync(path, default)).Single().RelativePath, Is.EqualTo(".samples/.mix.wav"));
    }

    [Test]
    public void CancelledRead() => Assert.CatchAsync<OperationCanceledException>(
        async () => await reader.ReadAsync("test.osu", new CancellationToken(true)));
}
