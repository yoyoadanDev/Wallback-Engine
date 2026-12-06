using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wallback.Engine;

/// <summary>Reads and writes <see cref="WallbackSettings"/> as human-editable JSON.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public SettingsStore(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Wallback Engine");
        FilePath = Path.Combine(Directory, "settings.json");
    }

    public string Directory { get; }

    public string FilePath { get; }

    public WallbackSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new WallbackSettings();
            }

            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<WallbackSettings>(json, JsonOptions) ?? new WallbackSettings();
        }
        catch
        {
            // A corrupt or locked settings file should never stop the wallpaper.
            return new WallbackSettings();
        }
    }

    public void Save(WallbackSettings settings)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
        catch
        {
            // Settings are a convenience; failing to save must not crash the app.
        }
    }
}
