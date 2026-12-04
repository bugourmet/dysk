using System.Text.Json;

namespace Dysk.Core.Rules;

public sealed record KnownOffender(string ExeName, string Vendor, string Notes, string? FixHint);

/// <summary>Curated list shipped in Presets/known-offenders.json. Community PRs welcome.</summary>
public static class KnownOffenders
{
    private static readonly Lazy<IReadOnlyList<KnownOffender>> _all = new(Load);

    public static IReadOnlyList<KnownOffender> All => _all.Value;

    public static KnownOffender? Find(string exeName) =>
        All.FirstOrDefault(o => string.Equals(o.ExeName, exeName, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<KnownOffender> Load()
    {
        using var s = typeof(KnownOffenders).Assembly.GetManifestResourceStream("Dysk.Core.known-offenders.json")
            ?? throw new InvalidOperationException("known-offenders.json resource missing");
        return JsonSerializer.Deserialize<List<KnownOffender>>(s, RuleStore.Json) ?? [];
    }
}
