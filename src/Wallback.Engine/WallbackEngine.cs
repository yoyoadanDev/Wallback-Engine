using System.Drawing;

namespace Wallback.Engine;

/// <summary>
/// The public face of the engine: owns the desktop surface, the video player,
/// the eco policy and the watchdog that survives Explorer restarts.
/// </summary>
public sealed class WallbackEngine : IDisposable
{
    private readonly WallpaperSurface _surface;
    private readonly PausePolicy _policy;
    private readonly Timer _watchdog;
    private readonly object _playbackLock = new();

    private VideoPlayback? _playback;
    private WallbackSettings _settings = new();
    private Size _lastSurfaceSize;
    private string? _lastError;
    private bool _active;
    private bool _loading;
    private bool _userPaused;
    private volatile bool _disposed;

    public WallbackEngine()
    {
        _surface = new WallpaperSurface();
        _policy = new PausePolicy();
        _policy.PauseStateChanged += (_, shouldPause) =>
        {
            ApplyPause(shouldPause);
            RaiseState();
        };

        _watchdog = new Timer(_ => Watchdog(), null, 5000, 5000);
    }

    public event EventHandler? StateChanged;

    public event EventHandler<string>? PosterReady;

    public event EventHandler<string>? Error;

    public WallbackSettings Settings => _settings;

    public bool IsAttached => _surface.IsAttached;

    public bool IsActive => _active;

    public bool IsLoading => _loading;

    public bool IsPlaying => _playback?.IsPlaying == true;

    public bool IsPaused => _playback?.IsPaused == true;

    public bool IsPausedByPolicy => _policy.IsPaused;

    public bool IsMuted => _playback?.Muted ?? _settings.Muted;

    public int Volume => _playback?.Volume ?? _settings.Volume;

    public int VideoWidth => _playback?.VideoWidth ?? 0;

    public int VideoHeight => _playback?.VideoHeight ?? 0;

    public long DurationMs => _playback?.DurationMs ?? 0;

    public string? PosterPath => _playback?.PosterPath;

    public string? CurrentSource => _settings.SourcePath;

    public string? LastError => _lastError;

    public string? HostClass
    {
        get
        {
            var handle = _surface.HostHandle;
            return handle == IntPtr.Zero ? null : Native.ClassNameOf(handle);
        }
    }

    /// <summary>
    /// Starts the engine with saved settings. If a reel is remembered, it is
    /// hung on the desktop immediately; otherwise the atelier stays quiet.
    /// </summary>
    public async Task StartAsync(WallbackSettings settings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ApplyPolicySettings();

        if (string.IsNullOrWhiteSpace(_settings.SourcePath) || !File.Exists(_settings.SourcePath))
        {
            _settings.SourcePath = null;
            RaiseState();
            return;
        }

        await LoadInternalAsync(_settings.SourcePath).ConfigureAwait(false);
    }

    /// <summary>Loads a reel and hangs it on the desktop.</summary>
    public async Task<bool> LoadAsync(string path)
    {
        if (_disposed)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            SetError("That reel could not be found on disk.");
            return false;
        }

