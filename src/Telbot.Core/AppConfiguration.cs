using System.Globalization;
using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Telbot.Core;

public sealed class AppConfiguration(string rootDirectory)
{
    private readonly TomlTable document = TomlSerializer.Deserialize<TomlTable>(
        File.ReadAllText(Path.Combine(rootDirectory, "config.toml")))!;

    private TomlTable Telegram => ReadTable(document, "telegram");
    private TomlTable Chats => ReadTable(document, "chats", "conversas");

    public int ApiId => Read(Telegram, "api_id") is long id and > 0 and <= int.MaxValue
        ? (int)id : throw new ArgumentException("Enter a valid number in [telegram].api_id.");

    public string ApiHash => Read(Telegram, "api_hash") is string hash && Regex.IsMatch(hash, @"\A[0-9a-fA-F]{32}\z")
        ? hash : throw new ArgumentException("Enter your Telegram API hash in [telegram].api_hash.");

    public long[] Ids => ResolveChats(Aliases);

    public Dictionary<string, long> Aliases
    {
        get
        {
            var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, id) in ReadTable(Chats, "aliases", "alias"))
            {
                string alias = name.Trim();
                if (alias.Length == 0 || long.TryParse(alias, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                    throw new ArgumentException($"Choose a descriptive name for alias '{name}'.");
                if (id is not (long and < 0))
                    throw new ArgumentException($"Enter a negative chat ID for alias '{name}' in [chats.aliases].");
                if (!result.TryAdd(alias, (long)id))
                    throw new ArgumentException($"Alias '{name}' is duplicated in [chats.aliases].");
            }
            return result;
        }
    }

    public Dictionary<long, HashSet<int>> Topics
    {
        get
        {
            var result = new Dictionary<long, HashSet<int>>();
            var topics = ReadTable(Chats, "topics", "topicos");
            if (topics.Count == 0) return result;

            var aliases = Aliases;
            var selected = ResolveChats(aliases).ToHashSet();
            foreach (var (chat, selection) in topics)
            {
                long id = ResolveChat(chat, aliases, "[chats.topics]");
                if (!selected.Contains(id))
                    throw new ArgumentException($"Include '{chat}' in [chats].ids before selecting its topics.");
                if (selection is not TomlArray list || list.Count == 0 || list.Any(item => item is not (long and > 0 and <= int.MaxValue)))
                    throw new ArgumentException($"The topic selection for '{chat}' needs at least one positive integer ID.");
                if (!result.TryAdd(id, list.Cast<long>().Select(item => (int)item).ToHashSet()))
                    throw new ArgumentException($"Chat '{chat}' has more than one topic selection.");
            }
            return result;
        }
    }

    public MessageFilter Filter
    {
        get
        {
            var filters = ReadTable(document, "filters", "filtros");
            return new MessageFilter(
                ReadTerms(filters, "keywords", "palavras", "[filters]"),
                ReadTerms(filters, "prefixes", "prefixos", "[filters]"),
                ReadTerms(filters, "exclude", "ignorar", "[filters]"),
                ReadFilterGroups(filters));
        }
    }

    public static string DescribeError(Exception error) => error switch
    {
        FileNotFoundException => "config.toml is missing. Copy config.example.toml to get started.",
        TomlException => "config.toml contains invalid TOML.",
        _ => error.Message,
    };

    private long[] ResolveChats(Dictionary<string, long> aliases)
    {
        if (Read(Chats, "ids") is not TomlArray ids || ids.Count == 0)
            throw new ArgumentException("Add at least one chat alias or negative ID in [chats].ids.");

        return ids.Select(id => ResolveChat(id, aliases, "[chats].ids")).Distinct().ToArray();
    }

    private static long ResolveChat(object? value, Dictionary<string, long> aliases, string field)
    {
        if (value is long number && number < 0) return number;
        if (value is string name)
        {
            if (aliases.TryGetValue(name.Trim(), out long id)) return id;
            if (long.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id < 0) return id;
            throw new ArgumentException($"Alias '{name}' in {field} was not found. Check [chats.aliases] or use a negative chat ID.");
        }
        throw new ArgumentException($"Use an alias or negative chat ID in {field}.");
    }

    // Legacy Portuguese keys are accepted so existing local configurations can be reused as-is.
    private static object? Read(TomlTable table, string key, string? legacyKey = null)
    {
        if (table.TryGetValue(key, out var value)) return value;
        return legacyKey is not null && table.TryGetValue(legacyKey, out value) ? value : null;
    }

    private static TomlTable ReadTable(TomlTable table, string key, string? legacyKey = null) => Read(table, key, legacyKey) switch
    {
        null => new TomlTable(),
        TomlTable section => section,
        _ => throw new ArgumentException($"'{key}' must be a TOML table."),
    };

    private static string[] ReadTerms(TomlTable table, string field, string legacyField, string section)
    {
        var value = Read(table, field, legacyField);
        if (value is null) return [];
        if (value is TomlArray array && array.All(item => item is string text && MessageFilter.Normalize(text).Length > 0))
            return array.Cast<string>().ToArray();
        throw new ArgumentException($"{section}.{field} must be a list of nonempty strings.");
    }

    private static FilterGroup[] ReadFilterGroups(TomlTable filters)
    {
        var groups = new List<FilterGroup>();
        foreach (var (name, definition) in ReadTable(filters, "groups", "grupos"))
        {
            if (string.IsNullOrWhiteSpace(name) || definition is not TomlTable group)
                throw new ArgumentException("Each filter group needs a name and a TOML table.");

            string section = $"[filters.groups.\"{name}\"]";
            var required = ReadTerms(group, "all", "todos", section);
            if (required.Length == 0)
                throw new ArgumentException($"{section}.all needs at least one term.");

            groups.Add(new FilterGroup(name, required, ReadTerms(group, "exclude", "ignorar", section)));
        }
        return groups.ToArray();
    }
}
