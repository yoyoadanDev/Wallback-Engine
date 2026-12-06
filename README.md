# Wallback Engine

**A live wallpaper atelier for Windows.** Wallback hangs any video behind your
desktop icons, keeps it there through Explorer restarts, and stays out of the
way in the notification area. The interface is a compact, borderless
graphite-and-brass sketchbook: no chrome, no bright panels, no noise.

![Wallback Engine](assets/wallback-256.png)

## Screenshots

![The Wallback Engine window](screenshot1.png)

![A video wallpaper behind the desktop icons](screenshot2.png)

## What it does

- **Any reel LibVLC can play** — MP4, MKV, WebM, MOV, AVI, WMV, MPG, FLV, TS,
  OGV, GIF and more, with hardware decoding where the machine supports it.
- **Four fit modes**
  - **Fill** — cover the desktop and crop the overflow (default).
  - **Fit** — show the whole frame, letterboxed.
  - **Stretch** — distort to exactly fill the glass.
  - **Center** — native pixel size, centred.
- **Lives behind the icons** — the video is parented to Explorer's wallpaper
  layer, below the icon view, above the Windows wallpaper. Icons, right-click
  menus and drag-and-drop keep working normally.
- **Survives Explorer restarts** — a five-second watchdog finds the new
  desktop layer and re-hangs the reel automatically.
- **Quiet by design**
  - Starts with Windows, optionally straight to the tray.
  - Close or minimise folds into the tray; the reel keeps playing.
  - Single instance: launching again wakes the atelier instead of stacking a
    second wallpaper.
- **Eco pauses** — the reel rests on battery, while the session is locked, and
  when a fullscreen app owns the monitor. Toggle the first two from *Habits*.
- **Sound optional** — muted by default, with volume and a mute toggle.
- **Drop to hang** — drag a video onto the window or the preview card.
- **Remembers everything** — source, fit, volume, eco toggles, window position.

## The look

Graphite paper, sepia ink, brass accents, pencil rules, film-strip
perforations, crop marks and a hand-written voice. Typography is Segoe Print,
Georgia and Consolas, all bundled with Windows. No external theme or image
dependencies.

## Requirements

- Windows 10 or Windows 11, 64-bit (x64 or ARM64).
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to
  run the published app, or the .NET 8 SDK to build it.
- A GPU/driver that supports Direct3D 11 for hardware-decoded playback
  (software decoding still works without it).

## Build and run

```powershell
dotnet build WallbackEngine.sln -c Release
dotnet run --project src\Wallback.App\Wallback.App.csproj
```

The app launches visibly on a manual start. Only a `--silent` launch (used by
the startup entry) goes straight to the tray. If a silent launch has no reel
remembered yet, the window opens so you can choose one.

### Publish a folder

```powershell
# Framework-dependent (small; needs the .NET 8 Desktop Runtime)
tools\publish.ps1

# Self-contained (larger; runs on a clean Windows machine)
tools\publish.ps1 -SelfContained -Zip
```

Output lands in `dist\<runtime>`; the zip is written next to it. LibVLC's
native libraries are copied into `libvlc\win-x64` (or the matching runtime)
beside the executable.

### Tests

```powershell
dotnet run --project tools\tests\Wallback.Tests.csproj
```

The tests cover fit geometry, settings round-trips, corrupt-settings recovery
and startup command building. Set `WALLBACK_TEST_REGISTRY=1` to include a
write/read/remove check against `HKCU\...\Run` (it cleans up after itself).

## Using Wallback

| Action | How |
| --- | --- |
| Choose a reel | **Browse**, or drag a video onto the window/preview |
| Change fit | The four chips under **The Fit**, or the tray menu |
| Pause / play | The round button, the preview button, or the tray menu |
| Mute / volume | Speaker button and slider, or the tray menu |
| Fold away | **Fold to Tray**, the title-bar minimise/close, or Alt+F4 |
| Bring it back | Double-click the tray pencil, or launch Wallback again |
| Restore the Windows wallpaper | The square stop button, or **Exit Wallback** in the tray |
| Start with Windows | **Habits → Start with Windows** |

The tray menu also offers **Restart wallpaper**, which re-hangs the current reel
without touching your settings.

## Where things live

