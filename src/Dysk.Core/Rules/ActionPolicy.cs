namespace Dysk.Core.Rules;

/// <summary>Guards on the drastic actions: kill and suspend can lose work or hang apps.</summary>
public static class ActionPolicy
{
    /// <summary>Never done automatically by a rule: the alert asks the user first.</summary>
    public static bool AsksFirst(ActionKind kind) => kind is ActionKind.Kill or ActionKind.Suspend;

    /// <summary>Only rules naming one app (by exe name or full path) may kill or suspend; never "any app" or a wildcard.</summary>
    public static bool TargetsOneApp(MatchKind kind) => kind is MatchKind.Name or MatchKind.ExactPath;
}
