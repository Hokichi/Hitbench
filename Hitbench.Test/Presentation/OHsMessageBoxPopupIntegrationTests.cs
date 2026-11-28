using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Services.Dialogs;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
[NonParallelizable]
public sealed class OHsMessageBoxPopupIntegrationTests
{
    [Test]
    public void MessageBoxUsesDedicatedTemplate()
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("A message", "Title");
        var sharedPopup = new BasePopup();
        try
        {
            Assert.That(popup, Is.TypeOf<OHsMessageBoxPopup>());
            UiControlContract.AssertTemplate(popup, "OHsMessageBoxPopupTemplate");
            UiControlContract.AssertTemplate(sharedPopup, "BasePopupTemplate");
        }
        finally
        {
            popup.Close();
            sharedPopup.Close();
        }
    }

    [TestCase(MessageBoxImage.Warning, "Remove track?", "Remove track?", "Info")]
    [TestCase(MessageBoxImage.Error, " ", "Message", "Ban")]
    public void HeaderUsesTitleAndSeverityGeometry(
        MessageBoxImage severity, string title, string expectedTitle, string iconKey)
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("A message", title, icon: severity);
        try
        {
            popup.ApplyTemplate();
            UiTestPump.Layout((FrameworkElement)popup.Content, 360, 240);

            var heading = (TextBlock)popup.FindName("MessageTitle");
            var icon = popup.FindName("MessageIcon");
            Assert.That(heading.Text, Is.EqualTo(expectedTitle));
            Assert.That(AutomationProperties.GetName(popup), Is.EqualTo(expectedTitle));
            Assert.That(icon, Is.TypeOf<Icon>());
            Assert.That(((Icon)icon).Path, Is.SameAs(popup.FindResource(iconKey)));
        }
        finally { popup.Close(); }
    }

    [TestCase(FlowDirection.LeftToRight)]
    [TestCase(FlowDirection.RightToLeft)]
    public void LongMessageScrollsWithinExplicitWorkArea(FlowDirection direction)
    {
        EnsureResources();
        var message = string.Join("\n", Enumerable.Repeat("Message line.", 120));
        var popup = new OHsMessageBoxPopup(message, "Title") { FlowDirection = direction };
        try
        {
            var workArea = new Size(320, 240);
            popup.ApplyWorkArea(workArea);
            Assert.That(popup.Width, Is.LessThanOrEqualTo(workArea.Width));
            Assert.That(popup.MaxHeight, Is.EqualTo(workArea.Height));

            using var view = new InMemoryView(popup, scheduleLayout: false);
            UiTestPump.Layout(view.Root, popup.Width, popup.MaxHeight);
            var scroll = (ScrollViewer)popup.FindName("MessageScroll");
            Assert.That(scroll.ScrollableHeight, Is.Positive);
            scroll.ScrollToBottom();
            scroll.UpdateLayout();
            Assert.That(scroll.VerticalOffset, Is.EqualTo(scroll.ScrollableHeight));

            var action = (BalloonButton)popup.FindName("PrimaryButton");
            Assert.That(action.IsVisible && action.IsEnabled, Is.True);
            action.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.That(popup.Result, Is.EqualTo(MessageBoxResult.OK));
        }
        finally { popup.Close(); }
    }

    [Test]
    public void MessageContentUsesSharedScrollingContract()
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("A message", "Title");
        try
        {
            var scroll = (ScrollViewer)popup.FindName("MessageScroll");
            UiControlContract.AssertStyle<ScrollViewer>(scroll, typeof(ScrollViewer));
            UiTestPump.Layout(scroll, 240, 100);
            UiControlContract.AssertTemplate(scroll, "DefaultScrollViewerTemplate");
            Assert.That(scroll.IsTabStop, Is.True);
            Assert.That(scroll.FocusVisualStyle, Is.SameAs(scroll.FindResource("DefaultFocusVisualStyle")));
        }
        finally { popup.Close(); }
    }

    [Test]
    public void ChoiceActionsOptIntoKeyboardNavigation()
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("Choose an action", "Question", MessageBoxButton.YesNoCancel);
        try
        {
            foreach (var name in new[] { "PrimaryButton", "SecondaryButton", "TertiaryButton" })
            {
                var action = (BalloonButton)popup.FindName(name);
                Assert.That(action.IsTabStop, Is.True, name);
                Assert.That(Hitbench.Resources.Helpers.KeyboardNavigationPolicy.GetAllowTabNavigation(action), Is.True, name);
            }
        }
        finally { popup.Close(); }
    }

    [TestCase("enter", MessageBoxResult.Cancel)][TestCase("escape", MessageBoxResult.Cancel)]
    [TestCase("skip", MessageBoxResult.Cancel)][TestCase("replace", MessageBoxResult.OK)]
    public void ControlPointReplacementHasExplicitSafeActions(string action, MessageBoxResult expected)
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("Replace existing points at 1000 ms?", "Replace control point?",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, true, "Replace", "Replace", "Delete", "Skip");
        try
        {
            var primary = (BalloonButton)popup.FindName("PrimaryButton");
            var secondary = (BalloonButton)popup.FindName("SecondaryButton");
            Assert.That(primary.ButtonIcon, Is.SameAs(popup.FindResource("Delete")));
            Assert.That(secondary.ButtonIcon, Is.SameAs(popup.FindResource("Ban")));
            Assert.That(primary.Style, Is.SameAs(popup.FindResource("OHsBalloonDestructiveSolidActionStyle")));
            Assert.That(secondary.Style, Is.SameAs(popup.FindResource("OHsBalloonNeutralActionStyle")));
            Assert.That(secondary.ButtonText, Is.EqualTo("Skip"));
            Assert.That(AutomationProperties.GetName(secondary), Is.EqualTo("Skip"));
            UiControlContract.AssertStyle<TextBlock>((TextBlock)popup.FindName("MessageTextBlock"), "OHsMessageBoxBodyTextStyle");
            using var source = new InMemoryPresentationSource();
            if (action is "enter" or "escape") popup.RaiseEvent(CreateKeyEvent(source, action == "enter" ? Key.Enter : Key.Escape));
            else (action == "replace" ? primary : secondary).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.That(popup.Result, Is.EqualTo(expected));
        }
        finally { popup.Close(); }
    }

    [Test]
    public void SampleDeletionUsesSpecificActionWithSafeDefault()
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("Delete hit.wav?", "Delete sample?", MessageBoxButton.OKCancel,
            MessageBoxImage.Warning, true, "Delete Sample", "Delete sample", "Delete");
        try
        {
            var primary = (BalloonButton)popup.FindName("PrimaryButton");
            Assert.That(primary.ButtonText, Is.EqualTo("Delete Sample"));
            Assert.That(primary.ButtonIcon, Is.SameAs(popup.FindResource("Delete")));
            using var source = new InMemoryPresentationSource();
            popup.RaiseEvent(CreateKeyEvent(source, Key.Enter));
            Assert.That(popup.Result, Is.EqualTo(MessageBoxResult.Cancel));
        }
        finally { popup.Close(); }
    }
    [Test]
    public void ButtonSetsUseAssignedBalloonStylesTextAndResults()
    {
        EnsureResources();

        AssertButtons(MessageBoxButton.OK,
            ("PrimaryButton", "OK", MessageBoxResult.OK),
            null,
            null);
        AssertButtons(MessageBoxButton.OKCancel,
            ("PrimaryButton", "OK", MessageBoxResult.OK),
            ("SecondaryButton", "Cancel", MessageBoxResult.Cancel),
            null);
        AssertButtons(MessageBoxButton.YesNo,
            ("PrimaryButton", "Yes", MessageBoxResult.Yes),
            ("SecondaryButton", "No", MessageBoxResult.No),
            null);
        AssertButtons(MessageBoxButton.YesNoCancel,
            ("PrimaryButton", "Yes", MessageBoxResult.Yes),
            ("SecondaryButton", "No", MessageBoxResult.No),
            ("TertiaryButton", "Cancel", MessageBoxResult.Cancel));
    }

    [Test]
    public void UnmodifiedEnterInvokesConfiguredDefaultAction()
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("Continue?", "Question", MessageBoxButton.YesNo);

        try
        {
            using var source = new InMemoryPresentationSource();
            popup.RaiseEvent(CreateKeyEvent(source, Key.Enter));
            Assert.That(popup.Result, Is.EqualTo(MessageBoxResult.Yes));
        }
        finally
        {
            popup.Close();
        }
    }

    [Test]
    public void DestructiveConfirmationUsesSafeDefaultAndDangerousAffirmative()
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("Delete data?", "Remove track?",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, destructiveConfirmation: true);
        try
        {
            var remove = (BalloonButton)popup.FindName("PrimaryButton");
            var cancel = (BalloonButton)popup.FindName("SecondaryButton");
            Assert.That(remove.ButtonText, Is.EqualTo("Remove Track"));
            Assert.That(remove.Style, Is.SameAs(popup.FindResource("OHsBalloonDestructiveSolidActionStyle")));
            Assert.That(cancel.Style, Is.SameAs(popup.FindResource("OHsBalloonNeutralActionStyle")));
            using var source = new InMemoryPresentationSource();
            popup.RaiseEvent(CreateKeyEvent(source, Key.Enter));
            Assert.That(popup.Result, Is.EqualTo(MessageBoxResult.Cancel));
        }
        finally { popup.Close(); }
    }

    [TestCase(MessageBoxButton.OK, MessageBoxResult.OK)]
    [TestCase(MessageBoxButton.OKCancel, MessageBoxResult.Cancel)]
    [TestCase(MessageBoxButton.YesNo, MessageBoxResult.No)]
    [TestCase(MessageBoxButton.YesNoCancel, MessageBoxResult.Cancel)]
    public void EscapeUsesConfiguredDismissResult(MessageBoxButton buttons, MessageBoxResult expected)
    {
        EnsureResources();
        var popup = new OHsMessageBoxPopup("Continue?", "Question", buttons);

        try
        {
            using var source = new InMemoryPresentationSource();
            popup.RaiseEvent(CreateKeyEvent(source, Key.Escape));
            Assert.That(popup.Result, Is.EqualTo(expected));
        }
        finally
        {
            popup.Close();
        }
    }

    [SetCulture("en-US")]
    [TestCase(FlowDirection.LeftToRight)]
    [TestCase(FlowDirection.RightToLeft)]
    public void OffsetConfirmationUsesSharedActionsUnderWorkstationTabSuppression(FlowDirection direction)
    {
        EnsureResources();
        var popup = OHsMessageBoxPopup.CreateOffsetResnapConfirmation(-25, 25);
        var ownerScope = new Grid { FlowDirection = direction };
        Hitbench.Resources.Helpers.KeyboardNavigationPolicy.SetSuppressTabNavigation(ownerScope, true);
        popup.FlowDirection = ownerScope.FlowDirection;
        popup.ApplyTabNavigationOwnerScope(ownerScope);
        try
        {
            var primary = (BalloonButton)popup.FindName("PrimaryButton");
            var secondary = (BalloonButton)popup.FindName("SecondaryButton");
            var message = (TextBlock)popup.FindName("MessageTextBlock");
            Assert.That(popup.PopupTitle, Is.EqualTo("Resnap to new offset?"));
            Assert.That(new TextRange(message.ContentStart, message.ContentEnd).Text,
                Is.EqualTo("The beatmap offset changed from -25 ms to 25 ms. Resnap all objects to the new beat grid?"));
            Assert.That(AutomationProperties.GetName(primary), Is.EqualTo("Resnap"));
            Assert.That(AutomationProperties.GetName(secondary), Is.EqualTo("Keep Times"));
            UiControlContract.AssertStyle<BalloonButton>(primary, "OHsMessageBoxOffsetResnapActionStyle");
            Assert.That(primary.Style.BasedOn, Is.SameAs(popup.FindResource("OHsBalloonConfirmActionStyle")));
            UiControlContract.AssertStyle<BalloonButton>(secondary, "OHsBalloonNeutralActionStyle");
            Assert.That(primary.IsTabStop, Is.False);
            Assert.That(secondary.IsTabStop, Is.False);
            Assert.That(((ScrollViewer)popup.FindName("MessageScroll")).IsTabStop, Is.False);
        }
        finally { popup.Close(); }
    }

    [TestCase("Enter", MessageBoxResult.Cancel)]
    [TestCase("Escape", MessageBoxResult.Cancel)]
    [TestCase("Confirm", MessageBoxResult.OK)]
    [TestCase("Decline", MessageBoxResult.Cancel)]
    [TestCase("FocusedEnter", MessageBoxResult.OK)]
    public void OffsetConfirmationReturnsTheExplicitChoice(string action, MessageBoxResult expected)
    {
        EnsureResources();
        var popup = OHsMessageBoxPopup.CreateOffsetResnapConfirmation(0, 100);
        try
        {
            var primary = (BalloonButton)popup.FindName("PrimaryButton");
            var secondary = (BalloonButton)popup.FindName("SecondaryButton");
            using var source = new InMemoryPresentationSource();
            switch (action)
            {
                case "Confirm":
                case "Decline":
                    (action == "Confirm" ? primary : secondary).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    break;
                case "FocusedEnter":
                    Assert.That(popup.TryHandleOffsetResnapKey(Key.Enter, ModifierKeys.None, primary), Is.True);
                    break;
                default:
                    popup.RaiseEvent(CreateKeyEvent(source, action == "Escape" ? Key.Escape : Key.Enter));
                    break;
            }
            Assert.That(popup.Result, Is.EqualTo(expected));
        }
        finally { popup.Close(); }
    }

    [Test]
    public void OffsetConfirmationHandlesArrowsWithoutAccepting()
    {
        EnsureResources();
        var popup = OHsMessageBoxPopup.CreateOffsetResnapConfirmation(0, 100);
        try
        {
            using var source = new InMemoryPresentationSource();
            foreach (var key in new[] { Key.Left, Key.Right })
            {
                var keyEvent = CreateKeyEvent(source, key);
                popup.RaiseEvent(keyEvent);
                Assert.That(keyEvent.Handled, Is.True);
                Assert.That(popup.Result, Is.EqualTo(MessageBoxResult.None));
            }
        }
        finally { popup.Close(); }
    }

    private static void AssertButtons(
        MessageBoxButton buttons,
        (string Name, string Text, MessageBoxResult Result) primary,
        (string Name, string Text, MessageBoxResult Result)? secondary,
        (string Name, string Text, MessageBoxResult Result)? tertiary)
    {
        var popup = new OHsMessageBoxPopup("Message", "Title", buttons);
        AssertButton(popup, primary, "OHsBalloonConfirmActionStyle");
        AssertOptionalButton(popup, secondary, "SecondaryButton");
        AssertOptionalButton(popup, tertiary, "TertiaryButton");
        popup.Close();
    }

    private static void AssertOptionalButton(
        OHsMessageBoxPopup popup,
        (string Name, string Text, MessageBoxResult Result)? expected,
        string buttonName)
    {
        if (expected is { } value)
            AssertButton(popup, value, "OHsBalloonDestructiveActionStyle");
        else
            Assert.That(((BalloonButton)popup.FindName(buttonName)).Visibility, Is.EqualTo(Visibility.Collapsed));
    }

    private static void AssertButton(
        OHsMessageBoxPopup popup,
        (string Name, string Text, MessageBoxResult Result) expected,
        string styleKey)
    {
        var button = (BalloonButton)popup.FindName(expected.Name);
        Assert.Multiple(() =>
        {
            Assert.That(button, Is.TypeOf<BalloonButton>());
            Assert.That(button.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(button.ButtonText, Is.EqualTo(expected.Text));
            Assert.That(button.Tag, Is.EqualTo(expected.Result));
            Assert.That(button.Style, Is.SameAs(popup.FindResource(styleKey)));
            Assert.That(AutomationProperties.GetName(button), Is.EqualTo(expected.Text));
        });
    }

    private static KeyEventArgs CreateKeyEvent(PresentationSource source, Key key) => new(
        Keyboard.PrimaryDevice,
        source,
        Environment.TickCount,
        key)
    {
        RoutedEvent = Keyboard.PreviewKeyDownEvent
    };

    private static void EnsureResources()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Clear();
        UiTestPump.EnsureFontResources(app);
        foreach (var resource in new[]
                 {
                     "Themes/Dark.xaml", "Themes/Tokens.xaml", "Converters/Converters.xaml", "Icons.xaml",
                     "Styles/TextBlock.xaml", "Styles/Border.xaml", "Styles/Button.xaml",
                     "Styles/ContentPresenter.xaml", "Styles/Window.xaml", "Styles/Popup.xaml", "Styles/ScrollViewer.xaml"
                 })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"/Hitbench;component/Resources/{resource}", UriKind.Relative)
            });
    }
}
