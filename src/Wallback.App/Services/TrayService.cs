using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Wallback.Engine;
using Forms = System.Windows.Forms;

namespace Wallback.App;

/// <summary>
/// The little brass pencil in the notification area. Right-click for quick
/// controls; double-click to reopen the atelier.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly WallbackEngine _engine;
    private readonly WallbackSettings _settings;
    private readonly Forms.NotifyIcon _icon;
    private readonly Icon _ownedIcon;
    private readonly ContextMenu _menu;
    private readonly MenuItem _playItem;
    private readonly MenuItem _muteItem;
    private readonly MenuItem _startupItem;
    private readonly Dictionary<WallpaperFit, MenuItem> _fitItems = new();

    private bool _disposed;

    public TrayService(WallbackEngine engine, WallbackSettings settings)
    {
        _engine = engine;
        _settings = settings;

        _ownedIcon = LoadIcon();
        _icon = new Forms.NotifyIcon
        {
            Icon = _ownedIcon,
            Text = "Wallback Engine — live desktop wallpaper",
            Visible = true
        };
        _icon.MouseUp += OnMouseUp;
        _icon.DoubleClick += (_, _) => ShowRequested?.Invoke();

        _menu = new ContextMenu { MinWidth = 238 };

        var openItem = new MenuItem { Header = "Open Wallback" };
        openItem.Click += (_, _) => ShowRequested?.Invoke();

        _playItem = new MenuItem { Header = "Pause the reel" };
        _playItem.Click += (_, _) => PlayPauseRequested?.Invoke();

        _muteItem = new MenuItem { Header = "Sound", IsCheckable = true };
        _muteItem.Click += (_, _) => MuteRequested?.Invoke();

        var fitHeader = new MenuItem { Header = "FIT", IsEnabled = false };

        _startupItem = new MenuItem { Header = "Start with Windows", IsCheckable = true };
        _startupItem.Click += (_, _) => StartupRequested?.Invoke(_startupItem.IsChecked);

        var restartItem = new MenuItem { Header = "Restart wallpaper" };
        restartItem.Click += (_, _) => RestartRequested?.Invoke();

        var exitItem = new MenuItem { Header = "Exit Wallback" };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(openItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(_playItem);
        _menu.Items.Add(_muteItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(fitHeader);

        foreach (var (fit, label) in new[]
                 {
                     (WallpaperFit.Fill, "Fill — crop to edges"),
                     (WallpaperFit.Fit, "Fit — whole frame"),
                     (WallpaperFit.Stretch, "Stretch — fill the glass"),
                     (WallpaperFit.Center, "Center — actual size")
                 })
        {
            var item = new MenuItem { Header = label, IsCheckable = true };
            item.Click += (_, _) => FitRequested?.Invoke(fit);
            _fitItems[fit] = item;
            _menu.Items.Add(item);
        }

        _menu.Items.Add(new Separator());
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(restartItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(exitItem);

        Sync();
    }

    public event Action? ShowRequested;

    public event Action? ExitRequested;

    public event Action? PlayPauseRequested;

    public event Action? MuteRequested;

    public event Action? RestartRequested;

    public event Action<WallpaperFit>? FitRequested;

    public event Action<bool>? StartupRequested;

    public void Sync()
    {
        if (_disposed)
        {
            return;
        }

        _playItem.Header = _engine.IsPlaying ? "Pause the reel" : "Play the reel";
        _muteItem.IsChecked = _settings.Muted;
        _startupItem.IsChecked = _settings.StartWithWindows;

        foreach (var pair in _fitItems)
        {
            pair.Value.IsChecked = _settings.Fit == pair.Key;
        }
    }

    public void ShowHint()
    {
        if (_disposed)
        {
            return;
        }

        _icon.BalloonTipTitle = "Still hanging";
        _icon.BalloonTipText = "Wallback keeps your reel playing behind the icons. Right-click the pencil to control it.";
        _icon.BalloonTipIcon = Forms.ToolTipIcon.None;
        _icon.ShowBalloonTip(3000);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _menu.IsOpen = false;
        _icon.Visible = false;
        _icon.Dispose();
        _ownedIcon.Dispose();
    }

    private void OnMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button != Forms.MouseButtons.Right)
        {
            return;
        }

        Sync();

        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_disposed)
            {
                return;
            }

            _menu.Placement = PlacementMode.MousePoint;
            _menu.IsOpen = true;
        }));
    }

    private static Icon LoadIcon()
    {
        try
        {
            // The .ico frames are PNG-compressed, which System.Drawing.Icon
            // cannot read; a plain 32px PNG converts cleanly to a tray HICON.
            var resource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/wallback-32.png"));

            if (resource != null)
            {
                using var stream = resource.Stream;
                using var bitmap = new Bitmap(stream);
                var handle = bitmap.GetHicon();

                try
                {
                    using var icon = Icon.FromHandle(handle);
                    return (Icon)icon.Clone();
                }
                finally
                {
                    DestroyIcon(handle);
                }
            }
        }
        catch
        {
            // Fall back to the generic application icon.
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
