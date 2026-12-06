using System.Runtime.InteropServices;

namespace Wallback.Engine;

/// <summary>
/// Decides when the reel should rest: on battery, when a fullscreen app owns
/// the screen, or while the session is locked. Polling is deliberately slow
/// (3 s) so the engine stays invisible in Task Manager.
/// </summary>
public sealed class PausePolicy : IDisposable
{
    private readonly object _sync = new();
    private readonly Timer _timer;

    private bool _sessionSuspended;
    private bool _lastShouldPause;
    private volatile bool _disposed;

    public PausePolicy()
    {
        _timer = new Timer(_ => Evaluate(), null, 2500, 3000);
    }

    public bool PauseOnBattery { get; set; } = true;

    public bool PauseOnFullscreen { get; set; } = true;

    public bool IsPaused
    {
        get
        {
            lock (_sync)
            {
                return _lastShouldPause;
            }
        }
    }

    public event EventHandler<bool>? PauseStateChanged;

    public void SetSessionSuspended(bool suspended)
    {
        lock (_sync)
        {
            _sessionSuspended = suspended;
        }

        Evaluate();
    }

    /// <summary>Re-evaluates immediately (used after a settings or power change).</summary>
    public void Refresh() => Evaluate();

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }

    private void Evaluate()
    {
        if (_disposed)
        {
            return;
        }

        bool shouldPause;

        lock (_sync)
        {
            shouldPause = _sessionSuspended ||
                          (PauseOnBattery && IsOnBattery()) ||
                          (PauseOnFullscreen && IsForegroundFullscreen());

            if (shouldPause == _lastShouldPause)
            {
                return;
            }

            _lastShouldPause = shouldPause;
        }

        PauseStateChanged?.Invoke(this, shouldPause);
    }

    private static bool IsOnBattery()
    {
        if (!Native.GetSystemPowerStatus(out var status))
        {
            return false;
        }

        // 0 = offline (battery), 255 = unknown.
        return status.ACLineStatus == 0;
    }

    private static bool IsForegroundFullscreen()
    {
        var foreground = Native.GetForegroundWindow();
        if (foreground == IntPtr.Zero || !Native.IsWindowVisible(foreground))
        {
            return false;
        }

        var className = Native.ClassNameOf(foreground);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow" or "Windows.UI.Core.CoreWindow" or "ForegroundStaging")
        {
            return false;
        }

        if (!Native.GetWindowRect(foreground, out var window))
        {
            return false;
        }

        var monitor = Native.MonitorFromWindow(foreground, Native.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var info = new Native.MONITORINFO
        {
            cbSize = (uint)Marshal.SizeOf<Native.MONITORINFO>()
        };

        if (!Native.GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        const int tolerance = 2;
        var bounds = info.rcMonitor;

        return window.Left <= bounds.Left + tolerance &&
               window.Top <= bounds.Top + tolerance &&
               window.Right >= bounds.Right - tolerance &&
               window.Bottom >= bounds.Bottom - tolerance;
    }
}
