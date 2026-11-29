using Hitbench.Core.Entities;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitbench.Resources.CustomControls;

public sealed class OHsColorPicker : Control
{
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(nameof(SelectedColor), typeof(string), typeof(OHsColorPicker), new FrameworkPropertyMetadata("#FF0000", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender, OnColorChanged), v => RgbColor.TryParse(v as string, out _));
    public static readonly DependencyProperty HueProperty = DependencyProperty.Register(nameof(Hue), typeof(double), typeof(OHsColorPicker), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((OHsColorPicker)d).UpdateRgb()), v => v is double h && double.IsFinite(h) && h is >= 0 and <= 360);

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(double), typeof(OHsColorPicker),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender),
        value => value is double radius && double.IsFinite(radius) && radius >= 0);

    public string SelectedColor { get => (string)GetValue(SelectedColorProperty); set => SetValue(SelectedColorProperty, value); }
    public double Hue { get => (double)GetValue(HueProperty); set => SetValue(HueProperty, value); }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    private double saturation = 1, value = 1;
    private bool updating;

    public OHsColorPicker()
    {
        Focusable = true;
        IsMouseCapturedChanged += (_, _) => InvalidateVisual();
        IsEnabledChanged += (_, _) => { if (!IsEnabled && IsMouseCaptured) ReleaseMouseCapture(); };
    }

    private static void OnColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var picker = (OHsColorPicker)d;
        if (picker.updating) return;
        RgbColor.TryParse((string)e.NewValue, out var rgb); var hsv = rgb.ToHsv();
        picker.updating = true;
        try { picker.saturation = hsv.Saturation; picker.value = hsv.Value; if (hsv.Saturation > 0 && hsv.Value > 0) picker.SetCurrentValue(HueProperty, hsv.Hue); }
        finally { picker.updating = false; }
    }

    private void UpdateRgb()
    {
        if (updating) return;
        updating = true;
        try { SetCurrentValue(SelectedColorProperty, RgbColor.FromHsv(Hue, saturation, value).ToHex()); }
        finally { updating = false; }
        InvalidateVisual();
    }

    public void SelectAt(Point point)
    {
        if (!IsEnabled || ActualWidth <= 0 || ActualHeight <= 0 || !double.IsFinite(point.X) || !double.IsFinite(point.Y)) return;
        var x = Math.Clamp(point.X / ActualWidth, 0, 1);
        saturation = FlowDirection == FlowDirection.RightToLeft ? 1 - x : x;
        value = 1 - Math.Clamp(point.Y / ActualHeight, 0, 1); UpdateRgb();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); if (!IsEnabled) return; Focus(); CaptureMouse(); SelectAt(e.GetPosition(this)); e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); if (IsMouseCaptured) SelectAt(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) { SelectAt(e.GetPosition(this)); ReleaseMouseCapture(); e.Handled = true; }
        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e); if (!IsEnabled) return;
        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? .1 : .01;
        var direction = FlowDirection == FlowDirection.RightToLeft ? -1 : 1;
        switch (e.Key) { case Key.Left: saturation = Math.Clamp(saturation - step * direction, 0, 1); break; case Key.Right: saturation = Math.Clamp(saturation + step * direction, 0, 1); break; case Key.Up: value = Math.Clamp(value + step, 0, 1); break; case Key.Down: value = Math.Clamp(value - step, 0, 1); break; default: return; }
        UpdateRgb(); e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new OHsColorPickerAutomationPeer(this);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var bounds = new Rect(RenderSize);
        var radius = Math.Min(CornerRadius, Math.Min(bounds.Width, bounds.Height) / 2);
        var rgb = RgbColor.FromHsv(Hue, 1, 1);
        var hue = Color.FromRgb(rgb.R, rgb.G, rgb.B);
        // Spectrum endpoints are color data, rather than application chrome.
        var spectrum = new LinearGradientBrush(Colors.White, hue, 0);
        var rightToLeft = FlowDirection == FlowDirection.RightToLeft;
        if (rightToLeft)
        {
            spectrum.StartPoint = new Point(1, .5);
            spectrum.EndPoint = new Point(0, .5);
        }

        dc.PushClip(new RectangleGeometry(bounds, radius, radius));
        dc.DrawRectangle(spectrum, null, bounds);
        dc.DrawRectangle(new LinearGradientBrush(Colors.Transparent, Colors.Black, 90), null, bounds);

        var highContrast = SystemParameters.HighContrast;
        var outer = highContrast ? SystemColors.WindowBrush : TryFindResource("Brush.Background.Main") as Brush ?? SystemColors.WindowBrush;
        var inner = highContrast ? SystemColors.WindowTextBrush : TryFindResource("Brush.Text.Primary") as Brush ?? SystemColors.WindowTextBrush;
        var inset = Math.Max(6, radius);
        var insetX = Math.Min(inset, bounds.Width / 2);
        var insetY = Math.Min(inset, bounds.Height / 2);
        var x = (rightToLeft ? 1 - saturation : saturation) * bounds.Width;
        var point = new Point(Math.Clamp(x, insetX, bounds.Width - insetX),
            Math.Clamp((1 - value) * bounds.Height, insetY, bounds.Height - insetY));
        dc.DrawEllipse(null, new Pen(outer, 4), point, 4, 4);
        dc.DrawEllipse(null, new Pen(inner, 2), point, 4, 4);
        dc.Pop();

        var edge = highContrast ? SystemColors.WindowTextBrush : BorderBrush;
        if (IsMouseCaptured && bounds.Width > 5 && bounds.Height > 5)
        {
            var pressed = highContrast ? SystemColors.HighlightBrush : BorderBrush;
            var pressedRadius = Math.Max(0, radius - 2.5);
            dc.DrawRoundedRectangle(null, new Pen(pressed, 1),
                new Rect(2.5, 2.5, bounds.Width - 5, bounds.Height - 5), pressedRadius, pressedRadius);
            edge = highContrast ? SystemColors.WindowTextBrush : TryFindResource("Brush.Border.Control") as Brush ?? edge;
        }

        var edgeRadius = Math.Max(0, radius - .5);
        dc.DrawRoundedRectangle(null, new Pen(edge, 1),
            new Rect(.5, .5, Math.Max(0, bounds.Width - 1), Math.Max(0, bounds.Height - 1)), edgeRadius, edgeRadius);
    }
}