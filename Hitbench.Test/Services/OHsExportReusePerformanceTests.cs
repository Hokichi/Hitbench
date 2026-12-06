using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using System.Text.Json;

namespace Hitbench.Test.Services;

public class OHsExportReusePerformanceTests
{
    [Test]
    public void ComponentFloorUsesFeasibleSiblingCost()
    {
        Assert.That(OHsExportLayoutSearch.ComponentFloor(95, 1), Is.EqualTo(94));
        Assert.That(OHsExportLayoutSearch.ComponentFloor(3, 5), Is.Zero);
    }

    [Test]
    public void IndependentGroupsRespectCapacityAndCoverage()
    {
        var recipes = FromMaps(CompetingMinimumMaps())
            .Append(new[] { Choice((4, Asset("separate"))) }).ToArray();
        AssertMinimum(recipes, 1);
        AssertMinimum(recipes, 2);
        AssertMinimum(recipes, recipes.Length);
    }

    [Test]
    public void SharedBlocksRequireJointCompatibility()
    {
        int[][] triangle = [
            [1, 2, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            [1, 4, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0],
            [1, 0, 6, 7, 0, 0, 0, 0, 0, 0, 0, 0]
        ];
        Assert.That(OHsExportLayoutSearch.CanPackSharedBlocks(triangle, 2, () => { }, 1000, out _), Is.False);
        Assert.That(OHsExportLayoutSearch.CanPackSharedBlocks(triangle, 3, () => { }, 1000, out var packed), Is.True);
        Assert.That(packed, Has.Length.EqualTo(3));
        Assert.That(OHsExportLayoutSearch.CanPackSharedBlocks(triangle, 2, () => { }, 0, out _), Is.Null);
    }

    [Test]
    public void AlternativeChoicesCanRecoverOptimalPacking()
    {
        var normal = OHsExportAsset.NativeFallback;
        var a = Asset("a");
        var b = Asset("b");
        var c = Asset("c");
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes = [
            [Choice((0, normal), (1, a), (2, b))],
            [Choice((0, normal), (1, b), (3, c))],
            [Choice((0, normal), (2, c), (3, b)), Choice((0, normal), (1, a), (2, b))]
        ];
        AssertMinimum(recipes, 2);
        AssertMinimum(recipes, 3);
    }

    [Test]
    public void SharedPackingMatchesSmallOracle()
    {
        var random = new Random(1206);
        var assets = new[] { Asset("shared-normal"), Asset("a"), Asset("b"), Asset("c") };
        var free = assets.Skip(1).Select(asset => asset.Id).ToHashSet();
        for (var sample = 0; sample < 30; sample++)
        {
            var blocks = Enumerable.Range(0, 6).Select(_ =>
            {
                var block = new int[12];
                block[0] = 1;
                for (var slot = 1; slot <= 3; slot++)
                {
                    var value = random.Next(5);
                    block[slot] = value >= 2 ? value : 0;
                }
                return block;
            }).ToArray();
            var recipes = blocks.Select(block => Choice(block.Select((value, slot) => (value, slot))
                    .Where(pair => pair.value != 0).Select(pair => (pair.slot, assets[pair.value - 1])).ToArray()))
                .Select(choice => (IReadOnlyList<IReadOnlyDictionary<OHsExportSlot, string>>)
                    new[] { choice.Slots.ToDictionary(pair => pair.Key, pair => pair.Value.Id) }).ToArray();
            var minimum = OHsExportBruteForceOracle.MinimumAudioFiles(recipes, blocks.Length, free);
            Assert.That(minimum, Is.Not.Null);
            for (var capacity = 1; capacity <= blocks.Length; capacity++)
                Assert.That(OHsExportLayoutSearch.CanPackSharedBlocks(blocks, capacity, () => { }, 5000, out _),
                    Is.EqualTo(capacity >= minimum!.Value));
        }
    }

    [Test]
    public void ExhaustedSharedProofFallsBackToExactSearch()
    {
        var recipes = LoadMutedRecipes(3);
        var result = OHsExportLayoutSearch.Find(recipes, 999, default, null, 2, sharedProofNodeBudget: 0);
        Assert.That(FileCount(result), Is.EqualTo(54));
        AssertCovers(recipes, result);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void MutedLayoutsAreStableAcrossWorkers(int mode)
    {
        var recipes = LoadMutedRecipes(mode);
        var serial = OHsExportLayoutSearch.Find(recipes, 999, default, null, 1);
        foreach (var workers in new[] { 2, 4 })
        {
            var actual = OHsExportLayoutSearch.Find(recipes.Reverse().Concat(recipes).ToArray(), 999, default, null, workers);
            Assert.That(Signature(actual), Is.EqualTo(Signature(serial)));
            AssertCovers(recipes, actual);
        }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void MutedLayoutsFinishAtProvenMinimum(int mode)
    {
        var recipes = LoadMutedRecipes(mode);
        OHsExportLayoutSearch.Find(FromMaps(CompetingMinimumMaps()), 999, default);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var layout = OHsExportLayoutSearch.Find(recipes, 999, cancellation.Token);
        watch.Stop();
        TestContext.Out.WriteLine($"Case {mode}, {FileCount(layout)} files, {watch.Elapsed.TotalMilliseconds:F1} ms");
        AssertCovers(recipes, layout);
        Assert.That(layout.Count, Is.LessThanOrEqualTo(999));
        Assert.That(FileCount(layout), Is.EqualTo(new[] { 130, 89, 96, 54 }[mode]));
        Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
    }

    private static IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> LoadMutedRecipes(int mode)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Export", "OHsMutedReuse.json");
        var matrix = JsonSerializer.Deserialize<int[][][][]>(File.ReadAllText(path))![mode];
        Assert.That(matrix, Has.Length.EqualTo(new[] { 97, 74, 76, 53 }[mode]));
        return LoadRecipes(matrix);
    }

    [Test]
    public void NativeFallbackRecipeConflictsFinishAtProvenMinimum()
    {
        var recipes = LoadNativeFallbackRecipes();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var layout = OHsExportLayoutSearch.Find(recipes, 999, cancellation.Token);
        TestContext.Out.WriteLine($"Exact native-fallback layout: {watch.ElapsedMilliseconds} ms");
        Assert.That(FileCount(layout), Is.EqualTo(37));
        AssertCovers(recipes, layout);
    }

    [Test]
    public void ConflictsAcrossDifferentSlotsProveThreeHitnormalCopies()
    {
        var hitnormal = Asset("drum-fallback");
        var first = Choice((8, hitnormal), (1, Asset("a")), (2, Asset("b")));
        var second = Choice((8, hitnormal), (1, Asset("c")), (3, Asset("d")));
        var third = Choice((8, hitnormal), (2, Asset("e")), (3, Asset("f")));
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes = [[first], [second], [third]];

        AssertMinimum(recipes, 3);
        AssertMinimum(recipes, 2);
        var result = OHsExportLayoutSearch.Find(recipes, 3, default);
        Assert.That(FileCount(result), Is.EqualTo(9));
        Assert.That(result.Count(bank => bank.ContainsKey(new("Drum", SampleType.Normal))), Is.EqualTo(3));

        int[][][] maps = [
            [[0, 2, 3, 0, 0, 0, 0, 0, 1, 0, 0, 0]],
            [[0, 4, 0, 5, 0, 0, 0, 0, 1, 0, 0, 0]],
            [[0, 0, 6, 7, 0, 0, 0, 0, 1, 0, 0, 0]]
        ];
        Assert.That(OHsExportLayoutSearch.IncompatibleCopyBound(maps, default), Is.EqualTo(3));
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(2, false)]
    public void ReuseEdgeRequiresACompatiblePairAndAPaidSlot(int mode, bool expected)
    {
        int[] left = [1, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        int[] right = [1, mode == 0 ? 3 : 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.That(OHsExportLayoutSearch.CanSharePaidSlot(left, right, id => id > (mode == 2 ? 1 : 0)),
            Is.EqualTo(expected));
    }

    [TestCase(1)]
    [TestCase(4)]
    public void ConfiguredHitnormalCopiesAndOtherFilesReachTheirCombinedMinimum(int workers)
    {
        var hitnormal = Asset("shared-soft");
        var groups = Enumerable.Range(0, 5).SelectMany(group => FromMaps(CompetingMinimumMaps(), $"group{group}-"))
            .Select(recipe => (IReadOnlyList<OHsExportRepresentation>)recipe.Select(choice =>
                Choice(choice.Slots.Select(slot => ((int)slot.Key.Type, slot.Value)).Append((4, hitnormal)).ToArray()))
                .ToArray());
        var forced = Enumerable.Range(0, 18).Select(index => (IReadOnlyList<OHsExportRepresentation>)
            new[] { Choice((4, hitnormal), (7, Asset($"whistle{index}"))) });
        var recipes = groups.Concat(forced).ToArray();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var layout = OHsExportLayoutSearch.Find(recipes, 999, cancellation.Token, null, workers);

        // The 18 conflicting whistles force 18 hitnormals. Each other group
        // needs four files and can fit into those same banks.
        Assert.That(FileCount(layout), Is.EqualTo(56));
        Assert.That(layout.Count(bank => bank.ContainsKey(new("Soft", SampleType.Normal))), Is.EqualTo(18));
        AssertCovers(recipes, layout);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void ConditionalBoundsMatchIndependentMinimum(int workers)
    {
        var random = new Random(91109);
        var assets = new[] { Asset("a"), Asset("b"), OHsExportAsset.Create([]) };
        for (var iteration = 0; iteration < 40; iteration++)
        {
            var recipes = Enumerable.Range(0, random.Next(1, 5)).Select(_ =>
                (IReadOnlyList<OHsExportRepresentation>)Enumerable.Range(0, random.Next(1, 4)).Select(_ =>
                {
                    var normalSlot = random.Next(3) * 4;
                    var additionSlot = random.Next(3) * 4 + random.Next(1, 4);
                    return Choice((normalSlot, random.Next(3) == 0 ? OHsExportAsset.NativeFallback : assets[random.Next(assets.Length)]),
                        (additionSlot, assets[random.Next(assets.Length)]));
                }).ToArray()).ToArray();
            for (var capacity = 1; capacity <= 3; capacity++) AssertMinimum(recipes, capacity, workers);
        }
    }

    [Test]
    public void CheaperAlternativeRemainsAvailable()
    {
        var a = Asset("a");
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes = [
            [Choice((0, OHsExportAsset.NativeFallback), (1, a)),
             Choice((0, OHsExportAsset.NativeFallback), (2, Asset("b")), (3, Asset("c")))],
            [Choice((0, OHsExportAsset.NativeFallback), (1, a))]
        ];
        AssertMinimum(recipes, 1);
        Assert.That(FileCount(OHsExportLayoutSearch.Find(recipes, 1, default)), Is.EqualTo(1));
    }

    [Test]
    public void OptionalIdentityIsCountedOnlyInItsCondition()
    {
        var a = Asset("a");
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes = [
            [Choice((0, OHsExportAsset.NativeFallback), (1, Asset("optional"))),
             Choice((0, OHsExportAsset.NativeFallback), (1, a))],
            [Choice((0, OHsExportAsset.NativeFallback), (1, a), (2, Asset("c")))]
        ];
        // At capacity one the optional alternative conflicts, but the reusable alternative fits.
        AssertMinimum(recipes, 1);
        Assert.That(FileCount(OHsExportLayoutSearch.Find(recipes, 1, default)), Is.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NativeMarkersAndAuthoredSilenceRetainDifferentCosts(bool customFallback)
    {
        var addition = new OHsExportVoice(100, "clap.wav", 100, "Soft", SampleType.Clap, 0);
        var silence = new OHsExportVoice(200, "zero.wav", 0, "Normal", SampleType.Normal, 0);
        var recipes = new[] {
            OHsExportRepresentations.Build([addition], default, fallbackPath: customFallback ? "normal.wav" : ""),
            OHsExportRepresentations.Build([silence], default)
        };
        AssertMinimum(recipes, 2);
        Assert.That(FileCount(OHsExportLayoutSearch.Find(recipes, 2, default)), Is.EqualTo(customFallback ? 3 : 2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ConditioningPreservesInputsAcrossOrderChangesAndCancelledRetry(bool cancelAtCandidate)
    {
        var a = Asset("a");
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes = [
            [Choice((0, OHsExportAsset.NativeFallback), (1, a)), Choice((0, Asset("normal")), (2, a))],
            [Choice((0, OHsExportAsset.NativeFallback), (1, Asset("b")))]
        ];
        var before = string.Join(';', recipes.Select(recipe => Signature(recipe.Select(choice => choice.Slots))));
        using var cancellation = new CancellationTokenSource();
        var cancelled = false;
        var progress = new InlineProgress<OHsExportProgress>(value =>
        {
            if (!cancelAtCandidate || value.Phase.Contains("files", StringComparison.Ordinal))
            { cancelled = true; cancellation.Cancel(); }
        });
        Assert.Throws<OperationCanceledException>(() => OHsExportLayoutSearch.Find(recipes, 3, cancellation.Token, progress));
        Assert.That(cancelled, Is.True);
        AssertMinimum(recipes, 3);
        var first = OHsExportLayoutSearch.Find(recipes, 3, default);
        var reordered = recipes.Reverse().Concat(recipes).ToArray();
        Assert.That(Signature(OHsExportLayoutSearch.Find(reordered, 3, default)), Is.EqualTo(Signature(first)));
        Assert.That(string.Join(';', recipes.Select(recipe => Signature(recipe.Select(choice => choice.Slots)))), Is.EqualTo(before));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void ExactSearchCanRecoverFromGreedyDeadEnd(int workers)
    {
        var recipes = FromMaps([[ [0, 2, 0] ], [ [0, 3, 1], [2, 1, 1] ],
            [ [2, 0, 1] ], [ [2, 1, 2], [2, 2, 2] ]]);
        var layout = OHsExportLayoutSearch.Find(recipes, 2, default, null, workers);
        Assert.That(FileCount(layout), Is.EqualTo(6));
        AssertCovers(recipes, layout);
        Assert.Throws<InvalidOperationException>(() => OHsExportLayoutSearch.Find(recipes, 1, default, null, workers));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void CompetingMinimaProduceStableLayout(int workers)
    {
        var recipes = FromMaps(CompetingMinimumMaps());
        var expected = OHsExportLayoutSearch.Find(recipes, 2, default, null, 1);
        var repeated = recipes.Reverse().Concat(recipes).ToArray();
        var actual = OHsExportLayoutSearch.Find(repeated, 2, default, null, workers);
        Assert.That(FileCount(actual), Is.EqualTo(4));
        Assert.That(Signature(actual), Is.EqualTo(Signature(expected)));
        AssertCovers(recipes, actual);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void ParallelProofPreservesOptimalCountWithTightCapacity(int workers)
    {
        var recipes = SplitSearchRecipes();
        var serial = OHsExportLayoutSearch.Find(recipes, 2, default, null, 1);
        var actual = OHsExportLayoutSearch.Find(recipes.Reverse().ToArray(), 2, default, null, workers);

        // The five anchor slots are needed in each of the two banks.
        Assert.That(FileCount(actual), Is.EqualTo(14));
        Assert.That(Signature(actual), Is.EqualTo(Signature(serial)));
        AssertCovers(recipes, actual);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void IndependentGroupsReachTheSumOfTheirMinima(int workers)
    {
        var recipes = Enumerable.Range(0, 5)
            .SelectMany(group => FromMaps(CompetingMinimumMaps(), $"group{group}-"))
            .Append(new[] { Choice((8, Asset("different-slot"))) }).ToArray();
        var layout = OHsExportLayoutSearch.Find(recipes, recipes.Length, default, null, workers);

        Assert.That(FileCount(layout), Is.EqualTo(21));
        Assert.That(layout.Count, Is.EqualTo(10));
        AssertCovers(recipes, layout);
    }

    internal static IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> SplitSearchRecipes()
    {
        var anchor = Enumerable.Range(3, 5).Select(slot => (slot, Asset($"anchor{slot}"))).ToArray();
        var constrained = FromMaps(CompetingMinimumMaps())
            .Select(recipe => (IReadOnlyList<OHsExportRepresentation>)recipe.Select(choice =>
                Choice(choice.Slots.Select(pair => ((int)pair.Key.Type, pair.Value)).Concat(anchor).ToArray())).ToArray());
        var subsets = Enumerable.Range(1, 12).Select(mask => (IReadOnlyList<OHsExportRepresentation>)
            new[] { Choice(anchor.Where((_, index) => (mask & (1 << index)) != 0).ToArray()) });
        return constrained.Concat(subsets).ToArray();
    }

    private static int[][][] CompetingMinimumMaps() =>
        [
            [[0, 3, 0], [3, 2, 2]],
            [[1, 0, 0]],
            [[1, 0, 2], [2, 2, 0]],
            [[1, 1, 0], [1, 2, 2]]
        ];

    private static IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> FromMaps(int[][][] maps, string prefix = "")
    {
        var assets = Enumerable.Range(1, 3).ToDictionary(id => id,
            id => new OHsExportAsset($"{prefix}asset{id}", [($"{prefix}sample{id}.wav", 100)]));
        return maps.Select(recipe => (IReadOnlyList<OHsExportRepresentation>)recipe.Select(map =>
            Choice(map.Select((id, slot) => (id, slot)).Where(entry => entry.id != 0)
                .Select(entry => (entry.slot, assets[entry.id])).ToArray())).ToArray()).ToArray();
    }

    private static OHsExportAsset Asset(string name) => OHsExportAsset.Create([($"{name}.wav", 100)]);

    private static OHsExportRepresentation Choice(params (int Slot, OHsExportAsset Asset)[] entries) =>
        new("Normal", "Normal", 0, entries.ToDictionary(entry =>
            new OHsExportSlot(new[] { "Normal", "Soft", "Drum" }[entry.Slot / 4], (SampleType)(entry.Slot % 4)), entry => entry.Asset), 0, 0);

    private static void AssertMinimum(IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes, int capacity, int workers = 1)
    {
        var maps = recipes.Select(recipe => (IReadOnlyList<IReadOnlyDictionary<OHsExportSlot, string>>)recipe.Select(choice =>
            (IReadOnlyDictionary<OHsExportSlot, string>)choice.Slots.ToDictionary(slot => slot.Key, slot => slot.Value.Id)).ToArray()).ToArray();
        var expected = OHsExportBruteForceOracle.MinimumAudioFiles(maps, capacity, new HashSet<string> { OHsExportAsset.NativeFallback.Id });
        if (expected is null)
        {
            Assert.Throws<InvalidOperationException>(() => OHsExportLayoutSearch.Find(recipes, capacity, default, null, workers));
            return;
        }
        var actual = OHsExportLayoutSearch.Find(recipes, capacity, default, null, workers);
        Assert.That(FileCount(actual), Is.EqualTo(expected.Value));
        Assert.That(actual.Count, Is.LessThanOrEqualTo(capacity));
        AssertCovers(recipes, actual);
    }

    private static string Signature(IEnumerable<IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>> banks) =>
        string.Join(';', banks.Select(bank => string.Join('|', bank.OrderBy(slot => slot.Key.Sampleset).ThenBy(slot => slot.Key.Type)
            .Select(slot => $"{slot.Key}:{slot.Value.Id}"))).Order(StringComparer.Ordinal));

    private static IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> LoadNativeFallbackRecipes()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Export", "OHsNativeFallbackReuse.json");
        var matrix = JsonSerializer.Deserialize<Dictionary<string, int[][][]>>(File.ReadAllText(path))!["Recipes"];
        Assert.That(matrix, Has.Length.EqualTo(45));
        return LoadRecipes(matrix);
    }

    private static IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> LoadRecipes(int[][][] matrix)
    {
        var assets = new Dictionary<int, OHsExportAsset>();
        return matrix.Select(recipe => (IReadOnlyList<OHsExportRepresentation>)recipe.Select(choice =>
        {
            Assert.That(choice, Has.Length.EqualTo(12));
            var slots = new Dictionary<OHsExportSlot, OHsExportAsset>();
            for (var slot = 0; slot < choice.Length; slot++)
            {
                var id = choice[slot];
                if (id == 0) continue;
                if (!assets.TryGetValue(id, out var asset))
                    assets[id] = asset = id == -1 ? OHsExportAsset.NativeFallback
                        : new($"fixture-{id:D3}", [($"sample-{id:D3}.wav", 100)]);
                slots.Add(new(new[] { "Normal", "Soft", "Drum" }[slot / 4], (SampleType)(slot % 4)), asset);
            }
            return new OHsExportRepresentation("Normal", "Normal", 0, slots, 0, 0);
        }).ToArray()).ToArray();
    }

    private static int FileCount(IEnumerable<IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>> layout) =>
        layout.Sum(bank => bank.Values.Count(asset => !asset.IsNativeFallback));

    private static void AssertCovers(IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes,
        IReadOnlyList<IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>> layout) =>
        Assert.That(recipes.All(recipe => recipe.Any(choice => layout.Any(bank =>
            choice.Slots.All(slot => bank.TryGetValue(slot.Key, out var asset) && asset.Id == slot.Value.Id)))), Is.True);
}
