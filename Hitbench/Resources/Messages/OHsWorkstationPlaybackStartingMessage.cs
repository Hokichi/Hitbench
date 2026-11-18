namespace Hitbench.Resources.Messages;

public sealed record OHsWorkstationPlaybackStartingMessage(Guid ContextId, int LoadGeneration, TimeSpan Position);
