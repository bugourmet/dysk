using Dysk.App.Pages;
using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Rules;

namespace Dysk.App.Alerts;

/// <summary>What each toast button does. Buttons that remember a choice save it as a rule.</summary>
public sealed class ToastActionHandler(
    RulesViewModel rules,
    Func<string, RuleAction, Task<IReadOnlyList<(ProcessInfo P, ActionResult R)>>> runAction,
    Action<RulePrefill> openEditor,
    Func<string, bool> isCritical)
{
    private static readonly RuleCondition Fallback = new(IoDirection.Write, null, null, 2, false);

    /// <returns>A short message for the user, or null.</returns>
    public async Task<string?> HandleAsync(string action, string exePath, string ruleId)
    {
        rules.Reload();
        var hit = rules.Rules.FirstOrDefault(r => r.Id == ruleId);
        var name = Path.GetFileName(exePath);
        var match = new RuleMatch(MatchKind.ExactPath, exePath);

        switch (action)
        {
            case "allow" when hit?.Match.Kind == MatchKind.Folder:
                rules.Upsert(new Rule(NewId(), $"Always allow writes into {hit.Match.Pattern}", true, hit.Match,
                    new RuleCondition(IoDirection.Write, null, null, null, false), new RuleAction(ActionKind.Ignore), TimeSpan.Zero));
                return rules.Error ?? "Dysk won't warn about this folder any more.";

            case "allow":
                rules.Upsert(new Rule(NewId(), $"Always allow {name}", true, match,
                    new RuleCondition(IoDirection.Write, null, null, null, false), new RuleAction(ActionKind.Ignore), TimeSpan.Zero));
                return rules.Error ?? $"{name} won't trigger alerts any more.";

            case "throttle":
            {
                var cond = (hit?.Condition ?? Fallback) with { OnlyWhenIdle = false };
                rules.Upsert(new Rule(NewId(), $"Lower disk priority of {name}", true, match, cond,
                    new RuleAction(ActionKind.LowerIoPriority), TimeSpan.FromHours(1)));
                return Summary(await runAction(exePath, new RuleAction(ActionKind.LowerIoPriority)), $"Lowered disk priority of {name}.");
            }

            case "kill":
                if (isCritical(exePath)) return "Dysk never ends core Windows processes.";
                return Summary(await runAction(exePath, new RuleAction(ActionKind.Kill)), $"Ended {name}.");

            case "suspend":
                if (isCritical(exePath)) return "Dysk never suspends core Windows processes.";
                return Summary(await runAction(exePath, new RuleAction(ActionKind.Suspend)), $"Suspended {name}. Resume it from its page in Dysk.");

            case "makerule":
                openEditor(new RulePrefill(exePath, hit?.Condition));
                return null;

            default:
                return null;
        }
    }

    private static string Summary(IReadOnlyList<(ProcessInfo P, ActionResult R)> results, string ok)
    {
        if (results.Count == 0) return "It is no longer running.";
        var failed = results.Where(r => !r.R.Ok).ToList();
        return failed.Count == 0 ? ok : string.Join(" ", failed.Select(f => f.R.Error).Distinct());
    }

    private static string NewId() => Guid.NewGuid().ToString("N");
}
