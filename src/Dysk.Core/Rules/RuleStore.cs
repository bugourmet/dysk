using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dysk.Core.Rules;

/// <summary>Loads and saves rules.json. Never overwrites a user file it could not parse.</summary>
public sealed class RuleStore(string path)
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();

    public string Path { get; } = path;
    public RuleSet? Current { get; private set; }
    public event Action<RuleSet>? Changed;

    public RuleLoadResult Load()
    {
        lock (_gate)
        {
            if (!File.Exists(Path)) return new RuleLoadResult(true, null, null);

            string? error;
            RuleSet? set = null;
            try
            {
                set = JsonSerializer.Deserialize<RuleSet>(File.ReadAllText(Path), Json);
                error = set is null ? "rules file is empty" : null;
                if (set is not null)
                {
                    var errors = Validate(set);
                    if (errors.Count > 0) error = string.Join(Environment.NewLine, errors);
                }
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
            {
                error = $"rules file is not valid JSON: {e.Message}";
            }

            if (error is null)
            {
                Current = set;
                Changed?.Invoke(set!);
                return new RuleLoadResult(true, null, null);
            }

            var dir = System.IO.Path.GetDirectoryName(Path)!;
            var quarantine = System.IO.Path.Combine(dir, $"rules.invalid-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
            File.Move(Path, quarantine);
            return new RuleLoadResult(false, error, quarantine);
        }
    }

    /// <summary>
    /// Moves a rules file from its old location (before rules moved to the admin-only folder). Never overwrites.
    /// </summary>
    /// <returns>True if a file was moved.</returns>
    public static bool MoveLegacy(string legacyPath, string targetPath)
    {
        if (!File.Exists(legacyPath) || File.Exists(targetPath)) return false;
        File.Copy(legacyPath, targetPath);
        File.Delete(legacyPath);
        return true;
    }

    public void Save(RuleSet set)
    {
        var errors = Validate(set);
        if (errors.Count > 0) throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(set));

        lock (_gate)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(set, Json));
            if (File.Exists(Path)) File.Replace(tmp, Path, destinationBackupFileName: null);
            else File.Move(tmp, Path);
            Current = set;
        }
        Changed?.Invoke(set);
    }

    public static IReadOnlyList<string> Validate(RuleSet set)
    {
        var errors = new List<string>();
        if (set.Rules is null) { errors.Add("rule list is missing"); return errors; }

        foreach (var r in set.Rules)
        {
            var name = string.IsNullOrWhiteSpace(r.Name) ? r.Id : r.Name;
            if (string.IsNullOrWhiteSpace(r.Id)) errors.Add($"Rule '{name}': id is missing.");
            if (r.Match is null || r.Condition is null || r.Action is null)
            {
                errors.Add($"Rule '{name}': match, condition and action are required.");
                continue;
            }

            if (r.Match.Kind != MatchKind.Any && string.IsNullOrWhiteSpace(r.Match.Pattern))
                errors.Add($"Rule '{name}': a pattern is required for {r.Match.Kind} matching.");

            var c = r.Condition;
            if (r.Action.Kind != ActionKind.Ignore && c.RateMBps is null && c.WindowGB is null)
                errors.Add($"Rule '{name}': set a rate (MB/s) or a 24 h total (GB).");
            if (c.RateMBps is not null && (c.SustainedFor is null || c.SustainedFor <= TimeSpan.Zero))
                errors.Add($"Rule '{name}': a rate needs a 'sustained for' duration.");
            if (c.RateMBps is <= 0) errors.Add($"Rule '{name}': rate must be greater than 0.");
            if (c.WindowGB is <= 0) errors.Add($"Rule '{name}': 24 h total must be greater than 0.");
            if (c.SustainedFor > TimeSpan.FromHours(1))
                errors.Add($"Rule '{name}': 'sustained for' can be at most 1 hour.");

            if (r.Match.Kind == MatchKind.Folder && r.Action.Kind is not (ActionKind.Alert or ActionKind.Ignore))
                errors.Add($"Rule '{name}': folder rules can only alert or ignore.");
            if (ActionPolicy.AsksFirst(r.Action.Kind) && !ActionPolicy.TargetsOneApp(r.Match.Kind))
                errors.Add($"Rule '{name}': end or suspend only works on one specific app (match by name or path).");
            if (r.Action.Kind == ActionKind.CapRate && r.Action.CapMBps is not > 0)
                errors.Add($"Rule '{name}': rate cap needs a cap value in MB/s.");
            if (r.Cooldown < TimeSpan.Zero) errors.Add($"Rule '{name}': cooldown cannot be negative.");
        }
        return errors;
    }
}
