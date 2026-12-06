namespace Hitbench.Services;

internal sealed partial class OHsExportLayoutSearch
{
    private bool TryProveSharedTarget(int slot, int asset, int targetFiles, int nodeBudget, out int[][]? witness)
    {
        witness = null;
        if (nodeBudget <= 0) return false;

        // These samples keep their slot constraints while their costs are priced
        // separately. Each resulting group owns all reuse of its other paid slots.
        var sharedPairs = copies.Where(entry => entry.Key.Slot % 4 == 0 && IsFile(entry.Key.Asset) && entry.Value >= 2)
            .OrderByDescending(entry => entry.Key == (slot, asset)).ThenByDescending(entry => entry.Value)
            .ThenBy(entry => entry.Key.Slot).ThenBy(entry => entry.Key.Asset)
            .Take(2).ToArray();
        var freeId = paid.Length;
        var relaxedCosts = paid.Concat(new bool[sharedPairs.Length]).ToArray();
        var relaxed = recipes.Select(recipe => recipe.Select(map =>
        {
            int[]? copy = null;
            for (var i = 0; i < sharedPairs.Length; i++)
            {
                var (sharedSlot, sharedAsset) = sharedPairs[i].Key;
                if (map[sharedSlot] == sharedAsset)
                    (copy ??= (int[])map.Clone())[sharedSlot] = freeId + i;
            }
            return copy ?? map;
        }).ToArray()).ToArray();
        var groups = CompatibleReuseGroups(relaxed, OtherFile)
            .Select(group => group.OrderBy(recipe => recipe.Length).ThenByDescending(recipe => recipe.Min(OtherCost)).ToArray())
            .ToArray();
        var floors = groups.Select(group => group.Length == 1
            ? group[0].Min(OtherCost)
            : ProveRemainingCost([group], relaxedCosts) ?? new OHsExportLayoutSearch(
                group, assets, group.Length, run, reportCandidates: false, relaxedCosts).conditionalMinimumFiles).ToArray();
        var suffix = new int[floors.Length + 1];
        for (var i = floors.Length - 1; i >= 0; i--) suffix[i] = suffix[i + 1] + floors[i];
        var copiesNeeded = sharedPairs.Sum(pair => pair.Value);
        var selected = new List<int[][]>();
        var alternatives = new List<(int Cost, int[][] Blocks)>?[groups.Length];
        int[][]? result = null;

        var exhausted = new InvalidOperationException();
        try
        {
            Combine(0, targetFiles);
        }
        catch (InvalidOperationException error) when (ReferenceEquals(error, exhausted))
        {
            witness = null;
            return false;
        }
        witness = result;
        return true;

        bool OtherFile(int id) => relaxedCosts[id];
        int OtherCost(int[] map) => map.Count(OtherFile);

        bool Visit()
        {
            run.Check();
            if (nodeBudget-- <= 0) throw exhausted;
            return true;
        }

        bool Combine(int groupIndex, int remaining)
        {
            Visit();
            if (remaining < suffix[groupIndex] + copiesNeeded) return false;
            if (groupIndex == groups.Length)
            {
                return PackRelaxed(remaining);
            }

            var group = groups[groupIndex];
            var limit = remaining - suffix[groupIndex + 1] - copiesNeeded;
            if (group.Length == 1)
            {
                foreach (var options in group[0].GroupBy(map => (Cost: OtherCost(map), Mask: SharedMask(map))))
                {
                    if (options.Key.Cost > limit) continue;
                    selected.Add(options.ToArray());
                    var found = Combine(groupIndex + 1, remaining - options.Key.Cost);
                    selected.RemoveAt(selected.Count - 1);
                    if (found) return true;
                }
                return false;
            }
            if (alternatives[groupIndex] is not { } candidates)
            {
                candidates = [];
                var maximum = targetFiles - copiesNeeded - suffix[0] + floors[groupIndex];
                Enumerate(maximum, candidates);
                candidates.Sort((left, right) => left.Cost.CompareTo(right.Cost));
                alternatives[groupIndex] = candidates;
            }

            foreach (var (cost, blocks) in candidates)
            {
                if (cost > limit) break;
                selected.AddRange(blocks.Select(block => new[] { block }));
                var found = Combine(groupIndex + 1, remaining - cost);
                selected.RemoveRange(selected.Count - blocks.Length, blocks.Length);
                if (found) return true;
            }
            return false;

            void Enumerate(int maximum, List<(int Cost, int[][] Blocks)> candidates)
            {
                if (group.Length > 30) throw exhausted;
                var choices = group.SelectMany(domain => domain).DistinctBy(MapKey).ToArray();
                // A bank splits into connected blocks when edges represent reuse
                // of other paid slots. Each block preserves that reuse and its cost.
                var union = new Dictionary<string, int[]>(StringComparer.Ordinal);
                foreach (var map in choices) Expand(map);

                var full = (1 << group.Length) - 1;
                var coveredBy = new List<(int[] Map, int Coverage, int Cost)>[group.Length];
                for (var i = 0; i < group.Length; i++) coveredBy[i] = [];
                foreach (var map in union.Values)
                {
                    var cover = 0;
                    for (var i = 0; i < group.Length; i++)
                        if (group[i].Any(choice => ContainsSlots(map, choice))) cover |= 1 << i;
                    var option = (map, cover, OtherCost(map));
                    for (var i = 0; i < group.Length; i++)
                        if ((cover & (1 << i)) != 0) coveredBy[i].Add(option);
                }

                var costs = new Dictionary<int, int> { [0] = 0 };
                var blocks = new List<int[]>();
                Collect(full, maximum);
                return;

                void Expand(int[] map)
                {
                    Visit();
                    if (OtherCost(map) > maximum || !union.TryAdd(MapKey(map), map)) return;
                    foreach (var next in choices)
                        if (!ContainsSlots(map, next) && CanSharePaidSlot(map, next, OtherFile))
                            Expand(MergeSlots(map, next));
                }

                int Minimum(int pending)
                {
                    if (costs.TryGetValue(pending, out var known)) return known;
                    Visit();
                    var first = int.TrailingZeroCount(pending);
                    var cost = coveredBy[first].Select(option => option.Cost + Minimum(pending & ~option.Coverage))
                        .DefaultIfEmpty(1_000_000).Min();
                    return costs[pending] = cost;
                }

                void Collect(int pending, int remaining)
                {
                    Visit();
                    if (pending == 0)
                    {
                        candidates.Add((maximum - remaining, blocks.ToArray()));
                        return;
                    }
                    var first = int.TrailingZeroCount(pending);
                    foreach (var (map, coverage, cost) in coveredBy[first])
                    {
                        var rest = pending & ~coverage;
                        if (cost > remaining || cost + Minimum(rest) > remaining) continue;
                        blocks.Add(map);
                        Collect(rest, remaining - cost);
                        blocks.RemoveAt(blocks.Count - 1);
                    }
                }
            }
        }

        int SharedMask(int[] block) => block.Where(id => id >= freeId)
            .Aggregate(0, (mask, id) => mask | (1 << (id - freeId)));

        bool PackRelaxed(int remaining)
        {
            var domains = selected.Where(domain => SharedMask(domain[0]) != 0).ToArray();
            var floors = new int[sharedPairs.Length];
            for (var i = 0; i < floors.Length; i++)
            {
                var id = freeId + i;
                var owners = domains.Where(domain => Array.IndexOf(domain[0], id) >= 0).ToArray();
                floors[i] = Math.Max(sharedPairs[i].Value, IncompatibleCopyBound(owners, run.Check));
            }
            if (floors.Sum() > remaining) return false;

            var status = PackDomains(domains, floors, remaining, SharedMask, Visit, out var packed);
            if (status is null) throw exhausted;
            if (status == false) return false;
            foreach (var bank in packed!)
                for (var i = 0; i < sharedPairs.Length; i++)
                {
                    var (position, value) = sharedPairs[i].Key;
                    if (bank[position] == freeId + i) bank[position] = value;
                }
            result = [.. packed!, .. selected.Where(domain => SharedMask(domain[0]) == 0).Select(domain => domain[0])];
            return true;
        }
    }

