using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LiveIsland.Probe;

public sealed class PrivacyStateMonitor : IDisposable
{
    private readonly DispatcherTimer _fullscreenTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private bool _isLocked;
    private bool _isFullscreen;
    private IntPtr _ownWindow;

    public PrivacyStateMonitor()
    {
        _fullscreenTimer.Tick += (_, _) => UpdateFullscreenState();
    }

    public bool IsPrivate => _isLocked || _isFullscreen;

    public event EventHandler<bool>? PrivacyStateChanged;

    public void Start(Window window)
    {
        _ownWindow = new WindowInteropHelper(window).Handle;
        SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
        _fullscreenTimer.Start();
        UpdateFullscreenState();
    }

    private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        var wasPrivate = IsPrivate;
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _isLocked = true;
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            _isLocked = false;
        }

        NotifyIfChanged(wasPrivate);
    }

    private void UpdateFullscreenState()
    {
        var wasPrivate = IsPrivate;
        var foreground = GetForegroundWindow();
        _isFullscreen = foreground != IntPtr.Zero && foreground != _ownWindow && IsWindowCoveringMonitor(foreground);
        NotifyIfChanged(wasPrivate);
    }

    private void NotifyIfChanged(bool previous)
    {
        if (previous != IsPrivate)
        {
            PrivacyStateChanged?.Invoke(this, IsPrivate);
        }
    }

    private static bool IsWindowCoveringMonitor(IntPtr window)
    {
        if (!GetWindowRect(window, out var windowRect))
        {
            return false;
        }

        var monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
        var monitorInfo = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref monitorInfo))
        {
            return false;
        }

        const int tolerance = 2;
        return windowRect.Left <= monitorInfo.Monitor.Left + tolerance &&
               windowRect.Top <= monitorInfo.Monitor.Top + tolerance &&
               windowRect.Right >= monitorInfo.Monitor.Right - tolerance &&
               windowRect.Bottom >= monitorInfo.Monitor.Bottom - tolerance;
    }

    public void Dispose()
    {
        _fullscreenTimer.Stop();
        SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rectangle);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);
}
