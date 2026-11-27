using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Telbot.Core;

internal sealed record FilterGroup(string Name, string[] All, string[] Exclude);

public sealed class MessageFilter
{
    private readonly (string Term, Regex Pattern)[] keywords;
    private readonly Regex[] exclusions;
    private readonly string[] prefixes;
    private readonly (string Name, Regex[] All, Regex[] Exclude)[] groups;

    public int RuleCount => keywords.Length + prefixes.Length + groups.Length;

    internal MessageFilter(string[] keywords, string[] prefixes, string[] exclusions, FilterGroup[] groups)
    {
        if (keywords.Length == 0 && prefixes.Length == 0 && groups.Length == 0)
            throw new ArgumentException("Set at least one keyword, prefix, or group in [filters].");

        this.keywords = keywords.Select(term => (term, CompileTerm(term))).ToArray();
        this.exclusions = exclusions.Select(CompileTerm).ToArray();
        this.prefixes = prefixes.Select(Normalize).ToArray();
        this.groups = groups.Select(group => (
            group.Name,
            group.All.Select(CompileTerm).ToArray(),
            group.Exclude.Select(CompileTerm).ToArray())).ToArray();
    }

    public string? Match(string message)
    {
        string text = Normalize(message);
        if (exclusions.Any(pattern => pattern.IsMatch(text))) return null;

        int start = Regex.Match(text, @"[\p{L}\p{N}]") is { Success: true } letter ? letter.Index : text.Length;
        foreach (var prefix in prefixes)
            if (text.StartsWith(prefix, StringComparison.Ordinal) || text.AsSpan(start).StartsWith(prefix, StringComparison.Ordinal))
                return prefix;

        foreach (var (term, pattern) in keywords)
            if (pattern.IsMatch(text)) return term;

        foreach (var group in groups)
            if (group.All.All(pattern => pattern.IsMatch(text)) && !group.Exclude.Any(pattern => pattern.IsMatch(text)))
                return group.Name;

        return null;
    }

    public static string Normalize(string text)
    {
        var normalized = new StringBuilder(text.Length);
        foreach (Rune rune in text.ToLowerInvariant().Normalize(NormalizationForm.FormKD).EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
                continue;
            if (rune.Value == 'ß') normalized.Append("ss");
            else normalized.Append(rune.ToString());
        }
        return Regex.Replace(normalized.ToString(), @"\s+", " ").Trim();
    }

    private static Regex CompileTerm(string term) =>
        new(@"(?<![\p{L}\p{N}])" + Regex.Escape(Normalize(term)) + @"(?![\p{L}\p{N}])");
}