        return await LoadInternalAsync(path).ConfigureAwait(false);
    }

    /// <summary>Re-applies the current reel (tray menu / display change).</summary>
    public async Task ReloadAsync()
    {
        if (_settings.SourcePath is { Length: > 0 } path && File.Exists(path))
        {
            await LoadInternalAsync(path).ConfigureAwait(false);
        }
    }

    public void SetFit(WallpaperFit fit)
    {
        _settings.Fit = fit;
        ApplyLayout();
        RaiseState();
    }

    public void SetMuted(bool muted)
    {
        _settings.Muted = muted;
        if (_playback != null)
        {
            _playback.Muted = muted;
        }

        RaiseState();
    }

    public void SetVolume(int volume)
    {
        _settings.Volume = Math.Clamp(volume, 0, 100);
        if (_playback != null)
        {
            _playback.Volume = _settings.Volume;
        }

        RaiseState();
    }

    public void SetLoop(bool loop)
    {
        _settings.Loop = loop;
        if (_playback != null)
        {
            _playback.Loop = loop;
        }
    }

    /// <summary>Applies the eco toggles without restarting the reel.</summary>
    public void ApplyPolicySettings()
    {
        _policy.PauseOnBattery = _settings.PauseOnBattery;
        _policy.PauseOnFullscreen = _settings.PauseOnFullscreen;
        _policy.Refresh();
    }

    public void SetSessionSuspended(bool suspended)
    {
        if (!_settings.PauseWhenLocked)
        {
            _policy.SetSessionSuspended(false);
            return;
        }

        _policy.SetSessionSuspended(suspended);
    }

    public void RefreshLayout() => ApplyLayout();

    public void Play()
    {
        _userPaused = false;
        _playback?.Play();
        RaiseState();
    }

    public void Pause()
    {
        _userPaused = true;
        _playback?.Pause();
        RaiseState();
    }

    public void TogglePlayPause()
    {
        if (IsPlaying)
        {
            Pause();
        }
        else
        {
            Play();
        }
    }

    /// <summary>Lifts the reel off the desktop; the Windows wallpaper returns.</summary>
    public void Stop()
    {
        _active = false;
        _userPaused = false;
        _settings.SourcePath = null;

        try
        {
            _playback?.Stop();
        }
        catch
        {
            // Stopping a dead player is harmless.
        }

        _surface.Clear();
        RaiseState();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watchdog.Dispose();
        _policy.Dispose();

        lock (_playbackLock)
        {
            _playback?.Dispose();
            _playback = null;
        }

        _surface.Dispose();
    }

    private async Task<bool> LoadInternalAsync(string path)
    {
        _loading = true;
        RaiseState();

        try
        {
            if (!_surface.Attach())
            {
                SetError(_surface.LastError ?? "Could not reach the desktop layer. Restart Explorer and try again.");
                return false;
            }

            var playback = GetPlayback();
            playback.AttachSurface(_surface.VideoHandle);
            playback.Loop = _settings.Loop;

            var started = await playback
                .LoadAsync(path, _settings.Loop, _settings.Volume, _settings.Muted)
                .ConfigureAwait(false);

            if (!started)
            {
                _active = false;
                _surface.Clear();
                SetError("This reel could not be played. Try another format.");
                return false;
            }

            _settings.SourcePath = path;
            _active = true;
            _userPaused = false;
            _lastSurfaceSize = _surface.ClientSize;

            ApplyLayout();
            ApplyPause(_policy.IsPaused);
            ClearError();
            RaiseState();
            return true;
        }
        catch (Exception ex)
        {
            _active = false;

            try
            {
                _surface.Clear();
            }
            catch
            {
                // The surface may already be gone.
            }

            SetError(ex.Message);
            return false;
        }
        finally
        {
            _loading = false;
            RaiseState();
        }
    }

    private VideoPlayback GetPlayback()
    {
        lock (_playbackLock)
        {
            if (_playback != null)
            {
                return _playback;
            }

            var playback = new VideoPlayback();
            playback.StateChanged += (_, _) => RaiseState();
            playback.PosterReady += (_, poster) => PosterReady?.Invoke(this, poster);
            playback.Error += (_, message) => SetError(message);
            _playback = playback;
            return playback;
        }
    }

    private void ApplyLayout()
    {
        var canvas = _surface.ClientSize;
        if (canvas.Width <= 0 || canvas.Height <= 0)
        {
            return;
        }

        var video = new Size(VideoWidth, VideoHeight);
        var bounds = FitCalculator.Compute(canvas, video, _settings.Fit);

        _surface.SetVideoBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        _playback?.SetAspectRatio(_settings.Fit == WallpaperFit.Stretch
            ? $"{canvas.Width}:{canvas.Height}"
            : null);

        _lastSurfaceSize = canvas;
    }

    private void ApplyPause(bool shouldPause)
    {
        if (_playback == null)
        {
            return;
        }

        if (shouldPause)
        {
            _playback.SetPaused(true);
        }
        else if (!_userPaused)
        {
            _playback.SetPaused(false);
        }
    }

    private void Watchdog()
    {
        if (_disposed || !_active)
        {
            return;
        }

        try
        {
            if (!_surface.IsAttached)
            {
                if (_surface.Attach())
                {
                    _playback?.AttachSurface(_surface.VideoHandle);
                    _playback?.Replay();
                    ApplyLayout();
                    RaiseState();
                }

                return;
            }

            // Re-finds Explorer if it restarted, and refreshes the size.
            _surface.Attach();

            var size = _surface.ClientSize;
            if (size.Width != _lastSurfaceSize.Width || size.Height != _lastSurfaceSize.Height)
            {
                ApplyLayout();
                RaiseState();
            }
        }
        catch (Exception ex)
        {
            SetError(ex.Message);
        }
    }

    private void SetError(string message)
    {
        if (string.Equals(_lastError, message, StringComparison.Ordinal))
        {
            return;
        }

        _lastError = message;
        Error?.Invoke(this, message);
        RaiseState();
    }

    private void ClearError()
    {
        _lastError = null;
    }

    private void RaiseState()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
