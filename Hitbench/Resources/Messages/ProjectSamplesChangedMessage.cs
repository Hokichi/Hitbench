using Hitbench.Resources.DataModels;

namespace Hitbench.Resources.Messages;

public sealed record ProjectSamplesChangedMessage
{
    public ProjectSamplesChangedMessage(SampleManagementContext context, IReadOnlyList<string> files,
        string? oldFileName = null, string? newFileName = null, bool includesSubfolders = true, bool reloadSamples = false, bool historyReplay = false)
    { HistoryReplay = historyReplay; ReloadSamples = reloadSamples; Context = context; Files = Array.AsReadOnly(files.ToArray()); OldFileName = oldFileName; NewFileName = newFileName; IncludesSubfolders = includesSubfolders; }
    public bool HistoryReplay { get; }
    public bool ReloadSamples { get; }
    public bool IncludesSubfolders { get; }
    public SampleManagementContext Context { get; }
    public IReadOnlyList<string> Files { get; }
    public string? OldFileName { get; }
    public string? NewFileName { get; }
}