    internal static bool? CanPackSharedBlocks(int[][] blocks, int copies, Action check, int nodeBudget,
        out int[][]? packed) =>
        PackDomains(blocks.Select(block => new[] { block }).ToArray(), [0], copies, _ => 1, () =>
        {
            check();
            return nodeBudget-- > 0;
        }, out packed);

    private static bool? PackDomains(int[][][] domains, int[] floors, int remaining, Func<int[], int> maskOf,
        Func<bool> visit, out int[][]? packed)
    {
        packed = null;
        var count = domains.Length;
        var options = domains.SelectMany(domain => domain).ToArray();
        if (options.Length > 128) return null;

        var bits = Enumerable.Range(0, options.Length).Select(i => (UInt128)1 << i).ToArray();
        var masks = domains.Select(domain => maskOf(domain[0])).ToArray();
        var conflict = options.Select(block => Enumerable.Range(0, options.Length)
            .Where(i => !CanShareBank(block, options[i])).Aggregate((UInt128)0, (bitsSoFar, i) => bitsSoFar | bits[i])).ToArray();
        var offset = 0;
        var indices = domains.Select(domain =>
        {
            var start = offset;
            offset += domain.Length;
            return Enumerable.Range(start, domain.Length).ToArray();
        }).ToArray();
        var domainBits = indices.Select(ids => ids.Aggregate((UInt128)0, (mask, i) => mask | bits[i])).ToArray();
        var order = Enumerable.Range(0, count).OrderBy(i => indices[i].Length)
            .ThenByDescending(i => indices[i].Min(index => UInt128.PopCount(conflict[index]))).ToArray();
        var banks = new (UInt128 Conflict, int Mask, int[] Map)[count];
        var usedCopies = new int[floors.Length];
        var rejected = new HashSet<string>(StringComparer.Ordinal);
        int[][]? result = null;
        var all = bits.Aggregate((UInt128)0, (a, b) => a | b);
        var status = Place(all, 0);
        packed = result;
        return status;

        bool? Place(UInt128 pending, int used)
        {
            if (!visit()) return null;
            if (pending == 0)
            {
                result = banks.Take(used).Select(bank => (int[])bank.Map.Clone()).ToArray();
                return true;
            }

            var spare = remaining;
            for (var i = 0; i < floors.Length; i++) spare -= Math.Max(usedCopies[i], floors[i]);
            var freeMask = 0;
            for (var i = 0; i < floors.Length; i++)
                if (usedCopies[i] < floors[i]) freeMask |= 1 << i;

            var key = pending.ToString("X") + ":" + string.Join(',', banks.Take(used)
                .Select(bank => (bank.Conflict & pending).ToString("X") + "." + bank.Mask)
                .Order(StringComparer.Ordinal));
            if (!rejected.Add(key)) return false;

            var next = -1;
            var fewest = int.MaxValue;
            foreach (var vertex in order)
            {
                if ((pending & domainBits[vertex]) == 0) continue;
                var mask = masks[vertex] & ~freeMask;
                var placements = int.PopCount(mask) <= spare ? indices[vertex].Length : 0;
                for (var bank = 0; bank < used; bank++)
                    if (int.PopCount(mask & ~banks[bank].Mask) <= spare)
                        placements += (int)UInt128.PopCount(domainBits[vertex] & ~banks[bank].Conflict);
                if (placements == 0) return false;
                if (placements >= fewest) continue;
                next = vertex;
                fewest = placements;
            }

            pending ^= domainBits[next];
            var seen = new HashSet<(UInt128 Prior, UInt128 Added, int Mask)>();
            var choices = Enumerable.Range(0, used + 1)
                .OrderBy(bank => int.PopCount(masks[next] & ~(bank == used ? 0 : banks[bank].Mask)));
            foreach (var bank in choices)
            foreach (var option in indices[next])
            {
                var prior = bank < used ? banks[bank] : default;
                if ((prior.Conflict & bits[option]) != 0 ||
                    !seen.Add((prior.Conflict & pending, conflict[option] & pending, prior.Mask))) continue;
                var added = masks[next] & ~prior.Mask;
                if (int.PopCount(added & ~freeMask) > spare) continue;
                for (var i = 0; i < floors.Length; i++)
                    if ((added & (1 << i)) != 0) usedCopies[i]++;
                banks[bank] = (prior.Conflict | conflict[option], prior.Mask | masks[next],
                    bank == used ? options[option] : MergeSlots(prior.Map!, options[option]));
                var status = Place(pending, Math.Max(used, bank + 1));
                if (status != false) return status;
                banks[bank] = prior;
                for (var i = 0; i < floors.Length; i++)
                    if ((added & (1 << i)) != 0) usedCopies[i]--;
            }
            return false;
        }
    }
}
