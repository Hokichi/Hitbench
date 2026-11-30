namespace Hitbench.Services;

internal sealed partial class OHsExportLayoutSearch
{
    private (int Files, int[][] Banks) SolveIndependentComponents(int workers, int[][][][] groups)
    {
        // If two recipes share a physical file, their selected alternatives are
        // compatible. Separate components can therefore be minimized independently
        // when the range has room for one bank per recipe.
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
                layouts[index] = new OHsExportLayoutSearch(group, assets, group.Length, run, reportCandidates: false, paid)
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
