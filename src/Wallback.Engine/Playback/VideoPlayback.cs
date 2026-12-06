using System.Runtime.InteropServices;
using LibVLCSharp.Shared;

namespace Wallback.Engine;

/// <summary>
/// LibVLC wrapper tuned for a wallpaper: renders directly into a native window,
/// decodes in hardware where possible, loops silently, and grabs a still frame
/// for the atelier's preview card.
/// </summary>
public sealed class VideoPlayback : IDisposable
{
    private readonly LibVLC _libVlc;
    private readonly MediaPlayer _player;
    private readonly object _mediaLock = new();

    private Media? _media;
    private CancellationTokenSource? _posterCancellation;
    private int _generation;
    private int _restarting;
    private long _durationMs;
    private volatile int _videoWidth;
    private volatile int _videoHeight;
    private volatile bool _disposed;
    private bool _loop = true;

    public VideoPlayback()
    {
        Core.Initialize(FindNativeDirectory());

        _libVlc = new LibVLC(
            "--no-video-title-show",
            "--no-osd",
            "--quiet",
            "--avcodec-hw=any",
            "--avcodec-threads=2",
            "--file-caching=500",
            "--deinterlace=0",
            "--drop-late-frames",
            "--skip-frames");

        _player = new MediaPlayer(_libVlc)
        {
            EnableHardwareDecoding = true,
            Mute = true
        };

        _player.Playing += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _player.Paused += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _player.Stopped += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _player.EndReached += OnEndReached;
        _player.EncounteredError += OnEncounteredError;
    }

    public event EventHandler? StateChanged;

    public event EventHandler<string>? PosterReady;

    public event EventHandler<string>? Error;

    public bool IsPlaying => !_disposed && _player.IsPlaying;

    public bool IsPaused => !_disposed && _player.State == VLCState.Paused;

    public bool HasMedia
    {
        get
        {
            lock (_mediaLock)
            {
                return _media != null;
            }
        }
    }

    public string? SourcePath { get; private set; }

    public string? PosterPath { get; private set; }

    public int VideoWidth => _videoWidth;

    public int VideoHeight => _videoHeight;

    public long DurationMs => Interlocked.Read(ref _durationMs);

    public bool Loop
    {
        get => _loop;
        set => _loop = value;
    }

    public bool Muted
    {
        get => _player.Mute;
        set => _player.Mute = value;
    }

    public int Volume
    {
        get => _player.Volume;
        set => _player.Volume = Math.Clamp(value, 0, 100);
    }

    /// <summary>Native window LibVLC should paint into.</summary>
    public void AttachSurface(IntPtr handle)
    {
        _player.Hwnd = handle;
    }

