namespace Dysk.Core.Storage;

public static class DataPaths
{
    private static string? _root;

    /// <summary>%LocalAppData%\Dysk unless overridden (tests).</summary>
    public static string Root
    {
        get => _root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dysk");
        set => _root = value;
    }

    public static string Db => Path.Combine(Root, "dysk.db");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Rules => Path.Combine(Root, "rules.json");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Activity => Path.Combine(Root, "activity");
}
