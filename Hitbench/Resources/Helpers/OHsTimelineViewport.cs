namespace Hitbench.Resources.Helpers;

public static class OHsTimelineViewport
{
    public static (double Left, double Width) GetOverviewBounds(double offset, double viewportWidth, double contentWidth, double overviewWidth)
    {
        if (!double.IsFinite(offset) || !IsPositive(viewportWidth) || !IsPositive(contentWidth) || !IsPositive(overviewWidth)) return (0, 0);
        var left = Math.Clamp(offset, 0, contentWidth);
        var right = Math.Clamp(offset + viewportWidth, 0, contentWidth);
        return right <= left ? (0, 0) : (left / contentWidth * overviewWidth, (right - left) / contentWidth * overviewWidth);
    }

    public static double? GetOverviewOffset(double overviewX, double overviewWidth, double contentWidth, double viewportWidth, double minimum, double maximum) =>
        double.IsFinite(overviewX) && IsPositive(overviewWidth) && IsPositive(contentWidth) && IsPositive(viewportWidth) && ValidBounds(minimum, maximum)
            ? Math.Clamp(overviewX / overviewWidth * contentWidth - viewportWidth / 2, minimum, maximum) : null;

    public static double? GetOverviewDragOffset(double initialOffset, double deltaX, double overviewWidth, double contentWidth, double minimum, double maximum) =>
        double.IsFinite(initialOffset) && double.IsFinite(deltaX) && IsPositive(overviewWidth) && IsPositive(contentWidth) && ValidBounds(minimum, maximum)
            ? Math.Clamp(initialOffset + deltaX / overviewWidth * contentWidth, minimum, maximum) : null;

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;

    private static bool ValidBounds(double minimum, double maximum) => double.IsFinite(minimum) && double.IsFinite(maximum) && minimum <= maximum;

    public static (double Minimum, double Maximum) GetHorizontalBounds(double contentWidth, double viewportWidth,
        double edgePadding, double minimumContentX, double maximumContentX)
    {
        if (!double.IsFinite(contentWidth) || contentWidth <= 0 || !double.IsFinite(viewportWidth) || viewportWidth <= 0 ||
            !double.IsFinite(edgePadding) || edgePadding < 0 || !double.IsFinite(minimumContentX) || !double.IsFinite(maximumContentX)) return (0, 0);
        var minimum = Math.Min(0, minimumContentX) - edgePadding;
        return (minimum, Math.Max(minimum, Math.Max(contentWidth, maximumContentX) + edgePadding - viewportWidth));
    }

    public static (double Minimum, double Maximum) GetHorizontalBounds(double contentWidth, double viewportWidth, double edgePadding)
    {
        if (!double.IsFinite(contentWidth) || contentWidth <= 0 || !double.IsFinite(viewportWidth) || viewportWidth <= 0 ||
            !double.IsFinite(edgePadding) || edgePadding < 0) return (0, 0);
        return (-edgePadding, Math.Max(-edgePadding, contentWidth + edgePadding - viewportWidth));
    }

    public static double GetCenteredOffset(TimeSpan position, TimeSpan duration, double contentWidth, double viewportWidth) =>
        duration > TimeSpan.Zero && double.IsFinite(contentWidth) && contentWidth > 0 && double.IsFinite(viewportWidth) && viewportWidth > 0
            ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1) * contentWidth - viewportWidth / 2 : 0;

    public static TimeSpan? GetPositionAt(double viewportX, double horizontalOffset, double contentWidth, TimeSpan duration) =>
        duration > TimeSpan.Zero && double.IsFinite(contentWidth) && contentWidth > 0 && double.IsFinite(viewportX) && double.IsFinite(horizontalOffset)
            ? TimeSpan.FromTicks((long)(Math.Clamp((viewportX + horizontalOffset) / contentWidth, 0, 1) * duration.Ticks)) : null;

    public static double GetDragOffset(double initialOffset, double initialPointer, double pointer, double minimum, double maximum) =>
        double.IsFinite(initialOffset) && double.IsFinite(initialPointer) && double.IsFinite(pointer) && double.IsFinite(minimum) &&
        double.IsFinite(maximum) && minimum <= maximum ? Math.Clamp(initialOffset - (pointer - initialPointer), minimum, maximum) : 0;
}