using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace AppleMusicRpc.Services;

internal static class NativeWindowAppearance
{
    // Keep an opaque HWND so text uses the normal ClearType rendering path.
    // Round the native window rather than clipping the WPF visual tree.
    public static void UpdateCorners(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        const int cornerPreferenceAttribute = 33;
        var roundCorners = 2;
        if (DwmSetWindowAttribute(handle, cornerPreferenceAttribute, ref roundCorners, sizeof(int)) == 0) return;

        // Windows 10 has no DWM corner preference. The OS owns a successful region.
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);
        if (width <= 0 || height <= 0) return;
        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1,
            (int)Math.Round(16 * dpi.DpiScaleX), (int)Math.Round(16 * dpi.DpiScaleY));
        if (region != IntPtr.Zero && SetWindowRgn(handle, region, true) == 0) DeleteObject(region);
    }

    public static void UpdatePopupCorners(FrameworkElement content)
    {
        if (PresentationSource.FromVisual(content) is not HwndSource source ||
            !GetWindowRect(source.Handle, out var bounds)) return;
        var dpi = VisualTreeHelper.GetDpi(content);
        var region = CreateRoundRectRgn(0, 0, bounds.Right - bounds.Left + 1, bounds.Bottom - bounds.Top + 1,
            (int)Math.Round(18 * dpi.DpiScaleX), (int)Math.Round(18 * dpi.DpiScaleY));
        // Native clipping keeps the popup opaque, preserving normal text smoothing.
        if (region != IntPtr.Zero && SetWindowRgn(source.Handle, region, true) == 0) DeleteObject(region);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out WindowRect bounds);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr window, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr value);
}
