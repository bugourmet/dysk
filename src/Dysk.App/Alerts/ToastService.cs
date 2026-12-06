using System.Globalization;
using CommunityToolkit.WinUI.Notifications;
using Dysk.App.Pages;
using Dysk.Core;
using Dysk.Core.Rules;
using Serilog;

namespace Dysk.App.Alerts;

/// <summary>Windows toasts for alerts. If toasts are off in Windows, the alert is still in history and the tray turns red.</summary>
public sealed class ToastService
{
    private readonly ToastActionHandler _handler;
    private readonly Action<Action> _ui;

    public ToastService(ToastActionHandler handler, Action<Action> runOnUi)
    {
        _handler = handler;
        _ui = runOnUi;
        ToastNotificationManagerCompat.OnActivated += e => _ui(() => _ = Activated(ToastArguments.Parse(e.Argument)));
    }

    public void ShowAlert(AlertRaised a)
    {
        var hit = a.Hit;
        var name = Path.GetFileName(hit.Exe.ExePath);
        var gb = hit.Exe.TotalGB(hit.Rule.Condition.Direction, TimeSpan.FromHours(24), hit.At);
        var projection = Formatting.ProjectedTBPerYear(gb).ToString("0.#", CultureInfo.InvariantCulture);
        bool ask = a.NeedsConfirmation;
        bool auto = !ask && hit.EffectiveAction.Kind is not (ActionKind.Alert or ActionKind.Ignore);
        bool critical = CriticalProcesses.IsCritical(hit.Exe.ExePath, hit.Exe.LiveProcesses.Select(p => p.Pid));
        bool folder = hit.Rule.Match.Kind == MatchKind.Folder;

        var b = new ToastContentBuilder()
            .AddArgument("action", "open").AddArgument("exe", hit.Exe.ExePath).AddArgument("rule", hit.Rule.Id)
            .AddText(folder ? $"{FolderTitle(hit)} — written by {name}"
                : ask ? $"Dysk: {(hit.EffectiveAction.Kind == ActionKind.Kill ? "end" : "suspend")} {name}? Your rule asks for it."
                : auto ? $"Dysk: {Verb(hit.EffectiveAction.Kind)} {name}" : $"{name} — heavy disk {(hit.Rule.Condition.Direction == IoDirection.Write ? "writes" : "reads")}")
            .AddText(Capitalize(hit.Reason) + ".")
            .AddAttributionText($"≈ {projection} TB per year at this pace" + (a.Record.Result is { } r && auto ? $" · {r}" : ""));

        foreach (var (label, action) in Buttons(hit.EffectiveAction.Kind, hit.Rule.Match.Kind, critical))
            b.AddButton(Button(label, action, hit));
        Show(b);
    }

    /// <summary>
    /// Toast buttons (label, action). Kill/suspend rules only ask: the user confirms. Automatic priority/cap offers Undo.
    /// Windows shows at most 5 buttons.
    /// </summary>
    public static IReadOnlyList<(string Label, string Action)> Buttons(ActionKind effective, MatchKind match, bool critical)
    {
        if (ActionPolicy.AsksFirst(effective))
            return [(effective == ActionKind.Kill ? "End it" : "Suspend it", effective == ActionKind.Kill ? "kill" : "suspend"),
                    ("Not now", "ignore"), ("Always allow", "allow")];
        if (effective is not (ActionKind.Alert or ActionKind.Ignore))
            return [("Undo", "undo"), ("Always allow", "allow")];
        if (match == MatchKind.Folder)
            return [("Ignore", "ignore"), ("Always allow", "allow")];
        var list = new List<(string, string)> { ("Ignore", "ignore"), ("Always allow", "allow") };
        if (!critical) { list.Add(("Throttle", "throttle")); list.Add(("Kill", "kill")); }
        list.Add(("Make rule…", "makerule"));
        return list;
    }

    /// <summary>Known folder name (e.g. "AMD driver dumps"), else the pattern.</summary>
    private static string FolderTitle(RuleHit hit) =>
        KnownFolders.Find(hit.Rule.Match.Pattern ?? "")?.Name ?? hit.Rule.Match.Pattern ?? "Folder";

    public void ShowMessage(string text) => Show(new ToastContentBuilder().AddArgument("action", "none").AddText("Dysk").AddText(text));

    private static ToastButton Button(string label, string action, RuleHit hit) =>
        new ToastButton().SetContent(label).AddArgument("action", action).AddArgument("exe", hit.Exe.ExePath).AddArgument("rule", hit.Rule.Id);

    private async Task Activated(ToastArguments args)
    {
        args.TryGetValue("action", out string? action);
        args.TryGetValue("exe", out string? exe);
        args.TryGetValue("rule", out string? rule);
        if (exe is null || action is null or "none") return;
        try
        {
            switch (action)
            {
                case "open":
                    App.ShowMain();
                    AppServices.Main?.ShowProcess(exe);
                    return;
                case "undo":
                    AppServices.Monitor.Actions.ClearPersistent(exe);
                    ShowMessage($"{Path.GetFileName(exe)} is back to normal.");
                    return;
                default:
                    var msg = await _handler.HandleAsync(action, exe, rule ?? "");
                    if (msg is not null) ShowMessage(msg);
                    return;
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "Toast action {Action} failed", action);
        }
    }

    private static void Show(ToastContentBuilder b)
    {
        try { b.Show(); }
        catch (Exception e) { Log.Warning(e, "Could not show toast (notifications may be turned off)"); }
    }

    private static string Verb(ActionKind k) => k switch
    {
        ActionKind.LowerIoPriority => "lowered disk priority of",
        ActionKind.CapRate => "capped",
        ActionKind.Suspend => "suspended",
        ActionKind.Kill => "ended",
        _ => "flagged",
    };

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
