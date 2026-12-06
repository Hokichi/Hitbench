namespace Hitbench.Services;

internal sealed partial class OHsExportLayoutSearch
{
    private bool ImproveProofWithSharedHitnormal(int nodeBudget)
    {
        // A hitnormal shared by many recipes can connect components whose other
        // files barely interact. Price that one slot separately as a lower bound.
        var pair = copies.Where(entry => entry.Key.Slot % 4 == 0 && IsFile(entry.Key.Asset) && entry.Value >= 8)
            .OrderByDescending(entry => entry.Value).FirstOrDefault();
        if (pair.Value == 0 || best is null) return false;

        var (slot, asset) = pair.Key;
        var freeId = paid.Length;
        var relaxed = recipes.Select(recipe => recipe.Select(map =>
        {
            if (map[slot] != asset) return map;
            var copy = (int[])map.Clone();
            copy[slot] = freeId;
            return copy;
        }).ToArray()).ToArray();
        var groups = CompatibleReuseGroups(relaxed, id => id != freeId && IsFile(id));
        if (groups.Length == 1 || groups[0].Length > 40 || groups[0].Length * 2 > recipes.Length) return false;

        var remainingCost = ProveRemainingCost(groups, [.. paid, false]);
        if (remainingCost is null) return CompleteSharedProof();
        conditionalMinimumFiles = Math.Max(conditionalMinimumFiles, remainingCost.Value + pair.Value);
        if (best.Value.Files == conditionalMinimumFiles) return true;

        // Try deterministic seed orders and repack each valid layout to reuse the
        // shared hitnormal. The relaxed bound never substitutes for a real layout.
        var initial = best.Value.Banks;
        for (var trial = -1; trial < 24; trial++)
        {
            run.Check();
            int[][] banks;
            if (trial < 0)
            {
                banks = initial;
            }
            else
            {
                var random = new Random(trial);
                var order = recipes.OrderBy(_ => random.Next())
                    .Select(recipe => recipe.OrderBy(_ => random.Next()).ToArray()).ToArray();
                if (Seed(CreateBranch([]), order) is not { } candidate) continue;
                banks = candidate.Banks;
                Save(candidate);
            }
            if (best.Value.Files == conditionalMinimumFiles) return true;
            Save(RepackSharedHitnormal(banks, slot, asset));
            if (best.Value.Files == conditionalMinimumFiles) return true;
        }
        return CompleteSharedProof();

        bool CompleteSharedProof()
        {
            while (best!.Value.Files > conditionalMinimumFiles)
            {
                var goal = best.Value.Files - 1;
                if (!TryProveSharedTarget(slot, asset, goal, nodeBudget, out var witness)) return false;
                if (witness is null)
                {
                    conditionalMinimumFiles = goal + 1;
                    return true;
                }
                var fileCount = witness.Sum(Count);
                if (fileCount > goal || witness.Length > capacity ||
                    recipes.Any(recipe => !recipe.Any(map => witness.Any(bank => ContainsSlots(bank, map)))))
                    throw new InvalidOperationException("The shared sample proof produced an invalid layout.");
                Save((fileCount, witness));
            }
            return true;
        }
    }

    private int? ProveRemainingCost(int[][][][] groups, bool[] relaxedCosts)
    {
        var nodesLeft = 8192;
        var budgetExhausted = new OperationCanceledException();
        var cost = 0;
        try
        {
            foreach (var group in groups)
            {
                run.Check();
                if (group.Length == 1)
                {
                    cost += group[0].Min(map => map.Count(id => relaxedCosts[id]));
                    continue;
                }
                var proof = new OHsExportLayoutSearch(group, assets, group.Length, run,
                    reportCandidates: false, relaxedCosts, CountNode);
                if (proof.Seed(proof.CreateBranch([])) is { } seed) proof.Save(seed);
                if (proof.best?.Files != proof.conditionalMinimumFiles) proof.ProveMinimum(1);
                cost += proof.best!.Value.Files;
            }
        }
        catch (OperationCanceledException error) when (ReferenceEquals(error, budgetExhausted))
        {
            return null;
        }
        return cost;

        void CountNode()
        {
            if (--nodesLeft < 0) throw budgetExhausted;
        }
    }

    private (int Files, int[][] Banks) RepackSharedHitnormal(int[][] banks, int slot, int asset)
    {
        var assigned = banks.Select(_ => new List<int[]>()).ToArray();
        foreach (var recipe in recipes)
        {
            run.Check();
            var bank = 0;
            for (; bank < banks.Length; bank++)
            {
                var choice = recipe.FirstOrDefault(map => ContainsSlots(banks[bank], map));
                if (choice is null) continue;
                assigned[bank].Add(choice);
                break;
            }
            if (bank == banks.Length)
                throw new InvalidOperationException("Cannot repack a layout that leaves an export recipe uncovered.");
        }

        // Keep the sources that shared another physical file in the same bank.
        // Splitting the other choices allows them to reuse the hitnormal elsewhere.
        foreach (var group in assigned)
        {
            for (var left = 0; left < group.Count; left++)
            {
                for (var right = left + 1; right < group.Count; right++)
                {
                    if (!SharesOtherFile(group[left], group[right])) continue;
                    group[left] = MergeSlots(group[left], group[right]);
                    group.RemoveAt(right);
                    right = left;
                }
            }
        }

        var blocks = assigned.SelectMany(group => group).ToArray();
        var shared = blocks.Where(map => map[slot] == asset).ToArray();
        var packed = new List<int[]>();
        var neighbors = shared.Select(map => shared.Select((other, index) => (other, index))
            .Where(pair => !CanShareBank(map, pair.other)).Select(pair => pair.index).ToArray()).ToArray();
        var placements = Enumerable.Repeat(-1, shared.Length).ToArray();
        for (var placed = 0; placed < shared.Length; placed++)
        {
            run.Check();
            var next = Enumerable.Range(0, shared.Length).Where(index => placements[index] < 0)
                .OrderByDescending(index => neighbors[index].Select(other => placements[other]).Where(bank => bank >= 0).Distinct().Count())
                .ThenByDescending(index => neighbors[index].Length).First();
            placements[next] = Pack(shared[next]);
        }
        foreach (var block in blocks.Where(map => map[slot] != asset)) Pack(block);
        return (packed.Sum(Count), packed.ToArray());

        int Pack(int[] map)
        {
            var bank = packed.FindIndex(other => CanShareBank(other, map));
            if (bank < 0)
            {
                bank = packed.Count;
                packed.Add(map);
            }
            else packed[bank] = MergeSlots(packed[bank], map);
            return bank;
        }

        bool SharesOtherFile(int[] left, int[] right)
        {
            for (var index = 0; index < SlotCount; index++)
            {
                var id = left[index];
                if (id == right[index] && IsFile(id) && (index != slot || id != asset)) return true;
            }
            return false;
        }
    }

    private static bool ContainsSlots(int[] bank, int[] map)
    {
        for (var slot = 0; slot < SlotCount; slot++)
            if (map[slot] != 0 && map[slot] != bank[slot]) return false;
        return true;
    }

    private static int[] MergeSlots(int[] left, int[] right)
    {
        var merged = (int[])left.Clone();
        for (var slot = 0; slot < SlotCount; slot++)
            if (merged[slot] == 0) merged[slot] = right[slot];
        return merged;
    }
}