| Path | Purpose |
| --- | --- |
| `%LOCALAPPDATA%\Wallback Engine\settings.json` | Human-editable settings |
| `%LOCALAPPDATA%\Wallback Engine\poster.png` | Latest preview snapshot |
| `%LOCALAPPDATA%\Wallback Engine\wallback.log` | Small rolling log |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WallbackEngine` | Startup entry |

Deleting `settings.json` resets Wallback to its defaults on the next launch.

## Project layout

```
src/
  Wallback.Engine/          Reusable wallpaper SDK (net8.0-windows)
    Desktop/                WorkerW discovery and native surfaces
    Playback/               LibVLC wrapper and eco-pause policy
    Settings/               JSON store and startup registrar
    Wallpaper/              Fit geometry
    WallbackEngine.cs       Public facade
  Wallback.App/             WPF atelier + tray shell
    Themes/Sketch.xaml      Graphite & brass design system
tools/
  make-icon.ps1             Draws and packs the multi-size icon
  publish.ps1               Release folder/zip builder
  tests/                    Dependency-free assertion runner
  smoke/                    Manual desktop-attach harness
```

## Using the engine as an SDK

`Wallback.Engine` is a normal class library. It owns the native desktop
surface, playback and eco policy; you can drive it from any
`net8.0-windows` process with a message pump.

```csharp
using Wallback.Engine;

using var engine = new WallbackEngine();

engine.StateChanged += (_, _) =>
    Console.WriteLine($"{engine.IsPlaying} {engine.VideoWidth}x{engine.VideoHeight}");

await engine.StartAsync(new WallbackSettings
{
    SourcePath = @"C:\Reels\aurora.mkv",
    Fit = WallpaperFit.Fill,
    Muted = true,
    Loop = true
});

engine.SetFit(WallpaperFit.Fit);
engine.SetVolume(40);
engine.Pause();
engine.Play();
engine.Stop();      // restores the Windows wallpaper
```

Useful members: `StartAsync`, `LoadAsync`, `ReloadAsync`, `SetFit`,
`SetMuted`, `SetVolume`, `SetLoop`, `Play`, `Pause`, `TogglePlayPause`,
`Stop`, `RefreshLayout`, `ApplyPolicySettings`, `SetSessionSuspended`, plus
`StateChanged`, `PosterReady` and `Error` events.

The surface is created on its own message-pumping thread, so calls from a WPF,
WinForms or console thread do not block. `WallbackEngine` is disposable and
stops playback, destroys the desktop windows and restores the previous
wallpaper when disposed.

## Performance notes

- Hardware decoding is requested (`--avcodec-hw=any`); VLC falls back to
  software automatically.
- Decoding is capped at two threads to keep memory and CPU modest on laptops.
- Late frames are dropped rather than queued.
- The watchdog re-locates Explorer at most every five seconds, and only sends
  the wallpaper-layer request when the host is actually missing.
- Approximate working set with a 1080p H.264 reel: **300–400 MB**, including
  the .NET runtime and LibVLC. CPU use drops when the reel is paused by the
  eco policy; decoded buffers stay allocated while a reel is loaded.

## Limitations

- **Primary monitor only.** The wallpaper surface follows Explorer's primary
  desktop layer. Multi-monitor spanning is not implemented.
- DRM-protected content will not play through LibVLC.
- HDR tone mapping and unusual codecs depend on the installed LibVLC build.
- Exclusive-fullscreen games can cover the surface; Wallback pauses itself when
  it detects a fullscreen foreground window.
- A Windows Spotlight or slideshow wallpaper may repaint over the video until
  the next watchdog pass; use a static wallpaper for the cleanest result.

## Troubleshooting

- **"Explorer's desktop layer could not be found"** — restart Explorer
  (Task Manager → Windows Explorer → Restart) and choose the reel again. The
  watchdog normally recovers this by itself.
- **No tray icon** — check the overflow chevron in the notification area.
- **App seems to do nothing** — it may be running silently; launch it again to
  open the atelier, or check `wallback.log`.
- **Startup entry points at the wrong build** — launch the build you want to
  keep; Wallback rewrites the Run command with its current path on startup.

## License

MIT. See [LICENSE](LICENSE).
