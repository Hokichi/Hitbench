namespace Hitbench.Services.Dialogs;

public interface IOHsOffsetResnapDialogService
{
    Task<bool> ConfirmAsync(int savedOffset, int beatmapOffset, CancellationToken token);
}
