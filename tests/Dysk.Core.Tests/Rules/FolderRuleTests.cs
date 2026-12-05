using Dysk.Core.Collection;
using Dysk.Core.Rules;
using Dysk.Core.Tests.Collection;
using Xunit;

namespace Dysk.Core.Tests.Rules;

internal sealed class FakeFolder(string pattern, string writer, string topFile) : IFolderStats
{
    public string Pattern => pattern;
    public string ExePath => writer;
    public IReadOnlyCollection<ProcessInfo> LiveProcesses { get; } = [new(4, writer, DateTimeOffset.UnixEpoch)];
    public double Gb { get; set; }
    public double AverageMBps(IoDirection d, TimeSpan w, DateTimeOffset now) => 0;
    public double TotalGB(IoDirection d, TimeSpan w, DateTimeOffset now) => d == IoDirection.Write ? Gb : 0;
    public TimeSpan ObservedFor(DateTimeOffset now) => TimeSpan.FromHours(2);
    public IReadOnlyList<(string File, long Bytes)> TopFiles(IoDirection d, int n) => [(topFile, 1)];
}

public sealed class FolderRuleTests
{
    private const string Amd = @"*\AMD\MmdDumps\*";
    private readonly RuleEngine _engine = new(new FakeClock(new DateTimeOffset(2026, 12, 5, 3, 0, 0, TimeSpan.Zero)));
    private readonly FakeFolder _folder = new(Amd, "System", @"C:\Windows\System32\AMD\MmdDumps\R-gpu-0.log") { Gb = 2 };

    private static Rule FolderRule(string id = "amd", ActionKind action = ActionKind.Alert, string pattern = Amd) =>
        new(id, "AMD driver dumps", true, new RuleMatch(MatchKind.Folder, pattern), new RuleCondition(IoDirection.Write, null, null, 1, false),
            new RuleAction(action), TimeSpan.FromHours(6));

    private IReadOnlyList<RuleHit> Eval(IEnumerable<IExeStats> exes, params Rule[] rules) =>
        _engine.Evaluate(new RuleSet(PresetKind.Custom, rules), exes, false, [_folder]);

    [Fact]
    public void Folder_rule_hits_and_names_writer_and_folder()
    {
        var hit = Assert.Single(Eval([], FolderRule()));
        Assert.Equal("System", hit.Exe.ExePath);
        Assert.Equal(ActionKind.Alert, hit.EffectiveAction.Kind);
        Assert.Contains("2 GB", hit.Reason);
        Assert.Contains(@"into C:\Windows\System32\AMD\MmdDumps", hit.Reason);
    }

    [Fact]
    public void Folder_rule_below_limit_or_other_pattern_does_not_hit()
    {
        _folder.Gb = 0.5;
        Assert.Empty(Eval([], FolderRule()));
        _folder.Gb = 2;
        Assert.Empty(Eval([], FolderRule(pattern: @"*\Other\*")));
    }

    [Fact]
    public void Folder_rules_ignore_apps_and_app_rules_ignore_folders()
    {
        var exe = new FakeStats(@"C:\x\hog.exe") { Gb = 5 };
        var hits = Eval([exe], FolderRule());
        Assert.DoesNotContain(hits, h => h.Exe.ExePath == exe.ExePath);

        var any = new Rule("any", "any", true, new RuleMatch(MatchKind.Any, null), new RuleCondition(IoDirection.Write, null, null, 1, false),
            new RuleAction(ActionKind.Alert), TimeSpan.FromHours(1));
        Assert.Equal([exe.ExePath], _engine.Evaluate(new RuleSet(PresetKind.Custom, [any]), [exe], false, [_folder]).Select(h => h.Exe.ExePath));
    }

    [Fact]
    public void Ignore_folder_rule_silences_the_folder()
    {
        Assert.Empty(Eval([], FolderRule(), FolderRule("quiet", ActionKind.Ignore)));
    }

    [Fact]
    public void Folder_rule_respects_cooldown()
    {
        Assert.Single(Eval([], FolderRule()));
        Assert.Empty(Eval([], FolderRule()));
    }

    [Fact]
    public void Validation_allows_only_alert_or_ignore_for_folder_rules()
    {
        Assert.Empty(RuleStore.Validate(new RuleSet(PresetKind.Custom, [FolderRule()])));
        Assert.Contains(RuleStore.Validate(new RuleSet(PresetKind.Custom, [FolderRule(action: ActionKind.Kill)])), e => e.Contains("folder"));
        Assert.NotEmpty(RuleStore.Validate(new RuleSet(PresetKind.Custom, [FolderRule(pattern: "")])));
    }
}