    public async Task<bool> LoadAsync(
        string path,
        bool loop,
        int volume,
        bool muted,
        CancellationToken cancellationToken = default)
    {
        if (_disposed || !File.Exists(path))
        {
            return false;
        }

        StopInternal();

        var generation = Interlocked.Increment(ref _generation);
        _loop = loop;
        SourcePath = path;
        PosterPath = null;
        DeletePoster();

        var media = new Media(_libVlc, new Uri(path));

        try
        {
            await media.Parse(MediaParseOptions.ParseLocal, 5000, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            media.Dispose();
            return false;
        }
        catch
        {
            // Some containers refuse to be parsed; VLC can often still play them.
        }

        if (_disposed || generation != Volatile.Read(ref _generation))
        {
            media.Dispose();
            return false;
        }

        Interlocked.Exchange(ref _durationMs, Math.Max(0, media.Duration));
        ReadVideoSize(media);

        lock (_mediaLock)
        {
            _media = media;
        }

        _player.Mute = muted;
        _player.Volume = Math.Clamp(volume, 0, 100);

        var started = _player.Play(media);
        if (!started)
        {
            Error?.Invoke(this, "VLC could not start this reel.");
            return false;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
        SchedulePoster(generation);
        return true;
    }

    /// <summary>Restarts the current media, used after Explorer recreates the desktop.</summary>
    public void Replay()
    {
        Media? media;
        lock (_mediaLock)
        {
            media = _media;
        }

        if (media == null || _disposed)
        {
            return;
        }

        try
        {
            _player.Stop();
            _player.Play(media);
        }
        catch
        {
            // A broken surface is handled by the engine watchdog.
        }
    }

    public void SetPaused(bool paused)
    {
        if (_disposed || !HasMedia)
        {
            return;
        }

        var state = _player.State;
        if (state == VLCState.Playing || state == VLCState.Paused)
        {
            _player.SetPause(paused);
        }
    }

    public void Play()
    {
        if (_disposed)
        {
            return;
        }

        if (_player.State == VLCState.Paused)
        {
            _player.SetPause(false);
            return;
        }

        if (!_player.IsPlaying)
        {
            Media? media;
            lock (_mediaLock)
            {
                media = _media;
            }

            if (media != null)
            {
                _player.Play(media);
            }
        }
    }

    public void Pause()
    {
        if (IsPlaying)
        {
            _player.SetPause(true);
        }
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

    public void Stop()
    {
        if (_disposed)
        {
            return;
        }

        StopInternal();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetAspectRatio(string? aspectRatio)
    {
        try
        {
            _player.AspectRatio = aspectRatio;
        }
        catch
        {
            // An invalid ratio is ignored by VLC; no need to bother the user.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _generation);
        _posterCancellation?.Cancel();
        _posterCancellation?.Dispose();
        _posterCancellation = null;

        StopInternal();
        _player.Dispose();
        _libVlc.Dispose();
    }

    private void StopInternal()
    {
        Interlocked.Increment(ref _generation);
        _posterCancellation?.Cancel();
        _posterCancellation?.Dispose();
        _posterCancellation = null;

        try
        {
            _player.Stop();
        }
        catch
        {
            // Stopping an already-dead player is harmless.
        }

        Media? media;
        lock (_mediaLock)
        {
            media = _media;
            _media = null;
        }

        media?.Dispose();

        Interlocked.Exchange(ref _durationMs, 0);
        _videoWidth = 0;
        _videoHeight = 0;
        SourcePath = null;
        PosterPath = null;
    }

    private void ReadVideoSize(Media media)
    {
        try
        {
            foreach (var track in media.Tracks)
            {
                if (track.TrackType != TrackType.Video)
                {
                    continue;
                }

                var video = track.Data.Video;
                if (video.Width == 0 || video.Height == 0)
                {
                    continue;
                }

                var width = (int)video.Width;
                var height = (int)video.Height;

                // Portrait phone clips carry a rotation flag; swap so our fit
                // maths sees the shape the viewer will actually see.
                if (video.Orientation is VideoOrientation.LeftTop or VideoOrientation.LeftBottom
                    or VideoOrientation.RightTop or VideoOrientation.RightBottom)
                {
                    (width, height) = (height, width);
                }

                _videoWidth = width;
                _videoHeight = height;
                return;
            }
        }
        catch
        {
            _videoWidth = 0;
            _videoHeight = 0;
        }
    }

    private void OnEndReached(object? sender, EventArgs e)
    {
        if (!_loop || _disposed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _restarting, 1) == 1)
        {
            return;
        }

        var generation = Volatile.Read(ref _generation);

        _ = Task.Run(async () =>
        {
            try
            {
                // Never call Play from inside libvlc's callback.
                await Task.Delay(120).ConfigureAwait(false);

                Media? media;
                lock (_mediaLock)
                {
                    media = _media;
                }

                if (media != null &&
                    !_disposed &&
                    _loop &&
                    generation == Volatile.Read(ref _generation))
                {
                    _player.Play(media);
                }
            }
            catch
            {
                // The watchdog will bring it back if the surface is still alive.
            }
            finally
            {
                Interlocked.Exchange(ref _restarting, 0);
            }
        });
    }

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        Error?.Invoke(this, "This reel could not be decoded. Try another format.");
    }

    private void SchedulePoster(int generation)
    {
        _posterCancellation?.Cancel();
        _posterCancellation?.Dispose();

        var cancellation = new CancellationTokenSource();
        _posterCancellation = cancellation;

        _ = Task.Run(async () =>
        {
            try
            {
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    await Task.Delay(900, cancellation.Token).ConfigureAwait(false);

                    if (_disposed ||
                        generation != Volatile.Read(ref _generation) ||
                        !_player.IsPlaying)
                    {
                        return;
                    }

                    var target = PosterFile();
                    try
                    {
                        if (File.Exists(target))
                        {
                            File.Delete(target);
                        }
                    }
                    catch
                    {
                        // A locked poster is not fatal.
                    }

                    if (_player.TakeSnapshot(0, target, 720, 405) &&
                        File.Exists(target) &&
                        new FileInfo(target).Length > 0)
                    {
                        PosterPath = target;
                        PosterReady?.Invoke(this, target);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // A new reel was selected.
            }
            catch
            {
                // Preview art is optional.
            }
        }, cancellation.Token);
    }

    private static string PosterFile()
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Wallback Engine");
        System.IO.Directory.CreateDirectory(directory);
        return Path.Combine(directory, "poster.png");
    }

    private static void DeletePoster()
    {
        try
        {
            var poster = PosterFile();
            if (File.Exists(poster))
            {
                File.Delete(poster);
            }
        }
        catch
        {
            // Ignore: the preview simply falls back to the sketch.
        }
    }

    private static string? FindNativeDirectory()
    {
        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "win-arm64",
            Architecture.X86 => "win-x86",
            _ => "win-x64"
        };

        var directory = Path.Combine(AppContext.BaseDirectory, "libvlc", architecture);
        return Directory.Exists(directory) ? directory : null;
    }
}
