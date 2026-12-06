namespace Wallback.Engine;

/// <summary>
/// Everything Wallback remembers between sessions. Serialised as JSON in
/// <c>%LOCALAPPDATA%\Wallback Engine\settings.json</c>.
/// </summary>
public sealed class WallbackSettings
{
    /// <summary>Full path of the reel currently hanging on the desktop.</summary>
    public string? SourcePath { get; set; }

    public WallpaperFit Fit { get; set; } = WallpaperFit.Fill;

    public bool Muted { get; set; } = true;

    public int Volume { get; set; } = 65;

    public bool Loop { get; set; } = true;

    /// <summary>Registered under HKCU\...\Run.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>When Windows starts us, stay in the tray instead of opening the atelier.</summary>
    public bool LaunchHidden { get; set; } = true;

    public bool PauseOnBattery { get; set; } = true;

    public bool PauseOnFullscreen { get; set; } = true;

    public bool PauseWhenLocked { get; set; } = true;

    public double? WindowLeft { get; set; }

    public double? WindowTop { get; set; }

    /// <summary>Set once the first "folded to tray" balloon has been shown.</summary>
    public bool ShownTrayHint { get; set; }

    public WallbackSettings Clone() => (WallbackSettings)MemberwiseClone();
}
