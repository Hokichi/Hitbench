using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Input;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.Helpers;

namespace Hitbench.Views.Popups;

public partial class OHsDrawerTextEditorPopup : BasePopup
{
    private readonly string original;
    private readonly Func<string, Task<bool>> commit;
    private bool pending;
    private bool allowClose;

    internal OHsDrawerTextEditorPopup(string title, string draft, Func<string, Task<bool>> commit,
        Style? inputStyle = null, Binding? draftBinding = null, Binding? feedbackBinding = null)
    {
        original = draft;
        this.commit = commit;
        InitializeComponent();
        PopupTitle = title;
        AutomationProperties.SetName(DraftInput, title);
        if (inputStyle is not null) DraftInput.Style = inputStyle;
        if (draftBinding is not null) DraftInput.SetBinding(System.Windows.Controls.TextBox.TextProperty, draftBinding);
        else DraftInput.Text = draft;
        if (feedbackBinding is not null) Feedback.SetBinding(System.Windows.Controls.TextBlock.TextProperty, feedbackBinding);
        else Feedback.Visibility = Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            KeyboardNavigationPolicy.BindSuppressionScope(this, null);
            KeyboardNavigationPolicy.SetSuppressTabNavigation(this, false);
            DraftInput.Focus();
            DraftInput.SelectAll();
        };
    }

    protected override bool ShouldBubbleApplicationClose => false;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (DraftInput.Text == original) Cancel();
            return;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && DraftInput.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            if (!e.IsRepeat) OnConfirmClick(this, e);
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (pending || (!allowClose && DraftInput.Text != original)) e.Cancel = true;
        base.OnClosing(e);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Cancel();

    private void Cancel()
    {
        if (pending) return;
        allowClose = true;
        DialogResult = false;
    }

    private async void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (await TryCommitAsync())
        {
            allowClose = true;
            DialogResult = true;
        }
    }

    internal async Task<bool> TryCommitAsync()
    {
        if (pending) return false;
        pending = true;
        DraftInput.IsReadOnly = true;
        try { return await commit(DraftInput.Text); }
        catch (OperationCanceledException) { return false; }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("Drawer edit failed: {0}", error);
            return false;
        }
        finally
        {
            pending = false;
            DraftInput.IsReadOnly = false;
        }
    }
}
