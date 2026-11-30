using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using Hitbench.Services;

namespace Hitbench.Test.Services;

public class OHsHitNormalExportPlanningTests
{
    private static OHsExportInput Input(string set, OHsHitNormalConfiguration config, params OHsExportVoice[] voices)
    {
        var map = OHsExportBeatmap.Parse("[TimingPoints]\n0,500,4," + (set == "Normal" ? 1 : set == "Soft" ? 2 : 3) + ",1,100,1,0\n");
        return new(new("Hitsounds", 1, ".wav", ".wav", false), map, voices, map.TimingPoints, hitNormals: config);
    }

    [TestCase("Normal")]
    [TestCase("Soft")]
    [TestCase("Drum")]
    public void DefaultFallbackRequiresNativeLookupWithoutSilence(string set)
    {
        var plan = OHsExportPlanner.Plan(Input(set, new(), new OHsExportVoice(100, "clap.wav", 100, "Drum", SampleType.Clap, 0)), default);
        Assert.That(plan.Circles.Single().NormalSet, Is.EqualTo(set));
        Assert.That(plan.AudioFileCount, Is.EqualTo(1));
        Assert.That(plan.Banks.Values.Single()[new(set, SampleType.Normal)].IsNativeFallback, Is.True);
    }

    [TestCase("Normal")]
    [TestCase("Soft")]
    [TestCase("Drum")]
    public void CustomFallbackUsesConfiguredSourceAndExplicitNormalOverridesIt(string set)
    {
        var config = new OHsHitNormalConfiguration("n.wav", "s.wav", "d.wav");
        var plan = OHsExportPlanner.Plan(Input(set, config, new OHsExportVoice(100, "clap.wav", 100, "Drum", SampleType.Clap, 0)), default);
        Assert.That(plan.Banks.Values.Single()[new(set, SampleType.Normal)].Sources, Is.EqualTo(new[] { (config.GetPath(set), 100) }));
        var authored = OHsExportPlanner.Plan(Input(set, config, new OHsExportVoice(100, "normal.wav", 0, set, SampleType.Normal, 0)), default);
        Assert.That(authored.Banks.Values.Single()[new(set, SampleType.Normal)].IsNativeFallback, Is.False);
        Assert.That(authored.Banks.Values.Single()[new(set, SampleType.Normal)].Sources, Is.Empty);
    }

