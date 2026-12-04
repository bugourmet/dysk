using CommunityToolkit.Mvvm.ComponentModel;
using Dysk.Core.Rules;

namespace Dysk.App.Pages;

/// <summary>Rule list operations. Any edit to a shipped preset turns it into Custom.</summary>
public sealed partial class RulesViewModel : ObservableObject
{
    private readonly RuleStore _store;

    public RulesViewModel(RuleStore store)
    {
        _store = store;
        Reload();
    }

    [ObservableProperty] private PresetKind _preset;
    [ObservableProperty] private IReadOnlyList<Rule> _rules = [];
    [ObservableProperty] private string? _error;

    public void Reload()
    {
        var cur = _store.Current ?? PresetFactory.Build(PresetKind.Balanced);
        Preset = cur.Preset;
        Rules = cur.Rules;
    }

    public void SwitchPreset(PresetKind kind) => Save(PresetFactory.Build(kind));

    public void MarkCustom() => Save(new RuleSet(PresetKind.Custom, Rules.ToList()));

    public void Upsert(Rule rule)
    {
        var list = Rules.ToList();
        int i = list.FindIndex(r => r.Id == rule.Id);
        if (i >= 0) list[i] = rule; else list.Add(rule);
        Save(new RuleSet(PresetKind.Custom, list));
    }

    public void Delete(string id) => Save(new RuleSet(PresetKind.Custom, Rules.Where(r => r.Id != id).ToList()));

    public void SetEnabled(string id, bool enabled)
    {
        var r = Rules.FirstOrDefault(x => x.Id == id);
        if (r is not null && r.Enabled != enabled) Upsert(r with { Enabled = enabled });
    }

    public void Export(string path)
    {
        Error = null;
        try { File.Copy(_store.Path, path, overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = e.Message; }
    }

    /// <summary>Validates a copy of the file first; the user's file is never moved or changed.</summary>
    public void Import(string path)
    {
        Error = null;
        var tmpDir = Path.Combine(Path.GetTempPath(), "dysk-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmpDir);
            var copy = Path.Combine(tmpDir, "rules.json");
            File.Copy(path, copy);
            var probe = new RuleStore(copy);
            var result = probe.Load();
            if (!result.Ok || probe.Current is null) { Error = $"Could not import: {result.Error ?? "empty file"}"; return; }
            Save(probe.Current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error = e.Message; }
        finally { try { Directory.Delete(tmpDir, true); } catch { } }
    }

    private void Save(RuleSet set)
    {
        var errors = RuleStore.Validate(set);
        if (errors.Count > 0) { Error = string.Join(Environment.NewLine, errors); return; }
        Error = null;
        _store.Save(set);
        Reload();
    }
}
