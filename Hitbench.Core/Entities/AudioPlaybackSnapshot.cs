namespace Hitbench.Core.Entities;

public sealed record AudioPlaybackSnapshot(TimeSpan Position, bool IsPlaying, string? Error, string? Warning = null)
{
    public double Speed { get; init; } = 1.0;
}
