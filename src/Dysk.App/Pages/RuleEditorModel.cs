using Dysk.Core.Rules;

namespace Dysk.App.Pages;

/// <summary>Form-friendly mutable rule (minutes instead of TimeSpan). Build() validates with RuleStore.Validate.</summary>
public sealed class RuleEditorModel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public MatchKind MatchKind { get; set; } = MatchKind.Any;
    public string? Pattern { get; set; }
    public IoDirection Direction { get; set; } = IoDirection.Write;
    public double? RateMBps { get; set; }
    public double? SustainedMinutes { get; set; }
    public double? WindowGB { get; set; }
    public bool OnlyWhenIdle { get; set; }
    public ActionKind ActionKind { get; set; } = ActionKind.Alert;
    public double? CapMBps { get; set; }
    public double CooldownMinutes { get; set; } = 60;

    public static RuleEditorModel FromRule(Rule r) => new()
    {
        Id = r.Id, Name = r.Name, Enabled = r.Enabled, MatchKind = r.Match.Kind, Pattern = r.Match.Pattern,
        Direction = r.Condition.Direction, RateMBps = r.Condition.RateMBps, SustainedMinutes = r.Condition.SustainedFor?.TotalMinutes,
        WindowGB = r.Condition.WindowGB, OnlyWhenIdle = r.Condition.OnlyWhenIdle, ActionKind = r.Action.Kind, CapMBps = r.Action.CapMBps,
        CooldownMinutes = r.Cooldown.TotalMinutes,
    };

    public static RuleEditorModel FromPrefill(RulePrefill p)
    {
        var m = new RuleEditorModel
        {
            Name = $"{Path.GetFileName(p.ExePath)}: custom rule",
            MatchKind = MatchKind.ExactPath,
            Pattern = p.ExePath,
            WindowGB = 2,
        };
        if (p.Condition is { } c)
        {
            m.Direction = c.Direction; m.RateMBps = c.RateMBps; m.SustainedMinutes = c.SustainedFor?.TotalMinutes;
            m.WindowGB = c.WindowGB; m.OnlyWhenIdle = c.OnlyWhenIdle;
        }
        return m;
    }

    public (Rule? Rule, IReadOnlyList<string> Errors) Build()
    {
        var rule = new Rule(Id, string.IsNullOrWhiteSpace(Name) ? "Unnamed rule" : Name.Trim(), Enabled,
            new RuleMatch(MatchKind, MatchKind == MatchKind.Any ? null : Pattern?.Trim()),
            new RuleCondition(Direction, RateMBps, SustainedMinutes is { } s ? TimeSpan.FromMinutes(s) : null, WindowGB, OnlyWhenIdle),
            new RuleAction(ActionKind, ActionKind == ActionKind.CapRate ? CapMBps : null),
            TimeSpan.FromMinutes(Math.Max(0, CooldownMinutes)));
        var errors = RuleStore.Validate(new RuleSet(PresetKind.Custom, [rule]));
        return errors.Count == 0 ? (rule, errors) : (null, errors);
    }
}
