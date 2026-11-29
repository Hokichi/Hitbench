namespace Hitbench.Services;

internal sealed partial class OHsExportLayoutSearch
{
    private (int Files, int[][] Banks)? SolveIndependentComponents(int workers)
    {
        var parents = Enumerable.Range(0, recipes.Length).ToArray();
        var owners = new Dictionary<(int Slot, int Asset), int>();
        for (var recipe = 0; recipe < recipes.Length; recipe++)
        {
            run.Check();
            foreach (var map in recipes[recipe])
            {
                for (var slot = 0; slot < SlotCount; slot++)
                {
                    var asset = map[slot];
                    if (!IsFile(asset)) continue;
                    if (owners.TryAdd((slot, asset), recipe)) continue;
                    parents[Root(recipe)] = Root(owners[(slot, asset)]);
                }
            }
        }

        // Two components can share a bank but cannot share a paid slot. Splitting
        // by component preserves cost. One bank per recipe fits in the index range,
        // so the independent optima can always be combined within capacity.
        var groups = Enumerable.Range(0, recipes.Length).GroupBy(Root)
            .Select(group => group.Select(index => recipes[index]).ToArray())
            .OrderByDescending(group => group.Length).ToArray();
        if (groups.Length == 1) return null;

        var layouts = new (int Files, int[][] Banks)[groups.Length];
        var next = -1;
        run.RunWorkers(Math.Min(workers, groups.Count(group => group.Length > 1) + 1), () =>
        {
            while (true)
            {
                run.Check();
                var index = Interlocked.Increment(ref next);
                if (index >= groups.Length) break;
                var group = groups[index];
                if (group.Length == 1)
                {
                    var map = group[0].MinBy(Count)!;
                    layouts[index] = (Count(map), [map]);
                    continue;
                }
                layouts[index] = new OHsExportLayoutSearch(group, assets, group.Length, run, reportCandidates: false)
                    .Solve(1, splitComponents: false);
            }
        });

        // Recover index reuse across components by packing compatible banks.
        // Every merge retains the proven file count and each recipe's slots.
        var packed = CreateBranch([]);
        foreach (var map in layouts.SelectMany(layout => layout.Banks))
        {
            run.Check();
            var cost = Count(map);
            var index = 0;
            while (packed.PlacementCost(index, map, int.MaxValue) != cost) index++;
            packed.Apply(index, map);
        }
        return packed.Snapshot();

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

    private void ProveMinimum(int workers)
    {
        int Target() => Volatile.Read(ref target);
        bool Proven() => Target() < conditionalMinimumFiles;

        if (workers == 1 || recipes.Length < ParallelRecipeThreshold)
        {
            Search(CreateBranch([]), Target, Proven, Save);
            return;
        }

        // Pending counts both queued and in-flight branches. Increment before
        // publishing donated work so an empty queue cannot end the proof early.
        using var queue = new System.Collections.Concurrent.BlockingCollection<int[][]>(workers * 4);
        queue.Add([]);
        var pending = 1;
        run.RunWorkers(workers, () =>
        {
            foreach (var banks in queue.GetConsumingEnumerable(run.Token))
            {
                if (!Proven()) Search(CreateBranch(banks), Target, Proven, Save, Donate);
                if (Interlocked.Decrement(ref pending) == 0) queue.CompleteAdding();
            }
        });

        bool Donate(OHsExportSearchBranch branch)
        {
            if (run.Token.IsCancellationRequested || queue.Count >= queue.BoundedCapacity) return false;
            Interlocked.Increment(ref pending);
            if (queue.TryAdd(branch.Snapshot().Banks)) return true;
            Interlocked.Decrement(ref pending);
            return false;
        }
    }
}
