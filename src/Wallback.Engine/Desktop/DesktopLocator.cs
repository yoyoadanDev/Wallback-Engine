namespace Wallback.Engine;

/// <summary>
/// Locates the Explorer window that paints the desktop wallpaper.
/// </summary>
/// <remarks>
/// Explorer keeps the icons in a <c>SHELLDLL_DefView</c> hosted by a
/// <c>WorkerW</c> (or, on some builds, by <c>Progman</c>). The live wallpaper
/// layer is the next <c>WorkerW</c> sibling: a window we can parent a child to
/// that sits above the wallpaper but below the icon view. Sending
/// <c>0x052C</c> to Progman asks Explorer to create that layer if it is not
/// there yet. This is the same technique used by most Windows live-wallpaper
/// tools; it survives Explorer restarts because we look it up again.
/// </remarks>
internal static class DesktopLocator
{
    private const uint SpawnWorkerMessage = 0x052C;

    public static IntPtr FindWallpaperHost()
    {
        var host = Locate();
        if (host != IntPtr.Zero)
        {
            return host;
        }

        var progman = Native.FindWindow("Progman", null);

        if (progman != IntPtr.Zero)
        {
            // Ask Explorer to fork the wallpaper layer. The two calls cover the
            // different behaviours seen on Windows 10 and Windows 11.
            Native.SendMessageTimeout(progman, SpawnWorkerMessage, new IntPtr(0xD), IntPtr.Zero, Native.SMTO_NORMAL, 1000, out _);
            Native.SendMessageTimeout(progman, SpawnWorkerMessage, new IntPtr(0xD), new IntPtr(1), Native.SMTO_NORMAL, 1000, out _);
        }

        return Locate();
    }

    private static IntPtr Locate()
    {
        var progman = Native.FindWindow("Progman", null);

        // Find the window that owns the icon view.
        IntPtr defViewHost = IntPtr.Zero;
        Native.EnumWindows((hwnd, _) =>
        {
            if (Native.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                defViewHost = hwnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        if (defViewHost != IntPtr.Zero)
        {
            // The wallpaper WorkerW is the next sibling after the icon host.
            var sibling = Native.FindWindowEx(IntPtr.Zero, defViewHost, "WorkerW", null);
            if (sibling != IntPtr.Zero)
            {
                return sibling;
            }
        }

        // Windows 11 24H2+ can keep the wallpaper WorkerW inside Progman.
        if (progman != IntPtr.Zero)
        {
            var child = Native.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (child != IntPtr.Zero &&
                Native.FindWindowEx(child, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero)
            {
                return child;
            }
        }

        // Last resort: a visible, desktop-sized WorkerW with no icon view.
        var desktopWidth = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN);
        var desktopHeight = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
        IntPtr candidate = IntPtr.Zero;

        Native.EnumWindows((hwnd, _) =>
        {
            if (Native.ClassNameOf(hwnd) != "WorkerW" || !Native.IsWindowVisible(hwnd))
            {
                return true;
            }

            if (Native.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                return true;
            }

            if (!Native.GetClientRect(hwnd, out var rect))
            {
                return true;
            }

            if (rect.Width >= desktopWidth * 0.9 && rect.Height >= desktopHeight * 0.9)
            {
                candidate = hwnd;
            }

            return true;
        }, IntPtr.Zero);

        return candidate;
    }
}
