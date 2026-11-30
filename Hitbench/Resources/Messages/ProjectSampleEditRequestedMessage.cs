using CommunityToolkit.Mvvm.Messaging.Messages;
using Hitbench.Resources.DataModels;

namespace Hitbench.Resources.Messages;

internal sealed class ProjectSampleEditRequestedMessage(SampleManagementContext context, CancellationToken cancellationToken)
    : AsyncRequestMessage<bool>
{
    internal SampleManagementContext Context { get; } = context;
    internal CancellationToken CancellationToken { get; } = cancellationToken;
    internal IReadOnlyList<string>? Sources { get; init; }
    internal string? FileName { get; init; }
    internal string? RenameTo { get; init; }
}
