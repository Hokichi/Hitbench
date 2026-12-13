using Hitbench.Resources.Messages;

namespace Hitbench.Views.Shell;

internal sealed class OHsErrorToastStack
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(8);
    private readonly List<OHsErrorToastEntry> entries = [];
    private readonly Queue<OHsWorkstationErrorMessage> waiting = [];

    internal IReadOnlyList<OHsErrorToastEntry> Entries => entries;
    internal OHsErrorToastEntry? Retiring { get; private set; }
    internal TimeSpan? NextExpiry => entries.Where(entry => entry != Retiring).Min(entry => entry.ExpiresAt);

    internal void Enqueue(OHsWorkstationErrorMessage message, TimeSpan now, bool animate)
    {
        waiting.Enqueue(message);
        Promote(now, animate);
    }

    internal void CompleteRetirement(OHsErrorToastEntry entry, TimeSpan now, bool animate)
    {
        if (entry != Retiring) return;
        entries.Remove(entry);
        Retiring = null;
        Promote(now, animate);
    }

    internal void SetReading(OHsErrorToastEntry entry, bool isReading, TimeSpan now)
    {
        if (entry != Retiring && entries.Contains(entry))
            entry.SetReading(isReading, now);
    }

    internal void Expire(TimeSpan now) =>
        entries.RemoveAll(entry => entry != Retiring && entry.ExpiresAt <= now);

    internal void Clear()
    {
        entries.Clear();
        waiting.Clear();
        Retiring = null;
    }

    private void Promote(TimeSpan now, bool animate)
    {
        while (Retiring is null && waiting.TryDequeue(out var message))
        {
            entries.Add(new(message, now + Lifetime));
            if (entries.Count < 3) continue;
            if (animate) Retiring = entries[0];
            else entries.RemoveAt(0);
        }
    }
}
