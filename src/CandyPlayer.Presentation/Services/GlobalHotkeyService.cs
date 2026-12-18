using System.Runtime.InteropServices;
using CandyPlayer.Domain.Settings;

namespace CandyPlayer;

public sealed class GlobalHotkeyService : IDisposable
{
    private readonly Dictionary<int, string> _actions = [];
    private IntPtr _handle;
    private Action<string>? _invoke;

    public void Attach(IntPtr handle, Action<string> invoke)
    {
        _handle = handle;
        _invoke = invoke;
    }

    public IReadOnlyList<string> Register(IReadOnlyList<ShortcutBinding> shortcuts)
    {
        Unregister();
        var failures = new List<string>();
        var id = 1;
        foreach (var shortcut in shortcuts)
        {
            if (shortcut.VirtualKey == 0 || _handle == 0)
                continue;
            if (!RegisterHotKey(_handle, id, (uint)(shortcut.Modifiers | 0x4000), (uint)shortcut.VirtualKey))
                failures.Add(ShortcutAction.Display(shortcut.Action));
            else
                _actions[id] = shortcut.Action;
            id++;
        }

        return failures;
    }

    public void Handle(int id)
    {
        if (_actions.TryGetValue(id, out var action))
            _invoke?.Invoke(action);
    }

    public void Unregister()
    {
        if (_handle == 0)
            return;
        foreach (var id in _actions.Keys)
            UnregisterHotKey(_handle, id);
        _actions.Clear();
    }

    public void Dispose() => Unregister();

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

public static class WindowWorkArea
{
    public static (int X, int Y, int Width, int Height) Fit(int workLeft, int workTop, int workRight, int workBottom, int monitorLeft, int monitorTop) =>
        (workLeft - monitorLeft, workTop - monitorTop, Math.Max(0, workRight - workLeft), Math.Max(0, workBottom - workTop));
}
