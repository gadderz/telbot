using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace Telbot.Core;

internal sealed record FilterGroup(string Name, string[] All, string[] Exclude);

[Flags]
public enum NotificationDestinations { None = 0, Desktop = 1, Discord = 2, All = Desktop | Discord }

[JsonConverter(typeof(JsonStringEnumConverter<RuleMode>))]
public enum RuleMode { Keyword, Prefix, All }

public sealed record FilterRule(Guid Id, string Name, RuleMode Mode, string[] Terms, string[] Exclude,
    NotificationDestinations Destinations, bool Enabled = true);

public sealed record FilterMatch(string Name, NotificationDestinations Destinations);

public sealed class MessageFilter
{
    private readonly Regex[] exclusions;
    private readonly (FilterRule Rule, Regex[] Terms, Regex[] Exclude, string[] Prefixes)[] compiled;

    public FilterRule[] Rules { get; }
    public string[] GlobalExclusions { get; }
    public int RuleCount => Rules.Length;

    internal MessageFilter(string[] keywords, string[] prefixes, string[] exclusions, FilterGroup[] groups)
        : this(prefixes.Select(term => SimpleRule(term, RuleMode.Prefix))
            .Concat(keywords.Select(term => SimpleRule(term, RuleMode.Keyword)))
            .Concat(groups.Select(group => new FilterRule(Guid.NewGuid(), group.Name, RuleMode.All,
                group.All, group.Exclude, NotificationDestinations.All))).ToArray(), exclusions)
    {
    }

    public MessageFilter(FilterRule[] rules, string[] exclusions)
    {
        Rules = rules;
        GlobalExclusions = exclusions;
        this.exclusions = exclusions.Select(CompileTerm).ToArray();
        compiled = rules.Where(rule => rule.Enabled && rule.Destinations != NotificationDestinations.None).Select(rule => (
            rule, rule.Mode == RuleMode.Prefix ? [] : rule.Terms.Select(CompileTerm).ToArray(),
            rule.Exclude.Select(CompileTerm).ToArray(), rule.Mode == RuleMode.Prefix ? rule.Terms.Select(Normalize).ToArray() : [])).ToArray();
    }

    public string? Match(string message) => Evaluate(message).FirstOrDefault()?.Name;

    public IEnumerable<FilterMatch> Evaluate(string message)
    {
        string text = Normalize(message);
        if (exclusions.Any(pattern => pattern.IsMatch(text))) yield break;

        int start = Regex.Match(text, @"[\p{L}\p{N}]") is { Success: true } letter ? letter.Index : text.Length;
        foreach (var (rule, terms, exclude, prefixes) in compiled)
        {
            if (exclude.Any(pattern => pattern.IsMatch(text))) continue;
            bool matched = rule.Mode switch
            {
                RuleMode.Prefix => prefixes.Any(prefix => text.StartsWith(prefix, StringComparison.Ordinal)
                    || text.AsSpan(start).StartsWith(prefix, StringComparison.Ordinal)),
                RuleMode.All => terms.Length > 0 && terms.All(pattern => pattern.IsMatch(text)),
                _ => terms.Any(pattern => pattern.IsMatch(text)),
            };
            if (matched) yield return new FilterMatch(rule.Name, rule.Destinations);
        }
    }

    private static FilterRule SimpleRule(string term, RuleMode mode) =>
        new(Guid.NewGuid(), term, mode, [term], [], NotificationDestinations.All);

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
