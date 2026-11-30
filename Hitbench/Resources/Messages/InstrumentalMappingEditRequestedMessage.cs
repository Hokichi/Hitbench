using CommunityToolkit.Mvvm.Messaging.Messages;
using Hitbench.Resources.DataModels;

namespace Hitbench.Resources.Messages;

internal sealed class InstrumentalMappingEditRequestedMessage(InstrumentalTrackContext context, long revision,
    IReadOnlyDictionary<string, string> sources, bool picked, bool bulk, CancellationToken cancellationToken)
    : AsyncRequestMessage<int>
{
    internal InstrumentalTrackContext Context { get; } = context;
    internal long Revision { get; } = revision;
    internal IReadOnlyDictionary<string, string> Sources { get; } = sources;
    internal bool Picked { get; } = picked;
    internal bool Bulk { get; } = bulk;
    internal CancellationToken CancellationToken { get; } = cancellationToken;
}
