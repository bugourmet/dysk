using Dysk.App.Pages;
using Dysk.Core.Rules;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class RuleEditorModelTests
{
    [Fact]
    public void FromPrefill_targets_exact_path_with_default_condition()
    {
        var m = RuleEditorModel.FromPrefill(new RulePrefill(@"C:\x\hog.exe", null));
        Assert.Equal(MatchKind.ExactPath, m.MatchKind);
        Assert.Equal(@"C:\x\hog.exe", m.Pattern);
        Assert.Equal(ActionKind.Alert, m.ActionKind);
        Assert.Equal("hog.exe", m.Name.Split(':')[0]);
        var (rule, errors) = m.Build();
        Assert.Empty(errors);
        Assert.NotNull(rule);
    }

    [Fact]
    public void Roundtrip_from_rule_and_back()
    {
        var original = PresetFactory.Build(PresetKind.Strict).Rules.First(r => r.Condition.RateMBps is not null);
        var (rule, errors) = RuleEditorModel.FromRule(original).Build();
        Assert.Empty(errors);
        Assert.Equal(original, rule);
    }

    [Fact]
    public void Build_reports_validation_errors()
    {
        var m = RuleEditorModel.FromPrefill(new RulePrefill(@"C:\a.exe", null));
        m.RateMBps = null;
        m.WindowGB = null;
        var (rule, errors) = m.Build();
        Assert.Null(rule);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void New_rule_gets_fresh_id()
    {
        var a = RuleEditorModel.FromPrefill(new RulePrefill(@"C:\a.exe", null)).Build().Rule!;
        var b = RuleEditorModel.FromPrefill(new RulePrefill(@"C:\a.exe", null)).Build().Rule!;
        Assert.NotEqual(a.Id, b.Id);
    }
}
