namespace Dysk.Core.Rules;

/// <summary>
/// Shipped presets. Any-process thresholds come from the spec.
/// Known-offender thresholds are a builder call: lower than the Any rules so offenders are caught early
/// (Balanced: alert at 2 GB/24h or 2 MB/s for 3 min; Strict: lower I/O priority at 1 GB/24h or 1 MB/s for 1 min).
/// </summary>
public static class PresetFactory
{
    private static readonly TimeSpan Cooldown = TimeSpan.FromHours(1);

    public static RuleSet Build(PresetKind kind) => kind switch
    {
        PresetKind.Relaxed => new(kind,
        [
            Any("relaxed-24h", "Any app: over 50 GB written in 24 h", new(IoDirection.Write, null, null, 50, false)),
            Any("relaxed-rate", "Any app: over 20 MB/s for 10 min", new(IoDirection.Write, 20, TimeSpan.FromMinutes(10), null, false)),
        ]),
        PresetKind.Balanced => new(kind,
        [
            Any("balanced-24h", "Any app: over 10 GB written in 24 h", new(IoDirection.Write, null, null, 10, false)),
            Any("balanced-idle-rate", "Any app: over 5 MB/s for 5 min while you're away", new(IoDirection.Write, 5, TimeSpan.FromMinutes(5), null, true)),
            .. Offenders("balanced", ActionKind.Alert, gb: 2, mbps: 2, sustained: TimeSpan.FromMinutes(3)),
            .. Folders("balanced", gb: 1, mbps: 2, sustained: TimeSpan.FromMinutes(3)),
        ]),
        PresetKind.Strict => new(kind,
        [
            Any("strict-24h", "Any app: over 3 GB written in 24 h", new(IoDirection.Write, null, null, 3, false)),
            Any("strict-idle-rate", "Any app: over 2 MB/s for 3 min while you're away", new(IoDirection.Write, 2, TimeSpan.FromMinutes(3), null, true)),
            .. Offenders("strict", ActionKind.LowerIoPriority, gb: 1, mbps: 1, sustained: TimeSpan.FromMinutes(1)),
            .. Folders("strict", gb: 0.5, mbps: 1, sustained: TimeSpan.FromMinutes(1)),
        ]),
        PresetKind.Custom => Build(PresetKind.Balanced) with { Preset = PresetKind.Custom },
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// A non-Custom rule set as currently shipped, or null if it is Custom or already current. Shipped presets are
    /// never edited in place (edits switch to Custom), so rebuilding them picks up new known offenders/folders.
    /// </summary>
    public static RuleSet? Refresh(RuleSet current)
    {
        if (current.Preset == PresetKind.Custom) return null;
        var shipped = Build(current.Preset);
        return shipped.Rules.SequenceEqual(current.Rules) ? null : shipped;
    }

    /// <summary>Known folders: alert only (the writer is usually System, which Dysk never acts on).</summary>
    private static IEnumerable<Rule> Folders(string prefix, double gb, double mbps, TimeSpan sustained)
    {
        foreach (var f in KnownFolders.All)
        {
            var match = new RuleMatch(MatchKind.Folder, f.Pattern);
            var slug = f.Name.ToLowerInvariant().Replace(' ', '-').Replace("(", "").Replace(")", "");
            yield return new($"{prefix}-folder-{slug}-24h", $"{f.Name}: alert over {gb} GB written in 24 h", true, match,
                new(IoDirection.Write, null, null, gb, false), new RuleAction(ActionKind.Alert), Cooldown);
            yield return new($"{prefix}-folder-{slug}-rate", $"{f.Name}: alert over {mbps} MB/s for {sustained.TotalMinutes:0} min", true, match,
                new(IoDirection.Write, mbps, sustained, null, false), new RuleAction(ActionKind.Alert), Cooldown);
        }
    }

    private static Rule Any(string id, string name, RuleCondition c) =>
        new(id, name, true, new RuleMatch(MatchKind.Any, null), c, new RuleAction(ActionKind.Alert), Cooldown);

    private static IEnumerable<Rule> Offenders(string prefix, ActionKind action, double gb, double mbps, TimeSpan sustained)
    {
        var verb = action == ActionKind.Alert ? "alert" : "lower disk priority";
        foreach (var o in KnownOffenders.All)
        {
            var match = new RuleMatch(MatchKind.Name, o.ExeName);
            var slug = o.ExeName.ToLowerInvariant().Replace(' ', '-');
            yield return new($"{prefix}-{slug}-24h", $"{o.Vendor} {o.ExeName}: {verb} over {gb} GB in 24 h", true, match,
                new(IoDirection.Write, null, null, gb, false), new RuleAction(action), Cooldown);
            yield return new($"{prefix}-{slug}-rate", $"{o.Vendor} {o.ExeName}: {verb} over {mbps} MB/s for {sustained.TotalMinutes:0} min", true, match,
                new(IoDirection.Write, mbps, sustained, null, false), new RuleAction(action), Cooldown);
        }
    }
}
