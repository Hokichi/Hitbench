using System.Collections.ObjectModel;
using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services;

internal sealed partial class OHsExportLayoutSearch
{
    private const string IndexRangeError = "The selected custom sample index range cannot represent this arrangement.";
    private static readonly string[] Sets = ["Normal", "Soft", "Drum"];
    internal const int SlotCount = 12;
    private const int DefaultWorkers = 2;
    private const int WorkerLimit = 4;
    private const int ParallelRecipeThreshold = 16;
    private const int CacheCharacterLimit = 2_000_000;
    private const int CacheEntryLimit = 8192;
    private readonly int[][][] recipes;
    private readonly OHsExportAsset[] assets;
    private readonly bool[] paid;
    private readonly Action? visitProofNode;
    private readonly int capacity;
    private readonly OHsExportSearchRun run;
    private readonly bool reportCandidates;
    private readonly Dictionary<(int Slot, int Asset), int> copies;
    private readonly HashSet<int> flexible = [];
    private readonly int minimumBanks;
    private int conditionalMinimumFiles;
    private (int Files, int[][] Banks)? best;
    private int target = int.MaxValue;
    private readonly object candidateGate = new();

    private static (OHsExportAsset[] Assets, int[][][] Recipes) Normalize(
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> input, OHsExportSearchRun run)
    {
        var assets = input.SelectMany(recipe =>
        {
            run.Check();
            return recipe;
        }).SelectMany(recipe => recipe.Slots.Values).DistinctBy(asset => asset.Id)
            .OrderBy(asset => asset.Id, StringComparer.Ordinal).ToArray();
        var ids = assets.Select((a, i) => (a.Id, Index: i + 1)).ToDictionary(p => p.Id, p => p.Index, StringComparer.Ordinal);
        var distinct = new SortedDictionary<string, int[][]>(StringComparer.Ordinal);
        foreach (var recipe in input)
        {
            run.Check();
            var choices = recipe.Select(c =>
            {
                run.Check();
                var map = new int[SlotCount];
                foreach (var pair in c.Slots) map[Array.IndexOf(Sets, pair.Key.Sampleset) * 4 + (int)pair.Key.Type] = ids[pair.Value.Id];
                return map;
            }).DistinctBy(MapKey).OrderBy(MapKey, StringComparer.Ordinal).ToArray();
            distinct.TryAdd(string.Join('|', choices.Select(MapKey)), choices);
        }
        return (assets, distinct.Values.ToArray());
    }

    private OHsExportLayoutSearch(int[][][] recipes, OHsExportAsset[] assets, int capacity,
        OHsExportSearchRun run, bool reportCandidates, bool[]? paid = null, Action? visitProofNode = null)
    {
        this.recipes = recipes;
        this.assets = assets;
        this.paid = paid ?? [false, .. assets.Select(asset => !asset.IsNativeFallback)];
        this.visitProofNode = visitProofNode;
        this.capacity = capacity;
        this.run = run;
        this.reportCandidates = reportCandidates;
        var forced = new List<int[]>();
        foreach (var recipe in recipes)
        {
            run.Check();
            var common = (int[])recipe[0].Clone();
            var required = recipe[0].Where(id => id != 0).ToHashSet();
            foreach (var choice in recipe.Skip(1))
            {
                run.Check();
                for (var s = 0; s < SlotCount; s++) if (common[s] != choice[s]) common[s] = 0;
                required.IntersectWith(choice.Where(id => id != 0));
            }
            forced.Add(common);
            flexible.UnionWith(required);
        }
        copies = BuildCopyRequirements(forced);
        foreach (var (slot, asset) in copies.Keys.ToArray())
        {
            run.Check();
            if (!IsFile(asset)) continue;
            var domains = Enumerable.Range(0, recipes.Length)
                .Where(index => forced[index][slot] == asset).Select(index => recipes[index]).ToArray();
            copies[(slot, asset)] = Math.Max(copies[(slot, asset)], IncompatibleCopyBound(domains, run.Check));
        }
        if (copies.Keys.GroupBy(p => p.Slot).Any(g => g.Count() > capacity)) throw new InvalidOperationException(IndexRangeError);
        conditionalMinimumFiles = ComputeConditionalMinimumFiles(forced, flexible);
        flexible.ExceptWith(copies.Keys.Select(p => p.Asset));
        minimumBanks = copies.GroupBy(p => p.Key.Slot).Select(g => g.Sum(p => p.Value)).DefaultIfEmpty(recipes.Length == 0 ? 0 : 1).Max();
    }

