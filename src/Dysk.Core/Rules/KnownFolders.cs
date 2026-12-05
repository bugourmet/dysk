using System.Text.Json;

namespace Dysk.Core.Rules;

/// <param name="Pattern">Glob on the full path of written files, e.g. *\AMD\MmdDumps\*.</param>
public sealed record KnownFolder(string Pattern, string Name, string Vendor, string Notes, string? FixHint);

/// <summary>
/// Folders that drivers or services fill silently. Often written by System (a kernel driver), which rules on
/// apps can't target, so these are matched by file path instead. Shipped in Presets/known-folders.json.
/// </summary>
public static class KnownFolders
{
    private static readonly Lazy<IReadOnlyList<KnownFolder>> _all = new(Load);

    public static IReadOnlyList<KnownFolder> All => _all.Value;

    public static KnownFolder? Find(string pattern) =>
        All.FirstOrDefault(f => string.Equals(f.Pattern, pattern, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<KnownFolder> Load()
    {
        using var s = typeof(KnownFolders).Assembly.GetManifestResourceStream("Dysk.Core.known-folders.json")
            ?? throw new InvalidOperationException("known-folders.json resource missing");
        return JsonSerializer.Deserialize<List<KnownFolder>>(s, RuleStore.Json) ?? [];
    }
}
