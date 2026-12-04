using System.Text.Json;

namespace Dysk.App.Services;

public sealed class AppSettings
{
    public bool OnboardingDone { get; set; }
    public bool Autostart { get; set; }
    public int RetentionDays { get; set; } = 90;
    /// <summary>System, Light or Dark.</summary>
    public string Theme { get; set; } = "System";
    public Dictionary<string, double> RatedTbwByDrive { get; set; } = new();
}

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            return Normalize(JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings());
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Normalize(s), Json));
        File.Move(tmp, path, overwrite: true);
    }

    private static AppSettings Normalize(AppSettings s)
    {
        s.RetentionDays = Math.Clamp(s.RetentionDays, 7, 365);
        s.RatedTbwByDrive ??= new();
        if (s.Theme is not ("System" or "Light" or "Dark")) s.Theme = "System";
        return s;
    }
}