    private Dictionary<(int Slot, int Asset), int> BuildCopyRequirements(IReadOnlyList<int[]> forced)
    {
        var result = new Dictionary<(int Slot, int Asset), int>();
        var pairs = forced.SelectMany(m => m.Select((id, slot) => (Slot: slot, Asset: id)))
            .Where(p => p.Asset != 0).Distinct();
        foreach (var pair in pairs)
        {
            run.Check();
            var together = forced.Where(m => m[pair.Slot] == pair.Asset).ToArray();
            var required = 1;
            // Different mandatory identities in another slot cannot share a bank,
            // so this identity needs at least that many physical copies too.
            for (var s = 0; s < SlotCount; s++)
                required = Math.Max(required, together.Select(m => m[s]).Where(id => id != 0).Distinct().Count());
            result[pair] = required;
        }
        return result;
    }

    private int RequiredFileBound(IReadOnlyList<int[]> forced, IReadOnlyCollection<int> required)
    {
        var requirements = BuildCopyRequirements(forced);
        var fixedAssets = requirements.Keys.Select(p => p.Asset).ToHashSet();
        return requirements.Where(p => IsFile(p.Key.Asset))
            .Sum(p => Math.Max(p.Value, copies.GetValueOrDefault(p.Key))) +
            required.Count(id => IsFile(id) && !fixedAssets.Contains(id));
    }

    private int ComputeConditionalMinimumFiles(IReadOnlyList<int[]> common, IReadOnlyCollection<int> required)
    {
        var lowerBound = Math.Max(recipes.Select(recipe => recipe.Min(Count)).DefaultIfEmpty().Max(), RequiredFileBound(common, required));
        for (var i = 0; i < recipes.Length; i++)
        {
            run.Check();
            if (recipes[i].Length == 1) continue;
            var forced = common.ToArray();
            var minimum = int.MaxValue;
            foreach (var choice in recipes[i])
            {
                run.Check();
                forced[i] = choice;
                var identities = required.Concat(choice.Where(id => id != 0)).ToHashSet();
                minimum = Math.Min(minimum, RequiredFileBound(forced, identities));
            }
            // A completion realizes some alternative of every recipe. The minimum
            // bound over its alternatives is therefore a necessary global floor.
            lowerBound = Math.Max(lowerBound, minimum);
        }
        return lowerBound;
    }

    internal static IReadOnlyList<IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>> Find(
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes, int capacity, CancellationToken token,
        IProgress<OHsExportProgress>? progress = null)
        => Find(recipes, capacity, token, progress, DefaultWorkers);

