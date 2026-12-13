using System.Windows;
using Hitbench.Resources.Helpers;

namespace Hitbench.Views.Pages;

public partial class WorkstationPage
{
    private readonly WorkstationFocusPolicy focusPolicy;

    internal void RestoreWorkstationFocus()
    {
        if (deactivationStarted || !IsLoaded || !IsVisible || !IsEnabled ||
            Window.GetWindow(this) is not MainWindow { IsActive: true, IsPopupOverlayVisible: false })
            return;
        Focus();
    }

    internal DependencyObject? ResolveInputOrigin(DependencyObject? origin)
    {
        var owner = WorkstationFocusPolicy.FindOwner(origin);
        return ReferenceEquals(origin, owner) && owner is not null
            ? WorkstationFocusPolicy.FindPolicy(owner)?.InteractionTarget ?? origin
            : origin;
    }
}
