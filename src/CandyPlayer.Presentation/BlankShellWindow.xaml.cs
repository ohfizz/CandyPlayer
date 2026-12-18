using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CandyPlayer;

public partial class BlankShellWindow : Window
{
    public BlankShellWindow()
    {
        InitializeComponent();
        StateChanged += (_, _) => ApplyWindowShape();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.AddHook(WndProc);
        ApplyWindowShape();
        var preference = 2;
        DwmSetWindowAttribute(source.Handle, 33, ref preference, 4);
        var border = 0x0052414C;
        DwmSetWindowAttribute(source.Handle, 34, ref border, 4);
        var margins = new WindowMargins { Left = 1, Right = 1, Top = 1, Bottom = 1 };
        DwmExtendFrameIntoClientArea(source.Handle, ref margins);
    }

    private void ApplyWindowShape()
    {
        var maximised = WindowState == WindowState.Maximized;
        MaxGlyph.Text = maximised ? "\uE923" : "\uE922";
        WindowEdge.BorderThickness = maximised ? new Thickness(0) : new Thickness(1);
        WindowEdge.CornerRadius = maximised ? new CornerRadius(0) : new CornerRadius(12);
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0024)
            return IntPtr.Zero;
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return IntPtr.Zero;
        var fit = WindowWorkArea.Fit(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom, info.rcMonitor.Left, info.rcMonitor.Top);
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        mmi.ptMaxPosition.X = fit.X;
        mmi.ptMaxPosition.Y = fit.Y;
        mmi.ptMaxSize.X = fit.Width;
        mmi.ptMaxSize.Y = fit.Height;
        Marshal.StructureToPtr(mmi, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref WindowMargins margins);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowMargins
    {
        public int Left, Right, Top, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }
}
