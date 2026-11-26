using Hitbench.Services.Dialogs;

namespace Hitbench.Test.Presentation;

public sealed class StubOHsOffsetResnapDialogService : IOHsOffsetResnapDialogService
{
    public Func<int, int, CancellationToken, Task<bool>> Confirm { get; set; } = (_, _, _) => Task.FromResult(false);

    public Task<bool> ConfirmAsync(int savedOffset, int beatmapOffset, CancellationToken token) =>
        Confirm(savedOffset, beatmapOffset, token);
}
