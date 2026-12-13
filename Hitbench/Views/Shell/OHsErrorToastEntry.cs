using Hitbench.Resources.Messages;

namespace Hitbench.Views.Shell;

internal sealed class OHsErrorToastEntry(OHsWorkstationErrorMessage message, TimeSpan expiresAt)
{
    internal OHsWorkstationErrorMessage Message { get; } = message;
    internal TimeSpan? ExpiresAt { get; private set; } = expiresAt;
    private TimeSpan remaining;

    internal void SetReading(bool isReading, TimeSpan now)
    {
        if (isReading && ExpiresAt is { } expires)
        {
            remaining = expires > now ? expires - now : TimeSpan.Zero;
            ExpiresAt = null;
        }
        else if (!isReading && ExpiresAt is null)
        {
            ExpiresAt = now + remaining;
        }
    }
}
