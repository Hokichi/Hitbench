namespace Hitbench.Services;

internal sealed partial class OHsExportLayoutSearch
{
    private static bool CanShareBank(int[] left, int[] right)
    {
        for (var slot = 0; slot < SlotCount; slot++)
            if (left[slot] != 0 && right[slot] != 0 && left[slot] != right[slot]) return false;
        return true;
    }

    internal static bool CanSharePaidSlot(int[] left, int[] right, Func<int, bool> isPaid)
    {
        if (!CanShareBank(left, right)) return false;
        for (var slot = 0; slot < SlotCount; slot++)
            if (left[slot] == right[slot] && isPaid(left[slot])) return true;
        return false;
    }

    internal static int IncompatibleCopyBound(IReadOnlyList<int[][]> domains, Action? check)
    {
        var count = domains.Count;
        if (count < 2) return count;

        var conflicts = new bool[count, count];
        var degrees = new int[count];
        for (var left = 0; left < count; left++)
        {
            check?.Invoke();
            for (var right = 0; right < left; right++)
            {
                if (domains[left].Any(a => domains[right].Any(b => CanShareBank(a, b)))) continue;
                conflicts[left, right] = conflicts[right, left] = true;
                degrees[left]++;
                degrees[right]++;
            }
        }

        // Each selected recipe is incompatible with every other one in this group.
        // A greedy group is sufficient for a sound lower bound.
        var group = new List<int>();
        foreach (var index in Enumerable.Range(0, count).OrderByDescending(i => degrees[i]))
            if (group.All(member => conflicts[index, member])) group.Add(index);
        return group.Count;
    }

    private int[][][][] CompatibleReuseGroups(int[][][]? domains = null, Func<int, bool>? isPaid = null)
    {
        domains ??= recipes;
        isPaid ??= IsFile;
        var parents = Enumerable.Range(0, domains.Length).ToArray();
        var owners = new Dictionary<(int Slot, int Asset), List<int>>();
        for (var recipe = 0; recipe < domains.Length; recipe++)
        {
            run.Check();
            var paid = domains[recipe].SelectMany(map => map.Select((asset, slot) => (Slot: slot, Asset: asset)))
                .Where(pair => isPaid(pair.Asset)).Distinct();
            foreach (var pair in paid)
            {
                if (!owners.TryGetValue(pair, out var others))
                    owners.Add(pair, others = []);
                foreach (var other in others)
                {
                    var left = Root(recipe);
                    var right = Root(other);
                    if (left != right && domains[recipe].Any(a => domains[other].Any(b => CanSharePaidSlot(a, b, isPaid))))
                        parents[left] = right;
                }
                others.Add(recipe);
            }
        }

        return Enumerable.Range(0, domains.Length).GroupBy(Root)
            .Select(group => group.Select(index => domains[index]).ToArray())
            .OrderByDescending(group => group.Length).ToArray();

        int Root(int index)
        {
            while (parents[index] != index)
            {
                parents[index] = parents[parents[index]];
                index = parents[index];
            }
            return index;
        }
    }
}
