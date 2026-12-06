using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Wallback.Engine;

namespace Wallback.App;

public partial class MainWindow : Window
{
    private static readonly Brush BadgeAmber = FrozenBrush("#26D9A441");
    private static readonly Brush BadgeDim = FrozenBrush("#16E7DCC6");
    private static readonly Brush BadgeFaint = FrozenBrush("#0CE7DCC6");

    private readonly WallbackEngine _engine;
    private readonly WallbackSettings _settings;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _statusTimer;

    private Brush _amber = Brushes.Goldenrod;
    private Brush _rust = Brushes.IndianRed;
    private Brush _sage = Brushes.DarkSeaGreen;
    private Brush _inkDim = Brushes.Gray;
    private Brush _inkFaint = Brushes.DimGray;
    private Brush _line = Brushes.DimGray;

    private bool _syncing = true;
    private bool _allowClose;
    private string? _statusOverride;
    private bool? _lastPlaying;

    public MainWindow(WallbackEngine engine, WallbackSettings settings, SettingsStore store)
    {
        _engine = engine;
        _settings = settings;
        _store = store;

        InitializeComponent();

        _amber = (Brush)FindResource("AmberBrush");
        _rust = (Brush)FindResource("RustBrush");
        _sage = (Brush)FindResource("SageBrush");
        _inkDim = (Brush)FindResource("InkDimBrush");
        _inkFaint = (Brush)FindResource("InkFaintBrush");
        _line = (Brush)FindResource("LineBrush");

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            _store.Save(_settings);
        };

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            _statusOverride = null;
            UpdateStatus();
        };

        Loaded += (_, _) =>
        {
            RestoreWindowPosition();
            SyncFromEngine();
            LoadPoster();
        };

        _syncing = false;
    }

    public void SyncFromEngine()
    {
        var previous = _syncing;
        _syncing = true;

        try
        {
            var path = _engine.CurrentSource ?? _settings.SourcePath;

            if (!string.IsNullOrWhiteSpace(path))
            {
                var fileName = Path.GetFileName(path);
                SourceName.Text = fileName;
                SourceHint.Text = $"{ExtensionOf(path)} · {FolderOf(path)}";
                MetaReel.Text = Path.GetFileNameWithoutExtension(path);
                PreviewFileName.Text = fileName;

                EmptyState.Visibility = Visibility.Collapsed;
                LoadedState.Visibility = Visibility.Visible;

                if (_engine.VideoWidth > 0 && _engine.VideoHeight > 0)
                {
                    MetaFrame.Text = $"{_engine.VideoWidth} × {_engine.VideoHeight}";
                    PreviewFormat.Text = $"{ExtensionOf(path)} · {AspectOf(_engine.VideoWidth, _engine.VideoHeight)}";
                }
                else
                {
                    MetaFrame.Text = "—";
                    PreviewFormat.Text = ExtensionOf(path);
                }

                MetaRuntime.Text = FormatDuration(_engine.DurationMs);
                PreviewMeta.Text =
                    $"{(_engine.VideoWidth > 0 ? $"{_engine.VideoWidth}×{_engine.VideoHeight}" : "video")} · " +
                    $"{FormatDuration(_engine.DurationMs)} · {ExtensionOf(path)}";
            }
            else
            {
                SourceName.Text = "Choose a reel…";
                SourceHint.Text = "mp4 · mkv · webm · mov · avi · gif";
                MetaReel.Text = "—";
                MetaFrame.Text = "—";
                MetaRuntime.Text = "—";
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                EmptyState.Visibility = Visibility.Visible;
                LoadedState.Visibility = Visibility.Collapsed;
            }

            _syncing = true;

            FitFill.IsChecked = _settings.Fit == WallpaperFit.Fill;
            FitFit.IsChecked = _settings.Fit == WallpaperFit.Fit;
            FitStretch.IsChecked = _settings.Fit == WallpaperFit.Stretch;
            FitCenter.IsChecked = _settings.Fit == WallpaperFit.Center;
            FitHint.Text = FitHintFor(_settings.Fit);

            StartupToggle.IsChecked = _settings.StartWithWindows;
            LaunchHiddenToggle.IsChecked = _settings.LaunchHidden;
            BatteryToggle.IsChecked = _settings.PauseOnBattery;
            FullscreenToggle.IsChecked = _settings.PauseOnFullscreen;

            VolumeSlider.Value = _settings.Volume;
            VolumeText.Text = $"{_settings.Volume}%";

            var muted = _settings.Muted;
            MuteSlash.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
            SpeakerWave.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
            PlaybackHint.Text = muted ? "sound off" : "sound on";

            var playing = _engine.IsPlaying;
            PlayGlyph.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
            PauseGlyph.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            PreviewPlayGlyph.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
            PreviewPauseGlyph.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;

            UpdateBadge();
            UpdateStatus();
            UpdatePulse(playing);
        }
        finally
        {
            _syncing = previous;
        }
    }

    public void LoadPoster()
    {
        if (string.IsNullOrWhiteSpace(_engine.CurrentSource))
        {
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            return;
        }

        var poster = _engine.PosterPath;
        if (string.IsNullOrWhiteSpace(poster) || !File.Exists(poster))
        {
            return;
        }

        try
        {
            var bytes = File.ReadAllBytes(poster);
            var image = new BitmapImage();

            using (var stream = new MemoryStream(bytes))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
            }

            image.Freeze();
            PreviewImage.Source = image;
            PreviewImage.Visibility = Visibility.Visible;
        }
        catch
        {
            // The next snapshot attempt (or the sketch fallback) will cover it.
        }
    }

    public void CloseForExit()
    {
        _allowClose = true;
        SaveWindowPosition();
        _store.Save(_settings);
        Close();
    }

    private async Task SetSourceAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            ShowError("That reel could not be found on disk.");
            return;
        }

        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Collapsed;
        LoadedState.Visibility = Visibility.Visible;

        SourceName.Text = Path.GetFileName(path);
        SourceHint.Text = $"{ExtensionOf(path)} · {FolderOf(path)}";
        PreviewFileName.Text = Path.GetFileName(path);
        PreviewMeta.Text = "hanging the reel…";

        ShowTransientStatus("HANGING THE REEL…", _amber);

        try
        {
            var started = await _engine.LoadAsync(path);
            if (started)
            {
                _settings.SourcePath = path;
                SaveSettings();
                ShowTransientStatus("REEL HANGING · " + Path.GetFileName(path).ToUpperInvariant(), _sage);
            }
            else
            {
                ShowError(_engine.LastError ?? "This reel could not be played.");
            }
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }

        SyncFromEngine();
    }

    private void UpdateBadge()
    {
        string text;
        Brush foreground;
        Brush background;
        Brush border;

        if (!_engine.IsActive)
        {
            text = "LIFTED";
            foreground = _inkFaint;
            background = BadgeFaint;
            border = _line;
        }
        else if (_engine.IsPausedByPolicy)
        {
            text = "RESTING · ECO";
            foreground = _inkDim;
            background = BadgeDim;
            border = _line;
        }
        else if (_engine.IsPlaying)
        {
            text = "LIVE ON DESKTOP";
            foreground = _amber;
            background = BadgeAmber;
            border = _amber;
        }
        else
        {
            text = "PAUSED";
            foreground = _inkDim;
            background = BadgeDim;
            border = _line;
        }

        StateBadgeText.Text = text;
        StateBadgeText.Foreground = foreground;
        StateBadgeDot.Fill = foreground;
        StateBadge.Background = background;
        StateBadge.BorderBrush = border;
    }

    private void UpdateStatus()
    {
        if (_statusOverride != null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(_engine.LastError))
        {
            SetStatus("! " + _engine.LastError, _rust, _rust);
            return;
        }

        if (_engine.IsLoading)
        {
            SetStatus("HANGING THE REEL…", _amber, _amber);
            return;
        }

        if (!_engine.IsActive)
        {
            SetStatus("NO REEL HANGING · WINDOWS WALLPAPER IN PLACE", _inkFaint, _inkFaint);
            return;
        }

        if (_engine.IsPausedByPolicy)
        {
            SetStatus("RESTING · ECO PAUSE · " + _settings.Fit.ToString().ToUpperInvariant(), _inkDim, _sage);
            return;
        }

        if (_engine.IsPlaying)
        {
            var size = _engine.VideoWidth > 0 ? $"{_engine.VideoWidth}×{_engine.VideoHeight}" : "VIDEO";
            SetStatus($"HANGING ON DESKTOP · {size} · {_settings.Fit.ToString().ToUpperInvariant()}", _inkDim, _sage);
            return;
        }

        SetStatus("REEL PAUSED", _inkDim, _inkFaint);
    }

    private void SetStatus(string text, Brush foreground, Brush dot)
    {
        StatusText.Text = text;
        StatusText.Foreground = foreground;
        StatusDot.Fill = dot;
    }

    private void ShowTransientStatus(string text, Brush color)
    {
        _statusOverride = text;
        SetStatus(text, color, color);
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void ShowError(string message)
    {
        AppLog.Write("ui: " + message);
        ShowTransientStatus("! " + message.ToUpperInvariant(), _rust);
    }

    private void UpdatePulse(bool playing)
    {
        if (_lastPlaying == playing)
        {
            return;
        }

        _lastPlaying = playing;

        if (playing)
        {
            var pulse = new DoubleAnimation(0.35, 1.0, TimeSpan.FromSeconds(1.4))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            StatusDot.BeginAnimation(OpacityProperty, pulse);
            StateBadgeDot.BeginAnimation(OpacityProperty, pulse);
        }
        else
        {
            StatusDot.BeginAnimation(OpacityProperty, null);
            StateBadgeDot.BeginAnimation(OpacityProperty, null);
            StatusDot.Opacity = 1;
            StateBadgeDot.Opacity = 1;
        }
    }

    private void SaveSettings() => _store.Save(_settings);

    private void SaveSoon()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveWindowPosition()
    {
        if (WindowState == WindowState.Normal && IsVisible)
        {
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
        }
    }

    private void RestoreWindowPosition()
    {
        if (_settings.WindowLeft is not double left || _settings.WindowTop is not double top)
        {
            return;
        }

        var minLeft = SystemParameters.VirtualScreenLeft;
        var minTop = SystemParameters.VirtualScreenTop;
        var maxLeft = minLeft + SystemParameters.VirtualScreenWidth - 120;
        var maxTop = minTop + SystemParameters.VirtualScreenHeight - 80;

        if (left >= minLeft && left <= maxLeft && top >= minTop && top <= maxTop)
        {
            Left = left;
            Top = top;
        }
    }

    private void HideToTray()
    {
        AppLog.Write("hide: folded to tray");
        SaveWindowPosition();
        SaveSettings();
        Hide();

        if (!_settings.ShownTrayHint)
        {
            _settings.ShownTrayHint = true;
            SaveSettings();
            (Application.Current as App)?.NotifyFoldedToTray();
        }
    }

    private static string ExtensionOf(string path)
    {
        var extension = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        return string.IsNullOrEmpty(extension) ? "FILE" : extension;
    }

    private static string FolderOf(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return "LOCAL";
        }

        var name = Path.GetFileName(directory);
        return string.IsNullOrWhiteSpace(name) ? directory.ToUpperInvariant() : name.ToUpperInvariant();
    }

    private static string FormatDuration(long milliseconds)
    {
        if (milliseconds <= 0)
        {
            return "—";
        }

        var span = TimeSpan.FromMilliseconds(milliseconds);
        return span.TotalHours >= 1
            ? span.ToString(@"h\:mm\:ss")
            : span.ToString(@"m\:ss");
    }

    private static string AspectOf(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return "—";
        }

        var ratio = (double)width / height;
        (int W, int H)[] common = { (16, 9), (4, 3), (21, 9), (9, 16), (1, 1), (4, 5) };

        foreach (var (w, h) in common)
        {
            if (Math.Abs(ratio - (double)w / h) < 0.02)
            {
                return $"{w}:{h}";
            }
        }

        return $"{ratio:0.00}:1";
    }

    private static string FitHintFor(WallpaperFit fit) => fit switch
    {
        WallpaperFit.Fill => "crop to edges",
        WallpaperFit.Fit => "whole frame",
        WallpaperFit.Stretch => "fill the glass",
        _ => "actual size"
    };

    private static Brush FrozenBrush(string hex)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // ================= event handlers =================

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed || e.ClickCount != 1)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // A drag can be interrupted by a snap or a display change.
        }
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;

        try
        {
            var dark = 1;
            DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)); // immersive dark mode
            var round = 2;
            DwmSetWindowAttribute(handle, 33, ref round, sizeof(int)); // round corners (Win 11)
        }
        catch
        {
            // Windows 10 simply keeps its square paper edges.
        }
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a reel for your desktop",
            Filter = "Video files|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.m4v;*.mpg;*.mpeg;*.flv;*.ts;*.m2ts;*.ogv;*.gif;*.3gp;*.divx;*.vob;*.rmvb;*.asf|All files|*.*",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
        {
            await SetSourceAsync(dialog.FileName);
        }
    }

    private void Fit_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        if (!Enum.TryParse<WallpaperFit>(tag, out var fit))
        {
            return;
        }

        _settings.Fit = fit;
        FitHint.Text = FitHintFor(fit);
        _engine.SetFit(fit);
        SaveSoon();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        _engine.TogglePlayPause();
        SyncFromEngine();
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        _settings.Muted = !_settings.Muted;
        _engine.SetMuted(_settings.Muted);
        SyncFromEngine();
        SaveSoon();
    }

    private void Volume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing)
        {
            return;
        }

        var volume = (int)Math.Round(e.NewValue);
        _settings.Volume = volume;
        VolumeText.Text = $"{volume}%";
        _engine.SetVolume(volume);
        SaveSoon();
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        _settings.StartWithWindows = StartupToggle.IsChecked == true;
        StartupRegistrar.SetEnabled(_settings.StartWithWindows);
        SaveSoon();
    }

    private void LaunchHidden_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        _settings.LaunchHidden = LaunchHiddenToggle.IsChecked == true;
        StartupRegistrar.SetEnabled(_settings.StartWithWindows, silent: _settings.LaunchHidden);
        SaveSoon();
    }

    private void Battery_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        _settings.PauseOnBattery = BatteryToggle.IsChecked == true;
        _engine.ApplyPolicySettings();
        SaveSoon();
    }

    private void Fullscreen_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        _settings.PauseOnFullscreen = FullscreenToggle.IsChecked == true;
        _engine.ApplyPolicySettings();
        SaveSoon();
    }

    private void Hide_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _engine.Stop();
        SyncFromEngine();
        SaveSettings();
        ShowTransientStatus("REEL LIFTED · WINDOWS WALLPAPER RESTORED", _inkDim);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void Close_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose)
        {
            SaveWindowPosition();
            SaveSettings();
            return;
        }

        e.Cancel = true;
        HideToTray();
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            await SetSourceAsync(files[0]);
        }
    }

    private void Preview_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Preview_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            await SetSourceAsync(files[0]);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
