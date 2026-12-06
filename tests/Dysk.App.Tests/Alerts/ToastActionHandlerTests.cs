using Dysk.Tests.Support;
using Dysk.App.Alerts;
using Dysk.App.Pages;
using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Alerts;

public sealed class ToastActionHandlerTests : IDisposable
{
    private const string Exe = @"C:\razer\RzAppEngine.exe";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dysk-toast-" + Guid.NewGuid().ToString("N"));
    private readonly RuleStore _store;
    private readonly RulesViewModel _rules;
    private readonly List<(string Exe, RuleAction Action)> _ran = [];
    private readonly List<RulePrefill> _opened = [];
    private readonly ToastActionHandler _h;

    public ToastActionHandlerTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new RuleStore(Path.Combine(_dir, "rules.json"));
        _store.Save(PresetFactory.Build(PresetKind.Balanced));
        _rules = new RulesViewModel(_store);
        _h = new ToastActionHandler(_rules,
            (exe, a) => { _ran.Add((exe, a)); return Task.FromResult<IReadOnlyList<(ProcessInfo, ActionResult)>>([(new ProcessInfo(1, exe, DateTimeOffset.UnixEpoch), ActionResult.Success)]); },
            p => _opened.Add(p),
            exe => exe.EndsWith("csrss.exe", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => TempDir.Delete(_dir);

    private string HitRuleId => _store.Current!.Rules.First(r => r.Condition.RateMBps is not null).Id;

    [Fact]
    public async Task allow_creates_exactpath_ignore_rule()
    {
        await _h.HandleAsync("allow", Exe, HitRuleId);
        var r = _store.Current!.Rules.Single(x => x.Action.Kind == ActionKind.Ignore);
        Assert.Equal(new RuleMatch(MatchKind.ExactPath, Exe), r.Match);
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task throttle_creates_lowerpriority_rule_and_runs_action()
    {
        var hit = _store.Current!.Rules.Single(r => r.Id == HitRuleId);
        await _h.HandleAsync("throttle", Exe, hit.Id);
        var r = _store.Current!.Rules.Single(x => x.Action.Kind == ActionKind.LowerIoPriority && x.Match.Kind == MatchKind.ExactPath);
        Assert.Equal(hit.Condition with { OnlyWhenIdle = false }, r.Condition);
        Assert.Equal((Exe, new RuleAction(ActionKind.LowerIoPriority)), Assert.Single(_ran));
    }

    [Fact]
    public async Task kill_runs_kill()
    {
        await _h.HandleAsync("kill", Exe, HitRuleId);
        Assert.Equal(ActionKind.Kill, Assert.Single(_ran).Action.Kind);
    }

    [Fact]
    public async Task kill_on_critical_is_rejected()
    {
        var msg = await _h.HandleAsync("kill", @"C:\Windows\System32\csrss.exe", HitRuleId);
        Assert.Empty(_ran);
        Assert.Contains("never", msg);
    }

    [Fact]
    public async Task suspend_runs_suspend()
    {
        await _h.HandleAsync("suspend", Exe, HitRuleId);
        Assert.Equal(ActionKind.Suspend, Assert.Single(_ran).Action.Kind);
    }

    [Fact]
    public async Task suspend_on_critical_is_rejected()
    {
        var msg = await _h.HandleAsync("suspend", @"C:\Windows\System32\csrss.exe", HitRuleId);
        Assert.Empty(_ran);
        Assert.Contains("never", msg);
    }

    [Fact]
    public async Task makerule_opens_editor_prefilled_with_hit_condition()
    {
        var hit = _store.Current!.Rules.Single(r => r.Id == HitRuleId);
        await _h.HandleAsync("makerule", Exe, hit.Id);
        Assert.Equal(new RulePrefill(Exe, hit.Condition), Assert.Single(_opened));
    }

    [Fact]
    public async Task ignore_does_nothing()
    {
        var before = _store.Current!.Rules;
        await _h.HandleAsync("ignore", Exe, HitRuleId);
        Assert.Equal(before, _store.Current!.Rules);
        Assert.Empty(_ran);
    }

    [Fact]
    public async Task unknown_rule_id_still_works_with_default_condition()
    {
        await _h.HandleAsync("throttle", Exe, "gone");
        Assert.Contains(_store.Current!.Rules, r => r.Action.Kind == ActionKind.LowerIoPriority && r.Match.Pattern == Exe);
    }

    [Fact]
    public async Task allow_on_folder_alert_ignores_the_folder_not_the_writer()
    {
        var folderRule = _store.Current!.Rules.First(r => r.Match.Kind == MatchKind.Folder);
        await _h.HandleAsync("allow", "System", folderRule.Id);
        var r = _store.Current!.Rules.Single(x => x.Action.Kind == ActionKind.Ignore);
        Assert.Equal(new RuleMatch(MatchKind.Folder, folderRule.Match.Pattern), r.Match);
        Assert.Empty(RuleStore.Validate(_store.Current!));
    }
}
