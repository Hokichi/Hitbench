using CommunityToolkit.Mvvm.Messaging.Messages;
using Hitbench.Resources.DataModels;

namespace Hitbench.Resources.Messages;

public sealed class InstrumentalSampleInUseRequestMessage(InstrumentalTrackContext context, string fileName, string? replacingKey) : RequestMessage<bool>
{
    public InstrumentalTrackContext Context { get; } = context;
    public string FileName { get; } = fileName;
    public string? ReplacingKey { get; } = replacingKey;
}
