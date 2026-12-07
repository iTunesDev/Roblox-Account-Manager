using System.Runtime.InteropServices;

namespace RobloxAccountManager.Services;

/// <summary>
/// Tells a Roblox window you closed yourself apart from one that crashed or got dropped, so
/// auto-rejoin doesn't keep reopening a window you meant to close.
///
/// A window you close yourself is the one you were using a moment ago (clicking its X, Alt+F4 or
/// "Leave" all make it the active window first), or you closed it from the taskbar, and you were at
/// the keyboard or mouse just then. A crash or disconnect while you're away, or while you're using
/// another window, doesn't look like that, so those still get reopened.
/// </summary>
public sealed class CloseWatcher : IDisposable
{
    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    private const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;

    /// <summary>How long before we notice the exit the window may have been in use. The check runs every 3 seconds.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromSeconds(8);

    private readonly WinEventProc _proc; // kept alive so the hook's callback isn't collected
    private readonly IntPtr _hook;
    private readonly Dictionary<int, DateTime> _lastActive = new();
    private int _activePid;
    private DateTime _taskbarAt = DateTime.MinValue;

    /// <summary>Create on the UI thread: the hook reports through that thread's message loop.</summary>
    public CloseWatcher()
    {
        _proc = OnForeground;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT);
        Record(GetForegroundWindow());
    }

    private void OnForeground(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time) => Record(hwnd);

    private void Record(IntPtr hwnd)
    {
        var now = DateTime.Now;
        // The window that was active until now was in use up to this moment.
        if (_activePid != 0) _lastActive[_activePid] = now;
        _activePid = 0;
        if (hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out var pid);
        _activePid = (int)pid;
        _lastActive[_activePid] = now;
        if (IsTaskbar(hwnd)) _taskbarAt = now;
        if (_lastActive.Count > 200) Prune(now);
    }

    private static bool IsTaskbar(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        var name = sb.ToString();
        return name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "TaskListThumbnailWnd" or "Xaml_WindowedPopupClass";
    }

    private void Prune(DateTime now)
    {
        foreach (var pid in _lastActive.Where(kv => now - kv.Value > TimeSpan.FromMinutes(1)).Select(kv => kv.Key).ToList())
            _lastActive.Remove(pid);
    }

    private static TimeSpan SinceLastInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.MaxValue;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    /// <summary>Call when <paramref name="pid"/> has just been found gone.</summary>
    public bool LooksClosedByUser(int pid)
    {
        if (SinceLastInput() > Recent) return false;
        var now = DateTime.Now;
        var wasActive = pid == _activePid || (_lastActive.TryGetValue(pid, out var t) && now - t <= Recent);
        var fromTaskbar = now - _taskbarAt <= Recent;
        return wasActive || fromTaskbar;
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
    }
}
