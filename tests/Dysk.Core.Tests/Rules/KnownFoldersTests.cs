using Dysk.Core.Rules;
using Xunit;

namespace Dysk.Core.Tests.Rules;

public sealed class KnownFoldersTests
{
    [Fact]
    public void Known_folders_json_loads_with_wildcard_patterns_and_notes()
    {
        Assert.NotEmpty(KnownFolders.All);
        Assert.All(KnownFolders.All, f =>
        {
            Assert.Contains('*', f.Pattern);
            Assert.Contains('\\', f.Pattern);
            Assert.False(string.IsNullOrWhiteSpace(f.Vendor));
            Assert.False(string.IsNullOrWhiteSpace(f.Notes));
            Assert.False(string.IsNullOrWhiteSpace(f.Name));
        });
        Assert.Contains(KnownFolders.All, f => f.Pattern == @"*\AMD\MmdDumps\*");
    }

    [Theory]
    [InlineData(PresetKind.Balanced, 1.0)]
    [InlineData(PresetKind.Strict, 0.5)]
    public void Balanced_and_strict_alert_on_every_known_folder(PresetKind kind, double gb)
    {
        var rules = PresetFactory.Build(kind).Rules.Where(r => r.Match.Kind == MatchKind.Folder).ToList();
        foreach (var f in KnownFolders.All)
        {
            var mine = rules.Where(r => r.Match.Pattern == f.Pattern).ToList();
            Assert.Equal(2, mine.Count);
            Assert.All(mine, r => Assert.Equal(ActionKind.Alert, r.Action.Kind));
            Assert.Contains(mine, r => r.Condition.WindowGB == gb);
        }
    }

    [Fact]
    public void Relaxed_has_no_folder_rules()
    {
        Assert.DoesNotContain(PresetFactory.Build(PresetKind.Relaxed).Rules, r => r.Match.Kind == MatchKind.Folder);
    }

    [Fact]
    public void Refresh_rebuilds_an_outdated_shipped_preset()
    {
        var current = PresetFactory.Build(PresetKind.Balanced);
        var old = current with { Rules = current.Rules.Where(r => r.Match.Kind != MatchKind.Folder).ToList() };
        var refreshed = PresetFactory.Refresh(old);
        Assert.NotNull(refreshed);
        Assert.Equal(current.Rules, refreshed!.Rules);
    }

    [Fact]
    public void Refresh_leaves_custom_and_up_to_date_sets_alone()
    {
        Assert.Null(PresetFactory.Refresh(PresetFactory.Build(PresetKind.Strict)));
        var custom = PresetFactory.Build(PresetKind.Custom);
        Assert.Null(PresetFactory.Refresh(custom with { Rules = custom.Rules.Take(1).ToList() }));
    }
}
