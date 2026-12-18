using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using CandyPlayer.Application.Library;
using CandyPlayer.Application.Playback;

namespace CandyPlayer;

public partial class MainWindow : Window
{
    private readonly GlobalHotkeyService _hotkeys;
    private readonly ShellViewModel _shell;
    private readonly System.Windows.Forms.NotifyIcon _tray;
    private BlankShellWindow? _blank;
    private bool _exit;

    public MainWindow(ShellViewModel shell, GlobalHotkeyService hotkeys, MusicLibraryService library)
    {
        InitializeComponent();
        _shell = shell;
        _hotkeys = hotkeys;
        DataContext = shell;
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = "CandyPlayer",
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Visible = true
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Open CandyPlayer", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => RestoreFromTray();
        StateChanged += (_, _) => ApplyWindowShape();
        SizeChanged += (_, _) => ApplyResponsiveLayout();
        Loaded += (_, _) => ApplyResponsiveLayout();
        shell.Settings.ShortcutsChanged += (_, _) => RegisterHotkeys();
        Drop += OnDropFiles;
        SeekSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => shell.Player.UserSeeking = true));
        SeekSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            shell.Player.UserSeeking = false;
            shell.Player.CommitSeek(SeekSlider.Value);
        }));
        SeekSlider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (!shell.Player.UserSeeking)
                shell.Player.CommitSeek(SeekSlider.Value);
        };
        library.Changed += (_, _) => { };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.AddHook(WndProc);
        ApplyWindowShape();
        EnableRoundedShadow(source.Handle);
        _hotkeys.Attach(source.Handle, action => Dispatcher.Invoke(() => _shell.HandleShortcut(action)));
        RegisterHotkeys();
    }

    private void ApplyWindowShape()
    {
        var maximised = WindowState == WindowState.Maximized;
        MaxGlyph.Text = maximised ? "\uE923" : "\uE922";
        WindowEdge.BorderThickness = maximised ? new Thickness(0) : new Thickness(1);
        WindowEdge.CornerRadius = maximised ? new CornerRadius(0) : new CornerRadius(12);
    }

    private void ApplyResponsiveLayout()
    {
        var width = ActualWidth;
        var compact = width < 1080;
        _shell.Compact = compact;
        SidebarColumn.Width = new GridLength(compact ? 76 : 248);
        VolumeSlider.Width = compact ? 72 : 108;
        if (width < 1180)
            _shell.NowPlayingOpen = false;
        else if (width > 1420)
            _shell.NowPlayingOpen = true;
        HeaderBar.Margin = new Thickness(28, 8, _shell.NowPlayingOpen ? 16 : 150, 0);
    }

    private static void EnableRoundedShadow(IntPtr handle)
    {
        var preference = 2;
        DwmSetWindowAttribute(handle, 33, ref preference, 4);
        var border = 0x0052414C;
        DwmSetWindowAttribute(handle, 34, ref border, 4);
        var margins = new WindowMargins { Left = 1, Right = 1, Top = 1, Bottom = 1 };
        DwmExtendFrameIntoClientArea(handle, ref margins);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref WindowMargins margins);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowMargins
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _shell.SearchOpen)
        {
            _shell.CloseSearchCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && _shell.SearchOpen && e.OriginalSource == SearchBox)
        {
            _shell.AcceptSearch();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _shell.NavigateCommand.Execute(AppPage.Library);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _shell.Library.ImportCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (e.OriginalSource is System.Windows.Controls.TextBox)
            return;
        if (e.Key == Key.Space)
        {
            _shell.HandleShortcut("PlayPause");
            e.Handled = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exit && _shell.Settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (_exit)
            return;

        _exit = true;
        _hotkeys.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Dispatcher.BeginInvoke(() => System.Windows.Application.Current.Shutdown());
    }

    private void RegisterHotkeys()
    {
        var failed = _hotkeys.Register(_shell.Settings.Shortcuts.Select(row => row.ToBinding()).ToList());
        if (failed.Count > 0)
            _shell.Settings.ShortcutConflicts = "Could not register: " + string.Join(", ", failed);
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void OpenYouTubeClick(object sender, RoutedEventArgs e)
    {
        if (_blank is { IsVisible: true })
        {
            if (_blank.WindowState == WindowState.Minimized)
                _blank.WindowState = WindowState.Normal;
            _blank.Activate();
            return;
        }

        _blank = new BlankShellWindow { Left = Left + 36, Top = Top + 36 };
        _blank.Closed += (_, _) => _blank = null;
        _blank.Show();
    }

    private void OpenMini(object sender, RoutedEventArgs e)
    {
        var mini = App.Services.GetRequiredService<MiniPlayerWindow>();
        mini.DataContext = _shell.Player;
        mini.Topmost = _shell.Settings.MiniTopmost;
        mini.Show();
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _exit = true;
        Close();
    }

    private void OnDropFiles(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;
        var files = ((string[])e.Data.GetData(DataFormats.FileDrop)).Where(File.Exists).ToArray();
        if (files.Length == 0)
            return;
        _ = _shell.Library.ImportPaths(files);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;
        const int WM_HOTKEY = 0x0312;
        if (msg == WM_HOTKEY)
        {
            _hotkeys.Handle(wParam.ToInt32());
            handled = true;
        }
        else if (msg == WM_GETMINMAXINFO)
        {
            ApplyWorkArea(hwnd, lParam);
            handled = true;
        }

        return IntPtr.Zero;
    }

    private static void ApplyWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return;
        var fit = WindowWorkArea.Fit(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom, info.rcMonitor.Left, info.rcMonitor.Top);
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        mmi.ptMaxPosition.X = fit.X;
        mmi.ptMaxPosition.Y = fit.Y;
        mmi.ptMaxSize.X = fit.Width;
        mmi.ptMaxSize.Y = fit.Height;
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }
}
