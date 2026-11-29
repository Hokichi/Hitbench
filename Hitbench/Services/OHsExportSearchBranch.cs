using Hitbench.Resources.DataModels;

namespace Hitbench.Services;

internal sealed class OHsExportSearchBranch
{
    private const int SlotCount = OHsExportLayoutSearch.SlotCount;
    private readonly int capacity;
    private readonly bool[] paid;
    private readonly int[,] requiredCopies;
    private readonly int[,] slotCopies;
    private readonly bool[] requiredAssets;
    private readonly int[] assetCopies;
    private readonly List<int[]> banks = [];
    private int missing;
    private int files;

    internal OHsExportSearchBranch(int[][] initialBanks, int capacity, OHsExportAsset[] assets,
        Dictionary<(int Slot, int Asset), int> copies, HashSet<int> flexible)
    {
        this.capacity = capacity;
        paid = [false, .. assets.Select(asset => !asset.IsNativeFallback)];
        requiredCopies = new int[SlotCount, paid.Length];
        slotCopies = new int[SlotCount, paid.Length];
        requiredAssets = new bool[paid.Length];
        assetCopies = new int[paid.Length];

        foreach (var ((slot, asset), count) in copies)
        {
            if (!paid[asset]) continue;
            requiredCopies[slot, asset] = count;
            missing += count;
        }
        foreach (var asset in flexible)
        {
            if (!paid[asset]) continue;
            requiredAssets[asset] = true;
            missing++;
        }
        foreach (var bank in initialBanks) Apply(banks.Count, bank);
    }

    internal int PlacementCount => banks.Count < capacity ? banks.Count + 1 : banks.Count;
    internal int MinimumFiles => files + missing;
    internal (int Files, int[][] Banks) Snapshot() => (files, banks.ToArray());
    internal string Key() => string.Join(';', banks.Select(bank => string.Join(',', bank)).Order(StringComparer.Ordinal));

    internal bool Covers(int[][] recipe)
    {
        foreach (var map in recipe)
        {
            foreach (var bank in banks)
            {
                var slot = 0;
                while (slot < SlotCount && (map[slot] == 0 || bank[slot] == map[slot])) slot++;
                if (slot == SlotCount) return true;
            }
        }
        return false;
    }

    internal int PlacementCost(int index, int[] map, int limit)
    {
        var bank = index == banks.Count ? null : banks[index];
        var added = 0;
        var unavoidable = MinimumFiles;
        for (var slot = 0; slot < SlotCount; slot++)
        {
            var asset = map[slot];
            if (asset == 0) continue;
            var existing = bank?[slot] ?? 0;
            if (existing == asset) continue;
            if (existing != 0) return -1;
            if (!paid[asset]) continue;

            added++;
            if (slotCopies[slot, asset] < requiredCopies[slot, asset]) continue;
            if (requiredAssets[asset] && assetCopies[asset] == 0 && Array.IndexOf(map, asset) == slot) continue;
            if (++unavoidable > limit) return -1;
        }
        return added;
    }

    internal int[]? Apply(int index, int[] map)
    {
        var previous = index == banks.Count ? null : banks[index];
        var next = previous is null ? new int[SlotCount] : (int[])previous.Clone();
        for (var slot = 0; slot < SlotCount; slot++)
        {
            var asset = map[slot];
            if (asset == 0 || next[slot] != 0) continue;
            next[slot] = asset;
            if (!paid[asset]) continue;

            files++;
            if (slotCopies[slot, asset]++ < requiredCopies[slot, asset]) missing--;
            if (assetCopies[asset]++ == 0 && requiredAssets[asset]) missing--;
        }
        if (previous is null) banks.Add(next);
        else banks[index] = next;
        return previous;
    }

    internal void Undo(int index, int[]? previous)
    {
        var current = banks[index];
        for (var slot = 0; slot < SlotCount; slot++)
        {
            var asset = current[slot];
            if (!paid[asset] || previous?[slot] == asset) continue;

            files--;
            if (--slotCopies[slot, asset] < requiredCopies[slot, asset]) missing++;
            if (--assetCopies[asset] == 0 && requiredAssets[asset]) missing++;
        }
        if (previous is null) banks.RemoveAt(index);
        else banks[index] = previous;
    }
}