    [Test]
    public void NativeFallbackCannotShareCustomNormalSlot()
    {
        var plan = OHsExportPlanner.Plan(Input("Normal", new(),
            new OHsExportVoice(100, "normal.wav", 100, "Normal", SampleType.Normal, 0),
            new OHsExportVoice(200, "clap.wav", 100, "Normal", SampleType.Clap, 1)), default);
        Assert.That(plan.Circles[0].SampleIndex, Is.Not.EqualTo(plan.Circles[1].SampleIndex));
        Assert.That(plan.AudioFileCount, Is.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AuthoredDrumReusesItsTimingIndexAndRestoresConfiguredDrum(bool hasSwitchPoints)
    {
        var authored = new OHsExportVoice(200, "authored.wav", 100, "Drum", SampleType.Normal, 0);
        var fallback = new OHsExportVoice(100, "clap.wav", 100, "Drum", SampleType.Clap, 0);
        var original = Input("Drum", new(DrumPath: "configured.wav"),
            fallback, authored, authored with { Timestamp = 240 }, fallback with { Timestamp = 300 },
            authored with { Timestamp = 400 });
        var switchPoints = new[] { 175, 275, 375 }
            .Select(time => new OHsExportTimingPoint(time, "-100", 4, 3, 1, 100, 0, OHsExportTimingKind.ProjectControl));
        var points = hasSwitchPoints ? original.RequiredPoints.Concat(switchPoints).ToArray() : original.RequiredPoints;
        var input = new OHsExportInput(original.Options, original.Beatmap, original.Voices, points, hitNormals: original.HitNormals);
        var plan = OHsExportPlanner.Plan(input, default);
        var text = OHsExportBeatmapWriter.Write(input, plan);
        var normalHits = OHsExportPlaybackOracle.Resolve(text).Where(hit => hit.Type == "normal").ToArray();

        Assert.That(plan.AudioFileCount, Is.EqualTo(3));
        Assert.That(plan.Banks.Count, Is.EqualTo(2));
        Assert.That(plan.AdditionalPointCount, Is.EqualTo(hasSwitchPoints ? 0 : 3));
        Assert.That(plan.TimingPoints.Select(point => point.Timestamp), Does.Not.Contain(240m));
        Assert.That(normalHits.Select(hit => hit.Set), Is.All.EqualTo(3));
        Assert.That(normalHits.Select(hit => hit.Index), Is.EqualTo(new[] { 1, 2, 2, 1, 2 }));
        Assert.That(plan.Circles.Where(circle => circle.Timestamp is 200 or 240 or 400)
            .Select(circle => circle.HitSound & ~1), Is.All.EqualTo(0));
        Assert.That(text.Split('\n').Where(line => line.StartsWith("256,192,", StringComparison.Ordinal))
            .Select(line => line.Split(',')[5].Split(':')[0]), Is.All.EqualTo("0"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CompatibleHitRetainsTheActiveBank(bool reverse)
    {
        var input = Input("Drum", new(DrumPath: "configured.wav"),
            new OHsExportVoice(100, reverse ? "b.wav" : "a.wav", 100, "Drum", SampleType.Finish, 0),
            new OHsExportVoice(200, reverse ? "a.wav" : "b.wav", 100, "Drum", SampleType.Finish, 0),
            new OHsExportVoice(100, "clap.wav", 100, "Drum", SampleType.Clap, 1),
            new OHsExportVoice(200, "clap.wav", 100, "Drum", SampleType.Clap, 1),
            new OHsExportVoice(300, "clap.wav", 100, "Drum", SampleType.Clap, 1));
        var plan = OHsExportPlanner.Plan(input, default);

        Assert.That(plan.Circles.Select(circle => circle.SampleIndex), Is.EqualTo(new[] { 1, 2, 2 }));
        Assert.That(plan.AdditionalPointCount, Is.EqualTo(1));
    }

    [Test]
    public void ConfiguredAndAuthoredHitnormalWithSameSourceShareLastIndex()
    {
        var original = Input("Drum", new(DrumPath: "same.wav"),
            new OHsExportVoice(100, "clap.wav", 100, "Drum", SampleType.Clap, 0),
            new OHsExportVoice(200, "same.wav", 100, "Drum", SampleType.Normal, 0));
        var input = new OHsExportInput(original.Options with { StartingIndex = 999 }, original.Beatmap,
            original.Voices, original.RequiredPoints, hitNormals: original.HitNormals);
        var plan = OHsExportPlanner.Plan(input, default);

        Assert.That(plan.AudioFileCount, Is.EqualTo(2));
        Assert.That(plan.Circles.Select(circle => circle.SampleIndex), Is.All.EqualTo(999));
        Assert.That(plan.AdditionalPointCount, Is.Zero);
    }

    [Test]
    public void EmptyArrangementCreatesNoFilesOrEvents()
    {
        var plan = OHsExportPlanner.Plan(Input("Normal", new("missing.wav")), default);
        Assert.That(plan.AudioFileCount, Is.Zero);
        Assert.That(plan.Circles, Is.Empty);
    }

    [Test]
    public void SameVoicesAcrossSamplesetChangeDoNotReuseWrongRecipe()
    {
        var original = Input("Normal", new("n.wav", "s.wav"),
            new OHsExportVoice(100, "clap.wav", 100, "Drum", SampleType.Clap, 0),
            new OHsExportVoice(200, "clap.wav", 100, "Drum", SampleType.Clap, 0));
        var input = new OHsExportInput(original.Options, original.Beatmap, original.Voices,
            original.RequiredPoints.Concat([new OHsExportTimingPoint(150, "-100", 4, 2, 1, 100, 0, OHsExportTimingKind.ProjectControl)]).ToArray(),
            hitNormals: original.HitNormals);
        var plan = OHsExportPlanner.Plan(input, default);
        Assert.That(plan.Circles.Select(c => c.NormalSet), Is.EqualTo(new[] { "Normal", "Soft" }));
        foreach (var circle in plan.Circles)
            Assert.That(plan.Banks[circle.SampleIndex][new(circle.NormalSet, SampleType.Normal)].Sources.Single().FileName,
                Is.EqualTo(circle.NormalSet == "Normal" ? "n.wav" : "s.wav"));
    }
}