    internal static IReadOnlyList<IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>> Find(
        IReadOnlyList<IReadOnlyList<OHsExportRepresentation>> recipes, int capacity, CancellationToken token,
        IProgress<OHsExportProgress>? progress, int maxWorkers, int sharedProofNodeBudget = 200_000)
    {
        token.ThrowIfCancellationRequested();
        if (capacity is < 1 or > 999) throw new ArgumentOutOfRangeException(nameof(capacity));
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWorkers, 1);
        using var run = new OHsExportSearchRun(token, progress);
        run.Report();
        var input = Normalize(recipes, run);
        var search = new OHsExportLayoutSearch(input.Recipes, input.Assets, capacity, run, reportCandidates: true);
        var workers = Math.Min(Math.Min(maxWorkers, WorkerLimit), Environment.ProcessorCount);
        var solution = search.Solve(workers, sharedProofNodeBudget: sharedProofNodeBudget);
        run.Check();
        var result = search.Snapshot(solution.Banks);
        token.ThrowIfCancellationRequested();
        return result;
    }

    private (int Files, int[][] Banks) Solve(int workers, bool splitComponents = true, int sharedProofNodeBudget = 200_000)
    {
        if (minimumBanks > capacity) throw new InvalidOperationException(IndexRangeError);

        var branch = CreateBranch([]);
        var seed = Seed(branch);
        if (seed is { } candidate) Save(candidate);
        if (best is { } known && known.Files == conditionalMinimumFiles) return known;

        if (splitComponents && recipes.Length >= ParallelRecipeThreshold && recipes.Length <= capacity)
        {
            // A large component can exhaust the ordinary split before a repeated
            // hitnormal's separate cost has had a chance to tighten the proof.
            var groups = CompatibleReuseGroups();
            if (groups[0].Length * 2 > recipes.Length && ImproveProofWithSharedHitnormal(sharedProofNodeBudget))
                return best!.Value;
            if (groups.Length > 1)
            {
                var independent = SolveIndependentComponents(workers, groups);
                if (best is { } incumbent && incumbent.Files == independent.Files) return incumbent;
                Save(independent);
                return independent;
            }
        }

        var initial = best;
        ProveMinimum(workers);
        var optimum = best ?? throw new InvalidOperationException(IndexRangeError);
        if (initial is { } original && original.Files == optimum.Files) return original;

        // The proof may finish in different orders. Use the same traversal to select
        // the returned layout at every worker count.
        (int Files, int[][] Banks)? stable = null;
        Search(CreateBranch([]), () => optimum.Files, () => stable.HasValue,
            result => stable = result);
        return stable ?? throw new InvalidOperationException("Unable to recover the proven sample layout.");
    }

    private OHsExportSearchBranch CreateBranch(int[][] banks)
        => new(banks, capacity, paid, copies, flexible);

    private bool IsFile(int id) => paid[id];
    private int Count(int[] map) => map.Count(IsFile);
    private static string MapKey(int[] map) => string.Join(',', map);

    private void Save((int Files, int[][] Banks) candidate)
    {
        lock (candidateGate)
        {
            if (best is { } current && current.Files <= candidate.Files) return;
            best = candidate;
            Volatile.Write(ref target, candidate.Files - 1);
        }
        if (reportCandidates) run.Improve(candidate.Files);
    }

    private (int Files, int[][] Banks)? Seed(OHsExportSearchBranch branch, int[][][]? order = null)
    {
        while (true)
        {
            var options = Options(branch, int.MaxValue, out var complete, order);
            if (complete) return branch.Snapshot();
            if (options.Count == 0) return null;
            branch.Apply(options[0].Bank, options[0].Map);
        }
    }

    private List<(int Bank, int[] Map, int Added)> Options(OHsExportSearchBranch branch, int limit, out bool complete, int[][][]? order = null)
    {
        complete = true;
        List<(int Bank, int[] Map, int Added)>? selected = null;
        var selectedSize = -1;
        foreach (var recipe in order ?? recipes)
        {
            run.Check();
            if (branch.Covers(recipe)) continue;

            complete = false;
            var options = new List<(int Bank, int[] Map, int Added)>();
            var minimumSize = int.MaxValue;
            foreach (var map in recipe)
            {
                run.Check();
                minimumSize = Math.Min(minimumSize, Count(map));
                for (var bank = 0; bank < branch.PlacementCount; bank++)
                {
                    var added = branch.PlacementCost(bank, map, limit);
                    if (added >= 0) options.Add((bank, map, added));
                }
            }
            if (options.Count == 0) return options;
            if (selected is null || options.Count < selected.Count ||
                options.Count == selected.Count && minimumSize > selectedSize)
            {
                selected = options;
                selectedSize = minimumSize;
            }
        }
        return selected?.OrderBy(option => option.Added).ThenBy(option => option.Bank).ToList() ?? [];
    }

    private void Search(OHsExportSearchBranch branch, Func<int> limit, Func<bool> stop,
        Action<(int Files, int[][] Banks)> accept, Func<OHsExportSearchBranch, bool>? donate = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var cachedCharacters = 0;
        var stack = new Stack<(List<(int Bank, int[] Map, int Added)> Options, int Next, int Bank, int[]? Previous)>();
        if (!Visit(-1, null)) return;

        while (!stop() && stack.TryPop(out var frame))
        {
            run.Check();
            if (frame.Next == frame.Options.Count)
            {
                if (frame.Bank >= 0) branch.Undo(frame.Bank, frame.Previous);
                continue;
            }
            stack.Push((frame.Options, frame.Next + 1, frame.Bank, frame.Previous));
            var option = frame.Options[frame.Next];
            if (branch.PlacementCost(option.Bank, option.Map, limit()) < 0) continue;

            var previous = branch.Apply(option.Bank, option.Map);
            // Keep the first child local to explore the cheapest option immediately.
            if ((frame.Next > 0 && donate?.Invoke(branch) == true) || !Visit(option.Bank, previous))
                branch.Undo(option.Bank, previous);
        }

        bool Visit(int bank, int[]? previous)
        {
            run.Check();
            var currentLimit = limit();
            if (Math.Max(conditionalMinimumFiles, branch.MinimumFiles) > currentLimit) return false;
            visitProofNode?.Invoke();
            var key = branch.Key();
            if (seen.Count == CacheEntryLimit || cachedCharacters + key.Length > CacheCharacterLimit)
            {
                seen.Clear();
                cachedCharacters = 0;
            }
            if (!seen.Add(key)) return false;
            cachedCharacters += key.Length;

            var options = Options(branch, currentLimit, out var complete);
            if (complete)
            {
                accept(branch.Snapshot());
                return false;
            }
            if (options.Count == 0) return false;
            stack.Push((options, 0, bank, previous));
            return true;
        }
    }

    private IReadOnlyList<IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>> Snapshot(int[][] banks)
    {
        return Array.AsReadOnly(banks.OrderBy(MapKey, StringComparer.Ordinal).Select(map =>
        {
            var slots = new Dictionary<OHsExportSlot, OHsExportAsset>();
            for (var slot = 0; slot < SlotCount; slot++)
                if (map[slot] != 0) slots.Add(new(Sets[slot / 4], (SampleType)(slot % 4)), assets[map[slot] - 1]);
            return (IReadOnlyDictionary<OHsExportSlot, OHsExportAsset>)new ReadOnlyDictionary<OHsExportSlot, OHsExportAsset>(slots);
        }).ToArray());
    }
}
