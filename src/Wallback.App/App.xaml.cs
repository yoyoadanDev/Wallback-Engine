using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Wallback.Engine;

namespace Wallback.App;

public partial class App : Application
{
    private SettingsStore _store = null!;
    private WallbackSettings _settings = null!;
    private WallbackEngine _engine = null!;
    private SingleInstance? _single;
    private TrayService? _tray;
    private MainWindow? _window;
    private volatile bool _exiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Write("fatal: " + args.ExceptionObject);

        var silent = e.Args.Any(a => string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase));

        _single = new SingleInstance();

        if (!_single.IsFirstInstance)
        {
            _single.SignalExisting();
            _single.Dispose();
            _single = null;
            Shutdown();
            return;
        }

        _single.ActivationRequested += () => Dispatcher.BeginInvoke(new Action(ShowAtelier));

        _store = new SettingsStore();
        _settings = _store.Load();

        // The registry is the source of truth for "start with Windows". Rewriting
        // it on launch also repairs a stale executable path after an update.
        if (_settings.StartWithWindows)
        {
            StartupRegistrar.SetEnabled(true, silent: _settings.LaunchHidden);
        }

        _engine = new WallbackEngine();
        _engine.StateChanged += (_, _) =>
        {
            if (!_exiting)
            {
                Dispatcher.BeginInvoke(new Action(SyncUi));
            }
        };
        _engine.PosterReady += (_, path) =>
        {
            if (!_exiting)
            {
                Dispatcher.BeginInvoke(new Action(() => _window?.LoadPoster()));
            }
        };
        _engine.Error += (_, message) => AppLog.Write("engine: " + message);

        _tray = new TrayService(_engine, _settings);
        _tray.ShowRequested += ShowAtelier;
        _tray.ExitRequested += ExitApp;
        _tray.PlayPauseRequested += () => _engine.TogglePlayPause();
        _tray.MuteRequested += ToggleMute;
        _tray.RestartRequested += async () => await _engine.ReloadAsync();
        _tray.FitRequested += fit => SetFit(fit);
        _tray.StartupRequested += enabled => SetStartup(enabled);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        AppLog.Write($"started (silent={silent}, source={_settings.SourcePath ?? "none"})");

        var hasReel = !string.IsNullOrWhiteSpace(_settings.SourcePath) && System.IO.File.Exists(_settings.SourcePath);

        // A silent sign-in launch stays out of the way. A manual launch always
        // opens the atelier, and a silent launch with no reel opens it too so
        // the user can choose one. The window appears first; the reel loads
        // behind it.
        if (!silent || !hasReel)
        {
            ShowAtelier();
        }

        await _engine.StartAsync(_settings);

        if (silent && hasReel)
        {
            _tray.Sync();
        }
    }

    /// <summary>Called by the window the first time it folds into the tray.</summary>
    public void NotifyFoldedToTray()
    {
        _tray?.ShowHint();
    }

    private void ShowAtelier()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ShowAtelier));
            return;
        }

        var window = EnsureWindow();
        window.Show();

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        // A brief topmost flip is the reliable way to surface a tray app; the
        // flip has to survive a dispatcher turn to actually take effect.
        window.Topmost = true;
        window.Activate();
        AppLog.Write("window shown");

        var drop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        drop.Tick += (_, _) =>
        {
            drop.Stop();
            window.Topmost = false;
            window.Activate();
            window.Focus();
        };
        drop.Start();
    }

    private MainWindow EnsureWindow()
    {
        if (_window != null)
        {
            return _window;
        }

        _window = new MainWindow(_engine, _settings, _store);
        _window.Loaded += (_, _) =>
        {
            _window!.SyncFromEngine();
            _window.LoadPoster();
        };

        return _window;
    }

    private void SyncUi()
    {
        if (_exiting)
        {
            return;
        }

        _tray?.Sync();
        _window?.SyncFromEngine();
    }

    private void ToggleMute()
    {
        _settings.Muted = !_settings.Muted;
        _engine.SetMuted(_settings.Muted);
        _store.Save(_settings);
        SyncUi();
    }

    private void SetFit(WallpaperFit fit)
    {
        _settings.Fit = fit;
        _engine.SetFit(fit);
        _store.Save(_settings);
        SyncUi();
    }

    private void SetStartup(bool enabled)
    {
        _settings.StartWithWindows = enabled;
        StartupRegistrar.SetEnabled(enabled, silent: _settings.LaunchHidden);
        _store.Save(_settings);
        SyncUi();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                _engine.SetSessionSuspended(true);
                break;

            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                _engine.SetSessionSuspended(false);
                break;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => _engine.RefreshLayout();

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.Resume or PowerModes.StatusChange)
        {
            _engine.ApplyPolicySettings();
            _engine.RefreshLayout();
        }
    }

    private void ExitApp()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        AppLog.Write("exit requested");

        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        try
        {
            _window?.CloseForExit();
        }
        catch
        {
            // The window may never have been created.
        }

        _tray?.Dispose();
        _tray = null;

        _engine.Dispose();
        _single?.Dispose();
        _single = null;

        Shutdown();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Write("ui error: " + e.Exception);
        e.Handled = true;

        if (!_exiting)
        {
            MessageBox.Show(
                "Wallback hit an unexpected snag.\n\n" + e.Exception.Message,
                "Wallback Engine",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }
}
