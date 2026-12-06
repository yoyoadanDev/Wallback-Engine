using Wallback.Engine;

var source = args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "sample.mp4");
Console.WriteLine($"Source: {source} (exists={File.Exists(source)})");

using var engine = new WallbackEngine();
engine.StateChanged += (_, _) => Console.WriteLine(
    $"  state attached={engine.IsAttached} playing={engine.IsPlaying} paused={engine.IsPaused} " +
    $"policy={engine.IsPausedByPolicy} video={engine.VideoWidth}x{engine.VideoHeight} err={engine.LastError}");

var settings = new WallbackSettings
{
    SourcePath = source,
    Fit = WallpaperFit.Fill,
    Muted = true
};

await engine.StartAsync(settings);

for (var i = 0; i < 14; i++)
{
    await Task.Delay(500);
    var process = System.Diagnostics.Process.GetCurrentProcess();
    process.Refresh();
    Console.WriteLine(
        $"t={(i + 1) * 0.5:0.0}s ws={process.WorkingSet64 / 1048576}MB pm={process.PrivateMemorySize64 / 1048576}MB " +
        $"attached={engine.IsAttached} host={engine.HostClass} " +
        $"playing={engine.IsPlaying} video={engine.VideoWidth}x{engine.VideoHeight} " +
        $"duration={engine.DurationMs}ms poster={engine.PosterPath} err={engine.LastError}");
}

Console.WriteLine("Changing fit to Fit...");
engine.SetFit(WallpaperFit.Fit);
await Task.Delay(1200);

Console.WriteLine("Pausing...");
engine.Pause();
await Task.Delay(1200);
Console.WriteLine($"paused={engine.IsPaused} playing={engine.IsPlaying}");

Console.WriteLine("Playing...");
engine.Play();
await Task.Delay(1200);

Console.WriteLine("Stopping (restoring wallpaper)...");
engine.Stop();
await Task.Delay(500);

Console.WriteLine("Done.");
