using System.Text.RegularExpressions;

namespace Dysk.Core.Common;

/// <summary>Case-insensitive Windows path globs: * any run, ? one char; / and \ are the same.</summary>
public static class Glob
{
    public static Regex ToRegex(string pattern) =>
        new("^" + Regex.Escape(pattern.Replace('/', '\\')).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Longest run without wildcards; a cheap Contains pre-check before the regex. Null if none.</summary>
    public static string? LongestLiteral(string pattern)
    {
        var best = pattern.Replace('/', '\\').Split('*', '?').MaxBy(s => s.Length);
        return string.IsNullOrEmpty(best) ? null : best;
    }
}
