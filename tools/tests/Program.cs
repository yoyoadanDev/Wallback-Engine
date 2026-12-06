using System.Drawing;
using Wallback.Engine;

var failures = 0;

void Check(bool condition, string label)
{
    if (condition)
    {
        Console.WriteLine($"  ok   {label}");
        return;
    }

    failures++;
    Console.WriteLine($"  FAIL {label}");
}

void CheckRect(Rectangle actual, int x, int y, int width, int height, string label) =>
    Check(actual == new Rectangle(x, y, width, height),
        $"{label} (expected {x},{y} {width}x{height}; got {actual.X},{actual.Y} {actual.Width}x{actual.Height})");

Console.WriteLine("FitCalculator");

var canvas = new Size(1920, 1080);
var hd = new Size(1280, 720);
var portraitCanvas = new Size(1280, 1024);
var fullHd = new Size(1920, 1080);

CheckRect(FitCalculator.Compute(canvas, hd, WallpaperFit.Fill), 0, 0, 1920, 1080, "Fill covers the canvas");
CheckRect(FitCalculator.Compute(portraitCanvas, fullHd, WallpaperFit.Fit), 0, 152, 1280, 720, "Fit letterboxes a 16:9 reel");
CheckRect(FitCalculator.Compute(portraitCanvas, fullHd, WallpaperFit.Stretch), 0, 0, 1280, 1024, "Stretch uses every pixel");
CheckRect(FitCalculator.Compute(portraitCanvas, fullHd, WallpaperFit.Center), -320, -28, 1920, 1080, "Center keeps native pixels");
CheckRect(FitCalculator.Compute(canvas, new Size(640, 480), WallpaperFit.Fill), 0, -180, 1920, 1440, "Fill crops tall reels");
CheckRect(FitCalculator.Compute(canvas, Size.Empty, WallpaperFit.Fit), 0, 0, 1920, 1080, "Unknown video falls back to canvas");
CheckRect(FitCalculator.Compute(Size.Empty, hd, WallpaperFit.Fill), 0, 0, 1, 1, "Empty canvas stays safe");

Console.WriteLine("SettingsStore");

var directory = Path.Combine(Path.GetTempPath(), "wallback-tests-" + Guid.NewGuid().ToString("N"));
var store = new SettingsStore(directory);

var original = new WallbackSettings
{
    SourcePath = @"C:\Reels\aurora.mkv",
    Fit = WallpaperFit.Fit,
    Muted = false,
    Volume = 41,
    Loop = false,
    StartWithWindows = true,
    LaunchHidden = false,
    PauseOnBattery = false,
    PauseOnFullscreen = true,
    PauseWhenLocked = false,
    WindowLeft = 120.5,
    WindowTop = 88,
    ShownTrayHint = true
};

store.Save(original);
var loaded = store.Load();

Check(loaded.SourcePath == original.SourcePath, "Source path survives a round trip");
Check(loaded.Fit == WallpaperFit.Fit, "Fit survives as an enum name");
Check(!loaded.Muted && loaded.Volume == 41 && !loaded.Loop, "Playback flags survive");
Check(loaded.StartWithWindows && !loaded.LaunchHidden, "Startup flags survive");
Check(!loaded.PauseOnBattery && loaded.PauseOnFullscreen && !loaded.PauseWhenLocked, "Eco flags survive");
Check(loaded.WindowLeft == 120.5 && loaded.WindowTop == 88, "Window position survives");
Check(loaded.ShownTrayHint, "Tray hint flag survives");

File.WriteAllText(store.FilePath, "{ this is not json");
var recovered = store.Load();
Check(recovered.Fit == WallpaperFit.Fill && recovered.Volume == 65, "Corrupt settings fall back to defaults");

try
{
    Directory.Delete(directory, recursive: true);
}
catch
{
    // A locked temp file is not a test failure.
}

Console.WriteLine("StartupRegistrar");

var silentCommand = StartupRegistrar.BuildCommand(@"C:\Apps\Wallback.exe", silent: true);
var loudCommand = StartupRegistrar.BuildCommand(@"C:\Apps\Wallback.exe", silent: false);

Check(silentCommand == "\"C:\\Apps\\Wallback.exe\" --silent", "Silent startup is quoted and flagged");
Check(loudCommand == "\"C:\\Apps\\Wallback.exe\"", "Visible startup omits --silent");

if (Environment.GetEnvironmentVariable("WALLBACK_TEST_REGISTRY") == "1")
{
    Console.WriteLine("StartupRegistrar registry");

    StartupRegistrar.SetEnabled(true, @"C:\Apps\Wallback.exe", silent: true);
    Check(StartupRegistrar.IsEnabled(), "Run key is written");
    Check(StartupRegistrar.GetCommand() == "\"C:\\Apps\\Wallback.exe\" --silent", "Run key holds the silent command");

    StartupRegistrar.SetEnabled(false);
    Check(!StartupRegistrar.IsEnabled(), "Run key is removed");
}

Console.WriteLine();
Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
return failures == 0 ? 0 : 1;
