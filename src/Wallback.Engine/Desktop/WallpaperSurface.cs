using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Wallback.Engine;

/// <summary>
/// Owns the two native windows that live behind the desktop icons: a black
/// backdrop and the video surface. All window work happens on a dedicated
/// message-pumping thread, so callers on the UI thread never block and the
/// windows always have a pump to answer Explorer.
/// </summary>
public sealed class WallpaperSurface : IDisposable
{
    private const string WindowClass = "WallbackSurfaceWindow";

    private static readonly object ClassGate = new();
    private static bool _classRegistered;

    private static readonly Native.WndProcDelegate WndProc =
        (hwnd, msg, wParam, lParam) => Native.DefWindowProc(hwnd, msg, wParam, lParam);

    private readonly ConcurrentQueue<Action> _tasks = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _stateLock = new();
    private readonly Thread _thread;

    private uint _threadId;
    private volatile bool _disposed;

    private IntPtr _worker;
    private IntPtr _backdrop;
    private IntPtr _video;
    private int _width;
    private int _height;
    private string? _lastError;

    public WallpaperSurface()
    {
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "Wallback desktop surface"
        };
        _thread.Start();

        // The thread registers its window class before signalling readiness.
        _ready.Wait(4000);
    }

    /// <summary>Native window that video output should be attached to.</summary>
    public IntPtr VideoHandle
    {
        get
        {
            lock (_stateLock)
            {
                return _video;
            }
        }
    }

    /// <summary>The desktop layer we are parented to (for diagnostics).</summary>
    public IntPtr HostHandle
    {
        get
        {
            lock (_stateLock)
            {
                return _worker;
            }
        }
    }

    public bool IsAttached
    {
        get
        {
            lock (_stateLock)
            {
                return _worker != IntPtr.Zero &&
                       _video != IntPtr.Zero &&
                       Native.IsWindow(_worker) &&
                       Native.IsWindow(_video);
            }
        }
    }

    /// <summary>Size of the desktop layer, in physical pixels.</summary>
    public Size ClientSize
    {
        get
        {
            lock (_stateLock)
            {
                return new Size(_width, _height);
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_stateLock)
            {
                return _lastError;
            }
        }
    }

    /// <summary>
    /// Finds (or re-finds) the desktop layer and creates the child windows.
    /// Safe to call repeatedly; it only recreates when Explorer changed.
    /// </summary>
    public bool Attach()
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            return Invoke(AttachCore);
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
            return false;
        }
    }

    /// <summary>Positions the video window inside the desktop layer.</summary>
    public void SetVideoBounds(int x, int y, int width, int height)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            Invoke(() =>
            {
                if (_video != IntPtr.Zero)
                {
                    Native.SetWindowPos(
                        _video,
                        new IntPtr(Native.HWND_TOP),
                        x,
                        y,
                        Math.Max(1, width),
                        Math.Max(1, height),
                        Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
                }

                return true;
            });
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    /// <summary>Removes the surface so the original Windows wallpaper returns.</summary>
    public void Clear()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            Invoke(() =>
            {
                DestroyCore();
                return true;
            });
        }
        catch
        {
            // The desktop thread may already be gone during shutdown.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Clear();
        _disposed = true;

        Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(2000);
        _ready.Dispose();
    }

    private void ThreadMain()
    {
        _threadId = Native.GetCurrentThreadId();

        // Force the thread message queue into existence before anyone posts.
        Native.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

        try
        {
            EnsureWindowClass();
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }

        _ready.Set();

        while (Native.GetMessage(out var message, IntPtr.Zero, 0, 0))
        {
            if (message.message == Native.WM_WALLBACK_TASK)
            {
                DrainTasks();
                continue;
            }

            Native.TranslateMessage(ref message);
            Native.DispatchMessage(ref message);
        }

        DrainTasks();
    }

    private void DrainTasks()
    {
        while (_tasks.TryDequeue(out var task))
        {
            try
            {
                task();
            }
            catch (Exception ex)
            {
                SetError(ex.Message);
            }
        }
    }

    private T Invoke<T>(Func<T> action)
    {
        if (!_ready.IsSet)
        {
            throw new InvalidOperationException("The desktop surface thread did not start.");
        }

        if (Environment.CurrentManagedThreadId == _thread.ManagedThreadId)
        {
            return action();
        }

        Exception? error = null;
        T result = default!;
        using var done = new ManualResetEventSlim(false);

        _tasks.Enqueue(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });

        if (!Native.PostThreadMessage(_threadId, Native.WM_WALLBACK_TASK, IntPtr.Zero, IntPtr.Zero))
        {
            throw new InvalidOperationException("The desktop surface thread is not available.");
        }

        if (!done.Wait(5000))
        {
            throw new TimeoutException("The desktop surface did not respond.");
        }

        if (error != null)
        {
            throw new InvalidOperationException(error.Message, error);
        }

        return result;
    }

    private bool AttachCore()
    {
        // Explorer restarts destroy the host and our children together. While
        // both still exist, re-attaching is just a cheap size check.
        if (_worker != IntPtr.Zero &&
            _video != IntPtr.Zero &&
            Native.IsWindow(_worker) &&
            Native.IsWindow(_video))
        {
            RefreshSizeCore();
            return true;
        }

        var host = DesktopLocator.FindWallpaperHost();
        if (host == IntPtr.Zero)
        {
            SetError("Explorer's desktop layer could not be found. Try restarting Explorer.");
            return false;
        }

        DestroyCore();

        _worker = host;
        GetDesktopSize(host, out var width, out var height);
        _width = width;
        _height = height;

        var instance = Native.GetModuleHandle(null);
        const uint style = Native.WS_CHILD | Native.WS_VISIBLE | Native.WS_CLIPCHILDREN | Native.WS_CLIPSIBLINGS;

        _backdrop = Native.CreateWindowEx(
            Native.WS_EX_NOACTIVATE,
            WindowClass,
            null,
            style,
            0,
            0,
            width,
            height,
            host,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);

        if (_backdrop == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the wallpaper backdrop.");
        }

        _video = Native.CreateWindowEx(
            Native.WS_EX_NOACTIVATE,
            WindowClass,
            null,
            style,
            0,
            0,
            width,
            height,
            host,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);

        if (_video == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the wallpaper surface.");
        }

        // Backdrop at the bottom of the child stack, video just above it.
        Native.SetWindowPos(
            _backdrop,
            new IntPtr(Native.HWND_BOTTOM),
            0,
            0,
            width,
            height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        Native.SetWindowPos(
            _video,
            new IntPtr(Native.HWND_TOP),
            0,
            0,
            width,
            height,
            Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        SetError(null);
        return true;
    }

    private void RefreshSizeCore()
    {
        GetDesktopSize(_worker, out var width, out var height);
        if (width == _width && height == _height)
        {
            return;
        }

        _width = width;
        _height = height;

        if (_backdrop != IntPtr.Zero)
        {
            Native.SetWindowPos(
                _backdrop,
                new IntPtr(Native.HWND_BOTTOM),
                0,
                0,
                width,
                height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        if (_video != IntPtr.Zero)
        {
            Native.SetWindowPos(
                _video,
                new IntPtr(Native.HWND_TOP),
                0,
                0,
                width,
                height,
                Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }
    }

    private void DestroyCore()
    {
        if (_video != IntPtr.Zero)
        {
            if (Native.IsWindow(_video))
            {
                Native.DestroyWindow(_video);
            }

            _video = IntPtr.Zero;
        }

        if (_backdrop != IntPtr.Zero)
        {
            if (Native.IsWindow(_backdrop))
            {
                Native.DestroyWindow(_backdrop);
            }

            _backdrop = IntPtr.Zero;
        }

        _worker = IntPtr.Zero;
        _width = 0;
        _height = 0;
    }

    private static void GetDesktopSize(IntPtr host, out int width, out int height)
    {
        if (host != IntPtr.Zero && Native.GetClientRect(host, out var rect) && rect.Width > 0 && rect.Height > 0)
        {
            width = rect.Width;
            height = rect.Height;
            return;
        }

        width = Math.Max(1, Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN));
        height = Math.Max(1, Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));
    }

    private static void EnsureWindowClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered)
            {
                return;
            }

            var windowClass = new Native.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<Native.WNDCLASSEX>(),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(WndProc),
                hInstance = Native.GetModuleHandle(null),
                hCursor = Native.LoadCursor(IntPtr.Zero, new IntPtr(Native.IDC_ARROW)),
                hbrBackground = Native.GetStockObject(Native.BLACK_BRUSH),
                lpszClassName = WindowClass
            };

            var atom = Native.RegisterClassEx(ref windowClass);
            if (atom == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 1410) // ERROR_CLASS_ALREADY_EXISTS
                {
                    throw new Win32Exception(error, "Could not register the wallpaper window class.");
                }
            }

            _classRegistered = true;
        }
    }

    private void SetError(string? message)
    {
        lock (_stateLock)
        {
            _lastError = message;
        }
    }
}
