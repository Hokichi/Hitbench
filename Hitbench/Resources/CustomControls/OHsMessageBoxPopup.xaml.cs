using Hitbench.Services.Ui;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Hitbench.Resources.CustomControls;

public partial class OHsMessageBoxPopup : BasePopup
{
    private const double PreferredWidth = 420;

    private MessageBoxButton _buttons;
    private BalloonButton? defaultButton;
    private readonly bool destructiveConfirmation;
    private readonly bool useArrowKeysForConfirmation;
    private bool isOffsetResnapConfirmation;

    protected override bool ShouldBubbleApplicationClose => false;

    public OHsMessageBoxPopup(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage icon = MessageBoxImage.None, bool destructiveConfirmation = false,
        string? destructiveButtonText = null, string? destructiveButtonAutomationName = null,
        string? destructiveButtonIconKey = null, string? cancelButtonText = null,
        bool useArrowKeysForConfirmation = false)
    {
        InitializeComponent();
        Width = PreferredWidth;
        SourceInitialized += (_, _) => RefreshWorkArea();
        Loaded += (_, _) => RefreshWorkArea();
        DpiChanged += (_, _) => RefreshWorkArea();
        this.destructiveConfirmation = destructiveConfirmation && buttons == MessageBoxButton.OKCancel;
        this.useArrowKeysForConfirmation = useArrowKeysForConfirmation && this.destructiveConfirmation;

        PopupTitle = string.IsNullOrWhiteSpace(title) ? "Message" : title;
        SetFormattedMessage(message);

        ConfigureButtons(buttons);
        if (cancelButtonText is not null && buttons == MessageBoxButton.OKCancel)
        {
            SecondaryButton.ButtonText = cancelButtonText;
            AutomationProperties.SetName(SecondaryButton, cancelButtonText);
        }
        if (this.destructiveConfirmation)
        {
            PrimaryButton.ButtonText = destructiveButtonText ?? "Remove Track";
            PrimaryButton.ButtonIcon = FindResource(destructiveButtonIconKey ?? "Close");
            PrimaryButton.Style = (Style)FindResource("OHsBalloonDestructiveSolidActionStyle");
            AutomationProperties.SetName(PrimaryButton, destructiveButtonAutomationName ?? "Remove track");
            SecondaryButton.Style = (Style)FindResource("OHsBalloonNeutralActionStyle");
            defaultButton = SecondaryButton;
            Loaded += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
                () => SecondaryButton.Focus());
        }
        ConfigureIcon(icon);
    }

    internal static OHsMessageBoxPopup CreateOffsetResnapConfirmation(int savedOffset, int beatmapOffset)
    {
        const string title = "Resnap to new offset?";
        var message = string.Format(CultureInfo.CurrentCulture,
            "The beatmap offset changed from {0} ms to {1} ms. Resnap all objects to the new beat grid?",
            savedOffset, beatmapOffset);
        var popup = new OHsMessageBoxPopup(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Information,
            cancelButtonText: "Keep Times")
        {
            Title = title,
            isOffsetResnapConfirmation = true
        };
        popup.PrimaryButton.ButtonText = "Resnap";
        AutomationProperties.SetName(popup.PrimaryButton, "Resnap");
        popup.PrimaryButton.ButtonIcon = popup.FindResource("ResnapGrid");
        popup.PrimaryButton.Style = (Style)popup.FindResource("OHsMessageBoxOffsetResnapActionStyle");
        popup.SecondaryButton.Style = (Style)popup.FindResource("OHsBalloonNeutralActionStyle");
        popup.defaultButton = popup.SecondaryButton;
        popup.Loaded += (_, _) => popup.Dispatcher.BeginInvoke(DispatcherPriority.Input,
            () => popup.SecondaryButton.Focus());
        return popup;
    }

    public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;

    private void RefreshWorkArea()
    {
        var workArea = WindowWorkArea.GetClientSize(this);
        if (workArea.IsEmpty && Owner is { } owner)
            workArea = WindowWorkArea.GetClientSize(owner);

        ApplyWorkArea(workArea);
    }

    internal void ApplyWorkArea(Size workArea)
    {
        if (workArea.IsEmpty || !double.IsFinite(workArea.Width) || !double.IsFinite(workArea.Height) ||
            workArea.Width <= 0 || workArea.Height <= 0)
            return;

        Width = Math.Min(PreferredWidth, workArea.Width);
        MaxHeight = workArea.Height;
    }

    private void ConfigureButtons(MessageBoxButton buttons)
    {
        _buttons = buttons;

        switch (buttons)
        {
            case MessageBoxButton.OK:
                ConfigureButton(PrimaryButton, "OK", MessageBoxResult.OK, true);
                break;

            case MessageBoxButton.OKCancel:
                ConfigureButton(PrimaryButton, "OK", MessageBoxResult.OK, true);
                ConfigureButton(SecondaryButton, "Cancel", MessageBoxResult.Cancel);
                break;

            case MessageBoxButton.YesNo:
                ConfigureButton(PrimaryButton, "Yes", MessageBoxResult.Yes, true);
                ConfigureButton(SecondaryButton, "No", MessageBoxResult.No);
                break;

            case MessageBoxButton.YesNoCancel:
                ConfigureButton(PrimaryButton, "Yes", MessageBoxResult.Yes, true);
                ConfigureButton(SecondaryButton, "No", MessageBoxResult.No);
                ConfigureButton(TertiaryButton, "Cancel", MessageBoxResult.Cancel);
                break;

            default:
                ConfigureButton(PrimaryButton, "OK", MessageBoxResult.OK, true);
                break;
        }
    }

    private void ConfigureButton(BalloonButton button, string content, MessageBoxResult result,
        bool isDefault = false)
    {
        var affirmative = result is MessageBoxResult.OK or MessageBoxResult.Yes;
        button.ButtonText = content;
        button.ButtonIcon = FindResource(affirmative ? "Check" : "Ban");
        button.Style = (Style)FindResource(affirmative
            ? "OHsBalloonConfirmActionStyle"
            : "OHsBalloonDestructiveActionStyle");
        AutomationProperties.SetName(button, content);
        button.Tag = result;
        button.Visibility = Visibility.Visible;
        if (isDefault)
            defaultButton = button;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (useArrowKeysForConfirmation && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.IsRepeat && e.Key is Key.Escape or Key.Enter)
            {
                e.Handled = true;
                return;
            }
            if (e.Key is Key.Left or Key.Right)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    (ReferenceEquals(Keyboard.FocusedElement, PrimaryButton) ? SecondaryButton : PrimaryButton).Focus();
                return;
            }
        }
        if (TryHandleOffsetResnapKey(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
            defaultButton is { IsEnabled: true } button)
        {
            e.Handled = true;
            SetResultFrom(destructiveConfirmation && ReferenceEquals(Keyboard.FocusedElement, PrimaryButton)
                ? PrimaryButton : button);
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    internal bool TryHandleOffsetResnapKey(Key key, ModifierKeys modifiers, IInputElement? focusedElement)
    {
        if (!isOffsetResnapConfirmation || modifiers != ModifierKeys.None)
            return false;

        var resnapFocused = ReferenceEquals(focusedElement, PrimaryButton);
        if (key is Key.Left or Key.Right)
        {
            (resnapFocused ? SecondaryButton : PrimaryButton).Focus();
            return true;
        }

        if (key != Key.Enter)
            return false;

        var action = resnapFocused && PrimaryButton.IsEnabled ? PrimaryButton : SecondaryButton;
        if (action.IsEnabled)
            SetResultFrom(action);
        return true;
    }

    private void ConfigureIcon(MessageBoxImage icon)
    {
        var (geometryKey, accentBrushKey) = icon switch
        {
            MessageBoxImage.Error or MessageBoxImage.Stop or MessageBoxImage.Hand => ("Ban", "Brush.Danger"),
            MessageBoxImage.Warning or MessageBoxImage.Exclamation => ("Info", "Brush.Warning"),
            MessageBoxImage.Question => ("Info", "Brush.Navy.Text"),
            MessageBoxImage.Information or MessageBoxImage.Asterisk => ("Info", "Brush.Info"),
            _ => ("Info", "Brush.Text.Secondary")
        };

        MessageIcon.Path = TryFindResource(geometryKey) as Geometry;
        MessageIcon.SetResourceReference(Control.ForegroundProperty, accentBrushKey);
    }

    protected override void OnCloseButtonClick()
    {
        Result = GetDismissResult();
        Close();
    }

    private void OnPrimaryButtonClick(object sender, RoutedEventArgs e)
    {
        SetResultFrom(sender);
    }

    private void OnSecondaryButtonClick(object sender, RoutedEventArgs e)
    {
        SetResultFrom(sender);
    }

    private void OnTertiaryButtonClick(object sender, RoutedEventArgs e)
    {
        SetResultFrom(sender);
    }

    private void SetResultFrom(object sender)
    {
        if (sender is BalloonButton { Tag: MessageBoxResult result })
            Result = result;

        Close();
    }

    private MessageBoxResult GetDismissResult()
    {
        return _buttons switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.OKCancel => MessageBoxResult.Cancel,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel,
            _ => MessageBoxResult.None
        };
    }

    private void SetFormattedMessage(string? message)
    {
        MessageTextBlock.Inlines.Clear();

        if (string.IsNullOrEmpty(message))
            return;

        var boldFont = TryFindResource("Bold") as FontFamily ?? MessageTextBlock.FontFamily;
        var startIndex = 0;

        while (startIndex < message.Length)
        {
            var markerStart = message.IndexOf("**", startIndex, StringComparison.Ordinal);
            if (markerStart < 0)
            {
                MessageTextBlock.Inlines.Add(new Run(message[startIndex..]));
                break;
            }

            if (markerStart > startIndex)
                MessageTextBlock.Inlines.Add(new Run(message[startIndex..markerStart]));

            var markerEnd = message.IndexOf("**", markerStart + 2, StringComparison.Ordinal);
            if (markerEnd < 0)
            {
                MessageTextBlock.Inlines.Add(new Run(message[markerStart..]));
                break;
            }

            var boldText = message.Substring(markerStart + 2, markerEnd - (markerStart + 2));
            MessageTextBlock.Inlines.Add(new Run(boldText) { FontFamily = boldFont, FontWeight = FontWeights.Bold });
            startIndex = markerEnd + 2;
        }
    }
}
