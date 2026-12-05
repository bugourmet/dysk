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
    public int RefreshSeconds { get; set; } = 1;
    public int ChartMinutes { get; set; } = 10;
    public bool ActivityLog { get; set; }
}

public sealed class SettingsStore(string path)
{
    public static readonly int[] RefreshChoices = [1, 2, 5];
    public static readonly int[] ChartChoices = [1, 5, 10, 30];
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
        if (!RefreshChoices.Contains(s.RefreshSeconds)) s.RefreshSeconds = 1;
        if (!ChartChoices.Contains(s.ChartMinutes)) s.ChartMinutes = 10;
        return s;
    }
}
