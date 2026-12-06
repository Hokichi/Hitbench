using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Hitbench.Services.Ui;

internal static class WindowWorkArea
{
    public static Size GetClientSize(Window window) => GetBounds(window)?.Size ?? Size.Empty;

    internal static Rect? GetBounds(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || HwndSource.FromHwnd(handle)?.CompositionTarget is not { } target) return null;
        var monitor = MonitorFromWindow(handle, 2);
        var info = new NativeMonitorInfo { Size = Marshal.SizeOf<NativeMonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info) || info.WorkArea.Right <= info.WorkArea.Left ||
            info.WorkArea.Bottom <= info.WorkArea.Top) return null;
        // The borderless native frame makes maximized content fill the monitor's work area.
        var pixels = new Rect(info.WorkArea.Left, info.WorkArea.Top,
            info.WorkArea.Right - info.WorkArea.Left, info.WorkArea.Bottom - info.WorkArea.Top);
        return PopupPlacement.ToWpfBounds(pixels, target.TransformFromDevice);
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref NativeMonitorInfo info);
}
