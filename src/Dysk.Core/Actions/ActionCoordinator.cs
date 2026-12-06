using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;

namespace Dysk.Core.Actions;

/// <summary>
/// Applies rule actions to processes. LowerIoPriority / CapRate become persistent per exe and are reapplied when
/// the exe starts again. A failed action on a process is not retried until that process restarts.
/// </summary>
public sealed class ActionCoordinator(IProcessActions actions, Func<int, DateTimeOffset?> startTimeOf)
{
    private readonly object _lock = new();
    private readonly Dictionary<string, RuleAction> _persistent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<ProcessInfo>> _applied = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int, DateTimeOffset), string> _failed = new();
    private readonly Dictionary<int, ProcessInfo> _suspended = new();

    public ActionCoordinator(IProcessActions actions) : this(actions, ProcessQuery.TryGetStartTime) { }

    public IProcessActions Native => actions;

    /// <summary>Raised when a persistent action is reapplied to a newly started process.</summary>
    public event Action<ProcessInfo, RuleAction, ActionResult>? Reapplied;

    public IReadOnlyCollection<ProcessInfo> Suspended
    {
        get { lock (_lock) return _suspended.Values.ToList(); }
    }

    public IReadOnlyDictionary<string, RuleAction> Persistent
    {
        get { lock (_lock) return new Dictionary<string, RuleAction>(_persistent, StringComparer.OrdinalIgnoreCase); }
    }

    public Task<IReadOnlyList<(ProcessInfo P, ActionResult R)>> ApplyAsync(RuleHit hit) =>
        ApplyAsync(hit.Exe.ExePath, hit.Exe.LiveProcesses, hit.EffectiveAction);

    public Task<IReadOnlyList<(ProcessInfo P, ActionResult R)>> ApplyAsync(string exePath, IEnumerable<ProcessInfo> processes, RuleAction action)
    {
        var procs = processes.ToList();
        return Task.Run<IReadOnlyList<(ProcessInfo, ActionResult)>>(() =>
        {
            if (action.Kind is ActionKind.Alert or ActionKind.Ignore) return [];

            if (action.Kind is ActionKind.LowerIoPriority or ActionKind.CapRate && (action.Kind != ActionKind.CapRate || actions.CapRateSupported))
                lock (_lock) _persistent[exePath] = action;

            return procs.Select(p => (p, Apply(exePath, p, action))).ToList();
        });
    }

    public void OnProcessStarted(ProcessInfo p)
    {
        RuleAction? action;
        lock (_lock) action = _persistent.GetValueOrDefault(p.ExePath);
        if (action is null) return;
        var r = Apply(p.ExePath, p, action);
        Reapplied?.Invoke(p, action, r);
    }

    public ActionResult Resume(ProcessInfo p)
    {
        var r = Verified(p) ?? actions.Resume(p);
        lock (_lock) _suspended.Remove(p.Pid);
        return r;
    }

    /// <summary>Resumes everything Dysk suspended. Called on exit so nothing stays frozen after Dysk is gone.</summary>
    public void ResumeAll()
    {
        foreach (var p in Suspended) Resume(p);
    }

    public void ClearPersistent(string exePath)
    {
        List<ProcessInfo> applied;
        RuleAction? action;
        lock (_lock)
        {
            _persistent.Remove(exePath, out action);
            _applied.Remove(exePath, out var list);
            applied = list ?? [];
        }
        foreach (var p in applied)
        {
            if (Verified(p) is not null) continue;
            if (action?.Kind == ActionKind.CapRate) actions.RemoveCap(p);
            else actions.RestoreIoPriority(p);
        }
    }

    private ActionResult Apply(string exePath, ProcessInfo p, RuleAction action)
    {
        if (CriticalProcesses.IsCritical(exePath, p.Pid))
            return ActionResult.Failed("Dysk never acts on core Windows processes or itself.");
        if (action.Kind == ActionKind.CapRate && !actions.CapRateSupported)
            return ActionResult.Failed("Rate cap is not supported on this Windows version.");

        lock (_lock)
            if (_failed.TryGetValue((p.Pid, p.StartTime), out var previous))
                return ActionResult.Failed($"Not retried until the process restarts: {previous}");

        var r = Verified(p) ?? action.Kind switch
        {
            ActionKind.LowerIoPriority => actions.LowerIoPriority(p),
            ActionKind.CapRate => actions.CapRate(p, action.CapMBps ?? 0),
            ActionKind.Suspend => actions.Suspend(p),
            ActionKind.Kill => actions.Kill(p),
            _ => ActionResult.Success,
        };

        lock (_lock)
        {
            if (!r.Ok) _failed[(p.Pid, p.StartTime)] = r.Error ?? "failed";
            else if (action.Kind == ActionKind.Suspend) _suspended[p.Pid] = p;
            else if (action.Kind is ActionKind.LowerIoPriority or ActionKind.CapRate)
            {
                if (!_applied.TryGetValue(exePath, out var list)) _applied[exePath] = list = [];
                list.Add(p);
            }
        }
        return r;
    }

    /// <summary>Null when pid still belongs to the same process; otherwise a failure.</summary>
    private ActionResult? Verified(ProcessInfo p) =>
        startTimeOf(p.Pid) == p.StartTime ? null : ActionResult.Failed("The process has exited.");
}
