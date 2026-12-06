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
    /// <summary>%ProgramData%\Dysk: admin-only folder for rules.json (see AdminOnlyFolder).</summary>
    public static string AdminData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Dysk");

    /// <summary>Folder holding rules.json; Root unless set (normal admin runs use AdminData).</summary>
    public static string? RulesDir { get; set; }

    public static string Rules => Path.Combine(RulesDir ?? Root, "rules.json");
    public static string Logs => Path.Combine(Root, "logs");
    public static string Activity => Path.Combine(Root, "activity");
}
