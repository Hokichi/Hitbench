using CommunityToolkit.Mvvm.Messaging.Messages;
using Hitbench.Resources.DataModels;

namespace Hitbench.Resources.Messages;

public sealed class OHsClearInstrumentalKeyMappingsRequestedMessage(
    InstrumentalTrackContext context, Guid requestId, long expectedRevision, CancellationToken cancellationToken = default)
    : AsyncRequestMessage<bool>
{
    public InstrumentalTrackContext Context { get; } = context;
    public Guid RequestId { get; } = requestId;
    public long ExpectedRevision { get; } = expectedRevision;
    public CancellationToken CancellationToken { get; } = cancellationToken;
}