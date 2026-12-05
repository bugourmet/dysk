namespace Dysk.Core.Rules;

public enum IoDirection { Write, Read }

/// <summary>Declared in specificity order, most specific first.</summary>
/// <summary>Folder: glob on the path of files written (e.g. *\AMD\MmdDumps\*); alert/ignore only.</summary>
public enum MatchKind { ExactPath, Name, Glob, Any, Folder }

public enum ActionKind { Ignore, Alert, LowerIoPriority, CapRate, Suspend, Kill }

public enum PresetKind { Relaxed, Balanced, Strict, Custom }

/// <param name="Pattern">Full path (ExactPath), exe file name (Name) or glob with * and ? (Glob). Case-insensitive. Null for Any.</param>
public sealed record RuleMatch(MatchKind Kind, string? Pattern);

/// <summary>All set conditions must hold. WindowGB is the total in a rolling 24 h.</summary>
public sealed record RuleCondition(
    IoDirection Direction,
    double? RateMBps,
    TimeSpan? SustainedFor,
    double? WindowGB,
    bool OnlyWhenIdle);

public sealed record RuleAction(ActionKind Kind, double? CapMBps = null);

public sealed record Rule(
    string Id,
    string Name,
    bool Enabled,
    RuleMatch Match,
    RuleCondition Condition,
    RuleAction Action,
    TimeSpan Cooldown);

public sealed record RuleSet(PresetKind Preset, IReadOnlyList<Rule> Rules);

public sealed record RuleLoadResult(bool Ok, string? Error, string? QuarantinedPath);
