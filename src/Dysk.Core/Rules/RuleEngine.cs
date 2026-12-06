using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Dysk.Core.Collection;
using Dysk.Core.Common;

namespace Dysk.Core.Rules;

/// <param name="Reason">Human-readable, e.g. "wrote 12.4 GB in 24 h (limit 10 GB)".</param>
public sealed record RuleHit(Rule Rule, IExeStats Exe, RuleAction EffectiveAction, string Reason, DateTimeOffset At);

/// <summary>
/// Pure evaluation of rules against exe stats. Per exe: any matching Ignore rule skips it; otherwise only
/// the most specific matching level (ExactPath &gt; Name &gt; Glob &gt; Any) is evaluated. Cooldown per (rule, exe).
/// </summary>
public sealed class RuleEngine(IClock clock)
{
    private static readonly TimeSpan Window24h = TimeSpan.FromHours(24);
    private readonly Dictionary<(string RuleId, string Exe), DateTimeOffset> _lastHit = new();
    private readonly ConcurrentDictionary<string, Regex> _globs = new();
    private readonly object _lock = new();

    public IReadOnlyList<RuleHit> Evaluate(RuleSet rules, IEnumerable<IExeStats> exes, bool userIdle, IEnumerable<IFolderStats>? folders = null)
    {
        var now = clock.UtcNow;
        var enabled = rules.Rules.Where(r => r.Enabled).ToList();
        var hits = new List<RuleHit>();

        lock (_lock)
        {
            foreach (var exe in exes)
            {
                var matching = enabled.Where(r => Matches(r.Match, exe.ExePath)).ToList();
                if (matching.Count == 0 || matching.Any(r => r.Action.Kind == ActionKind.Ignore)) continue;

                var level = matching.Min(r => r.Match.Kind);
                foreach (var rule in matching.Where(r => r.Match.Kind == level))
                {
                    var reason = Check(rule.Condition, exe, userIdle, now);
                    if (reason is null) continue;

                    var key = (rule.Id, exe.ExePath.ToLowerInvariant());
                    if (_lastHit.TryGetValue(key, out var last) && now - last < rule.Cooldown) continue;
                    _lastHit[key] = now;

                    hits.Add(new RuleHit(rule, exe, Effective(rule, exe), reason, now));
                }
            }

            foreach (var folder in folders ?? [])
            {
                var matching = enabled.Where(r => r.Match.Kind == MatchKind.Folder &&
                    string.Equals(r.Match.Pattern, folder.Pattern, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matching.Count == 0 || matching.Any(r => r.Action.Kind == ActionKind.Ignore)) continue;

                foreach (var rule in matching)
                {
                    var reason = Check(rule.Condition, folder, userIdle, now);
                    if (reason is null) continue;

                    var key = (rule.Id, "folder:" + folder.Pattern.ToLowerInvariant());
                    if (_lastHit.TryGetValue(key, out var last) && now - last < rule.Cooldown) continue;
                    _lastHit[key] = now;

                    var top = folder.TopFiles(rule.Condition.Direction, 1);
                    var where = top.Count > 0 ? Path.GetDirectoryName(top[0].File) ?? folder.Pattern : folder.Pattern;
                    // The writer is usually System (a driver), which Dysk never acts on: folder rules only alert.
                    hits.Add(new RuleHit(rule, folder, new RuleAction(ActionKind.Alert), $"{reason} into {where}", now));
                }
            }
        }
        return hits;
    }

    public void ResetCooldown(string ruleId, string exePath)
    {
        lock (_lock) _lastHit.Remove((ruleId, exePath.ToLowerInvariant()));
    }

    public bool Matches(RuleMatch match, string exePath) => match.Kind switch
    {
        MatchKind.Any => true,
        MatchKind.ExactPath => string.Equals(match.Pattern, exePath, StringComparison.OrdinalIgnoreCase),
        MatchKind.Name => string.Equals(match.Pattern, Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase),
        MatchKind.Glob => match.Pattern is { } p && Glob(p).IsMatch(p.Contains('\\') || p.Contains('/') ? exePath : Path.GetFileName(exePath)),
        _ => false,
    };

    private Regex Glob(string pattern) => _globs.GetOrAdd(pattern, Common.Glob.ToRegex);

    private static string? Check(RuleCondition c, IExeStats exe, bool userIdle, DateTimeOffset now)
    {
        if (c.OnlyWhenIdle && !userIdle) return null;
        if (c.RateMBps is null && c.WindowGB is null) return null;

        var verb = c.Direction == IoDirection.Write ? "wrote" : "read";
        var parts = new List<string>();

        if (c.RateMBps is { } limit && c.SustainedFor is { } sustained)
        {
            if (exe.ObservedFor(now) < sustained) return null;
            var rate = exe.AverageMBps(c.Direction, sustained, now);
            if (rate < limit) return null;
            parts.Add($"{verb} {F(rate)} MB/s for {F(sustained.TotalMinutes)} min (limit {F(limit)} MB/s)");
        }

        if (c.WindowGB is { } gbLimit)
        {
            var gb = exe.TotalGB(c.Direction, Window24h, now);
            if (gb < gbLimit) return null;
            parts.Add($"{verb} {F(gb)} GB in 24 h (limit {F(gbLimit)} GB)");
        }

        var text = string.Join(" and ", parts);
        return c.OnlyWhenIdle ? text + " while you were away" : text;
    }

    private static RuleAction Effective(Rule rule, IExeStats exe)
    {
        var action = rule.Action;
        if (action.Kind is ActionKind.Alert or ActionKind.Ignore) return action;
        if (ActionPolicy.AsksFirst(action.Kind) && !ActionPolicy.TargetsOneApp(rule.Match.Kind)) return new RuleAction(ActionKind.Alert);
        return CriticalProcesses.IsCritical(exe.ExePath, exe.LiveProcesses.Select(p => p.Pid)) ? new RuleAction(ActionKind.Alert) : action;
    }

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
}
