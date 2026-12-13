using System.Text.RegularExpressions;

namespace ReleaseGate;

/// <summary>
/// Whether an answer states the facts its golden case names. Deterministic on purpose: the golden
/// label decides, not a judge. A fact is matched as a whole value, so "5" is not found in "15" or
/// "1.5", whatever the letter case, the spacing or the grouping of digits ("1,500" and "1500").
/// It does not understand paraphrase: a number spelled out as a word is not matched.
/// </summary>
public static partial class FactCheck
{
    /// <summary>The facts the answer does not state, in the order given.</summary>
    public static IReadOnlyList<string> Missing(IReadOnlyList<string> facts, string answer)
    {
        var text = Normalize(answer);
        return facts.Where(fact => !States(text, Normalize(fact))).ToList();
    }

    private static bool States(string text, string fact) =>
        Regex.IsMatch(
            text,
            $@"(?<![0-9])(?<![0-9]\.){Regex.Escape(fact)}(?![0-9])(?!\.[0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    private static string Normalize(string value) =>
        Whitespace().Replace(DigitGrouping().Replace(value, string.Empty), " ").Trim();

    [GeneratedRegex("(?<=[0-9]),(?=[0-9])")]
    private static partial Regex DigitGrouping();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
