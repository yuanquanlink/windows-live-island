using System.Text.Json;
using System.IO;

namespace LiveIsland.Probe;

public sealed class LiveIslandSettings
{
    public bool WechatOcrPreviewEnabled { get; set; }
    public bool DoNotDisturbEnabled { get; set; }
}

public sealed class LiveIslandSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _path = Path.Combine(LocalAppDataPaths.DataDirectory, "settings.json");

    public LiveIslandSettings Load()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<LiveIslandSettings>(File.ReadAllText(_path)) ?? new LiveIslandSettings()
                : new LiveIslandSettings();
        }
        catch (IOException)
        {
            return new LiveIslandSettings();
        }
        catch (JsonException)
        {
            return new LiveIslandSettings();
        }
    }

    public void Save(LiveIslandSettings settings)
    {
        Directory.CreateDirectory(LocalAppDataPaths.DataDirectory);
        File.WriteAllText(_path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
