using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Hitbench.Resources.Messages;

namespace Hitbench.Views.Shell;

public partial class OHsErrorToastHost : UserControl
{
    public static readonly DependencyProperty TextFlowDirectionProperty = DependencyProperty.Register(
        nameof(TextFlowDirection), typeof(FlowDirection), typeof(OHsErrorToastHost),
        new FrameworkPropertyMetadata(FlowDirection.LeftToRight, OnTextFlowDirectionChanged));

    private static readonly Duration AnimationDuration = new(TimeSpan.FromMilliseconds(160));
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly OHsErrorToastStack stack = new();
    private readonly Dictionary<OHsErrorToastEntry, OHsErrorToast> visuals = [];
    private readonly DispatcherTimer expiry;
    private OHsErrorToastEntry? fading;

    public OHsErrorToastHost()
    {
        InitializeComponent();
        expiry = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        expiry.Tick += OnExpiry;
        SizeChanged += (_, _) => ResizeOpenDetails();
        ToastStack.LayoutUpdated += (_, _) => ResizeOpenDetails();
        Unloaded += (_, _) => Clear();
    }

    public FlowDirection TextFlowDirection
    {
        get => (FlowDirection)GetValue(TextFlowDirectionProperty);
        set => SetValue(TextFlowDirectionProperty, value);
    }

    internal IReadOnlyList<OHsWorkstationErrorMessage> VisibleMessages =>
        stack.Entries.Select(entry => entry.Message).ToArray();

    private bool Animate => IsLoaded && SystemParameters.ClientAreaAnimation;

    internal void Enqueue(OHsWorkstationErrorMessage message)
    {
        stack.Enqueue(message, clock.Elapsed, Animate);
        Refresh();
    }

    internal bool ContainsDetail(DependencyObject? origin) =>
        visuals.Values.Any(toast => toast.ContainsDetail(origin));

    internal void Clear()
    {
        expiry.Stop();
        stack.Clear();
        fading = null;
        foreach (var toast in visuals.Values)
            StopAnimation(toast);
        visuals.Clear();
        ToastStack.Items.Clear();
    }

    internal void ApplyMotionPreference()
    {
        if (Animate) return;
        foreach (var toast in visuals.Values)
            StopAnimation(toast);
        if (fading is { } entry) FinishRetirement(entry);
    }

    private void Refresh()
    {
        var removed = visuals.Keys.Except(stack.Entries).ToArray();
        var added = stack.Entries.Where(entry => !visuals.ContainsKey(entry)).ToArray();
        if (removed.Length > 0 || added.Length > 0)
        {
            var positions = visuals.ToDictionary(pair => pair.Key, pair => TopOf(pair.Value));
            foreach (var entry in removed)
            {
                var toast = visuals[entry];
                StopAnimation(toast);
                ToastStack.Items.Remove(toast);
                visuals.Remove(entry);
            }
            foreach (var entry in added)
                AddVisual(entry);

            if (Animate)
            {
                ToastStack.UpdateLayout();
                foreach (var (entry, toast) in visuals)
                {
                    var offset = positions.TryGetValue(entry, out var previous)
                        ? previous - RestingTopOf(toast)
                        : toast.ActualHeight;
                    toast.Motion.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, 0, AnimationDuration)
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    });
                }
            }

            foreach (var entry in added)
                visuals[entry].Announce();
        }

        if (stack.Retiring is { } retiring && fading != retiring)
            StartRetirement(retiring);
        ScheduleExpiry();
    }

    private void AddVisual(OHsErrorToastEntry entry)
    {
        var toast = new OHsErrorToast(entry.Message)
        {
            FlowDirection = TextFlowDirection,
            Margin = new Thickness(0, (double)FindResource("Space.2"), 0, 0)
        };
        toast.PointerOverChanged += over =>
        {
            stack.SetReading(entry, over, clock.Elapsed);
            if (over) ResizeDetail(toast);
            ScheduleExpiry();
        };
        visuals.Add(entry, toast);
        ToastStack.Items.Add(toast);
    }

    private void StartRetirement(OHsErrorToastEntry entry)
    {
        fading = entry;
        var toast = visuals[entry];
        toast.IsHitTestVisible = false;
        toast.SetPointerOver(false);
        if (!Animate)
        {
            FinishRetirement(entry);
            return;
        }

        var fade = new DoubleAnimation(0, AnimationDuration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => FinishRetirement(entry);
        toast.BeginAnimation(OpacityProperty, fade);
    }

    private void FinishRetirement(OHsErrorToastEntry entry)
    {
        if (fading != entry) return;
        fading = null;
        stack.CompleteRetirement(entry, clock.Elapsed, Animate);
        Refresh();
    }

    private void ScheduleExpiry()
    {
        expiry.Stop();
        if (stack.NextExpiry is not { } next) return;
        var delay = next - clock.Elapsed;
        expiry.Interval = delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(1);
        expiry.Start();
    }

    private void OnExpiry(object? sender, EventArgs e)
    {
        stack.Expire(clock.Elapsed);
        Refresh();
    }

    private void ResizeOpenDetails()
    {
        foreach (var toast in visuals.Values)
            if (toast.IsDetailOpen) ResizeDetail(toast);
    }

    private void ResizeDetail(OHsErrorToast toast) =>
        toast.SetDetailHeight(Math.Min(TopOf(toast), RestingTopOf(toast)));

    private double TopOf(OHsErrorToast toast) => toast.TranslatePoint(new Point(), this).Y;

    private double RestingTopOf(OHsErrorToast toast) => TopOf(toast) - toast.Motion.Y;

    private static void StopAnimation(OHsErrorToast toast)
    {
        toast.Motion.BeginAnimation(TranslateTransform.YProperty, null);
        toast.BeginAnimation(OpacityProperty, null);
    }

    private static void OnTextFlowDirectionChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var host = (OHsErrorToastHost)sender;
        foreach (var toast in host.visuals.Values)
            toast.FlowDirection = (FlowDirection)e.NewValue;
    }
}
