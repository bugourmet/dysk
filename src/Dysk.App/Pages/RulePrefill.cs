using Dysk.Core.Rules;

namespace Dysk.App.Pages;

/// <summary>Passed to the Rules page to open the editor for a specific exe.</summary>
public sealed record RulePrefill(string ExePath, RuleCondition? Condition);
