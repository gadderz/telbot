using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Telbot.Core;
using Telbot.Discord;
using Telbot.Telegram;

namespace Telbot.Web;

internal sealed record SavedChat(long Id, string Name, int[] Topics);
internal sealed record RuleSettings(FilterRule[] Rules, string[] GlobalExclusions);
internal sealed record DiscordWebhookSettings(Guid Id, string Name, string? Url);
internal sealed record LocalSettings(TelegramCredentials? Telegram, SavedChat[] Chats, RuleSettings Filters,
    DiscordWebhookSettings[] DiscordWebhooks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DiscordWebhookUrl = null);
internal sealed record SettingsSnapshot(LocalSettings Settings, MonitoringPlan Plan, string? SettingsError = null);

internal sealed class SettingsStore
{
    private readonly object gate = new();
    private static readonly Guid OriginalDiscordId = new("0c4f519c-18bd-479d-a0cd-1ce36b4ee08c");
    private readonly string file;
    private SettingsSnapshot current;

    public SettingsStore(string rootDirectory)
    {
        file = Path.Combine(AppPaths.GetDataDirectory(rootDirectory), "settings.json");
        var empty = new LocalSettings(null, [], new([], []), []);
        try
        {
            var settings = File.Exists(file) ? LocalFiles.Read<LocalSettings>(file) : empty;
            current = CreateSnapshot(Upgrade(settings));
        }
        catch (Exception error) when (error is ArgumentException or IOException or JsonException or UnauthorizedAccessException)
        {
            current = CreateSnapshot(empty) with { SettingsError = "Could not load the local settings. Review .data/settings.json." };
        }
    }

    public SettingsSnapshot Current => Volatile.Read(ref current);

    public Guid SaveDiscord(Guid? id, string name, string? url)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 60)
            throw new ArgumentException("Enter a destination name of up to 60 characters.");
        name = name.Trim();
        var webhook = DiscordWebhook.Parse(url);
        var destinationId = id ?? Guid.NewGuid();
        Update(settings =>
        {
            var hooks = settings.DiscordWebhooks;
            var existing = hooks.FirstOrDefault(hook => hook.Id == destinationId);
            if (id is not null && existing is null) throw new KeyNotFoundException("Discord destination was not found.");
            if (id is null && webhook is null) throw new ArgumentException("Enter a Discord webhook URL.");
            if (hooks.Any(hook => hook.Id != destinationId &&
                string.Equals(hook.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("A Discord destination already has that name.");
            if (webhook is not null && hooks.Any(hook => hook.Id != destinationId && DiscordWebhook.HasSameId(hook.Url, webhook)))
                throw new ArgumentException("This Discord webhook is already configured.");

            var destination = new DiscordWebhookSettings(destinationId, name, webhook?.GetLeftPart(UriPartial.Path) ?? existing?.Url);
            return settings with { DiscordWebhooks = existing is null ? [..hooks, destination] :
                hooks.Select(hook => hook.Id == destinationId ? destination : hook).ToArray() };
        });
        return destinationId;
    }

    public void DeleteDiscord(Guid id) =>
        Update(settings =>
        {
            if (!settings.DiscordWebhooks.Any(hook => hook.Id == id)) throw new KeyNotFoundException("Discord destination was not found.");
            return settings with
            {
                DiscordWebhooks = settings.DiscordWebhooks.Where(hook => hook.Id != id).ToArray(),
                Filters = settings.Filters with { Rules = settings.Filters.Rules.Select(rule => RemoveDiscord(rule, id)).ToArray() },
            };
        });

    public void SaveTelegram(TelegramCredentials credentials)
    {
        if (credentials.ApiId <= 0 || credentials.ApiHash is null || !Regex.IsMatch(credentials.ApiHash, @"\A[a-fA-F0-9]{32}\z"))
            throw new ArgumentException("Enter a positive API ID and the 32-character Telegram API hash.");

        Update(settings => settings with { Telegram = credentials });
    }

    public void SaveChats(SavedChat[] chats)
    {
        if (chats is null || chats.Any(chat => chat is null || chat.Id >= 0 || string.IsNullOrWhiteSpace(chat.Name)
            || chat.Topics is null || chat.Topics.Any(topic => topic <= 0)))
            throw new ArgumentException("Select valid Telegram chats and topics.");
        if (chats.Select(chat => chat.Id).Distinct().Count() != chats.Length)
            throw new ArgumentException("A chat can appear only once in the selection.");

        Update(settings => settings with { Chats = chats.Select(chat => chat with { Topics = chat.Topics.Distinct().ToArray() }).ToArray() });
    }

    public void SaveRules(RuleSettings rules)
    {
        if (rules.Rules is null || rules.GlobalExclusions is null || InvalidTerms(rules.GlobalExclusions)
            || rules.Rules.Any(rule => rule is null || rule.Id == Guid.Empty || string.IsNullOrWhiteSpace(rule.Name)
                || !Enum.IsDefined(rule.Mode) || rule.Terms is not { Length: > 0 } || rule.Exclude is null
                || InvalidTerms(rule.Terms) || InvalidTerms(rule.Exclude)
                || (rule.Destinations & ~NotificationDestinations.All) != 0
                || rule.DiscordWebhookIds is null
                || rule.Destinations.HasFlag(NotificationDestinations.Discord) != (rule.DiscordWebhookIds.Length > 0)
                || (rule.Enabled && rule.Destinations == NotificationDestinations.None)))
            throw new ArgumentException("Give each rule a name and terms, and choose a destination for each enabled rule.");
        if (rules.Rules.Select(rule => rule.Id).Distinct().Count() != rules.Rules.Length)
            throw new ArgumentException("Rule IDs must be unique.");

        Update(settings =>
        {
            var validIds = settings.DiscordWebhooks.Select(hook => hook.Id).ToHashSet();
            if (rules.Rules.Any(rule => rule.DiscordWebhookIds!.Any(id => !validIds.Contains(id))))
                throw new ArgumentException("Choose Discord destinations that are still configured.");
            return settings with { Filters = rules with { Rules =
                rules.Rules.Select(rule => rule with { DiscordWebhookIds = rule.DiscordWebhookIds!.Distinct().ToArray() }).ToArray() } };
        });
    }

    private static LocalSettings Upgrade(LocalSettings settings)
    {
        var rules = settings.Filters.Rules;
        var hooks = settings.DiscordWebhooks ?? [];
        bool needsOriginal = !string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl) ||
            rules.Any(rule => rule.DiscordWebhookIds is null && rule.Destinations.HasFlag(NotificationDestinations.Discord));
        if (needsOriginal && !hooks.Any(hook => hook.Id == OriginalDiscordId))
            hooks = [..hooks, new(OriginalDiscordId, "Discord", settings.DiscordWebhookUrl)];

        return settings with
        {
            DiscordWebhookUrl = null,
            DiscordWebhooks = hooks,
            Filters = settings.Filters with { Rules = rules.Select(rule => rule with
            {
                DiscordWebhookIds = rule.DiscordWebhookIds ??
                    (rule.Destinations.HasFlag(NotificationDestinations.Discord) ? [OriginalDiscordId] : []),
            }).ToArray() },
        };
    }

    private static FilterRule RemoveDiscord(FilterRule rule, Guid deletedId)
    {
        var ids = rule.DiscordWebhookIds!;
        if (!ids.Contains(deletedId)) return rule;
        var remaining = ids.Where(id => id != deletedId).ToArray();
        var destinations = remaining.Length > 0 ? rule.Destinations : rule.Destinations & ~NotificationDestinations.Discord;
        return rule with { DiscordWebhookIds = remaining, Destinations = destinations,
            Enabled = rule.Enabled && destinations != NotificationDestinations.None };
    }

    private static bool InvalidTerms(string[] terms) => terms.Any(term => string.IsNullOrWhiteSpace(term) || MessageFilter.Normalize(term).Length == 0);

    private void Update(Func<LocalSettings, LocalSettings> change)
    {
        lock (gate)
        {
            var next = CreateSnapshot(change(current.Settings));
            LocalFiles.Write(file, next.Settings);
            Volatile.Write(ref current, next);
        }
    }

    private static SettingsSnapshot CreateSnapshot(LocalSettings settings) => new(settings,
        new MonitoringPlan(settings.Chats.ToDictionary(chat => chat.Id, chat => chat.Topics.ToHashSet()),
            new MessageFilter(settings.Filters.Rules, settings.Filters.GlobalExclusions)));

}

internal static class LocalFiles
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static T Read<T>(string file) => JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json)
        ?? throw new JsonException("Unexpected empty settings file.");

    public static void Write<T>(string file, T value)
    {
        string directory = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(directory);
        string temporaryFile = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            using (var stream = File.Open(temporaryFile, FileMode.CreateNew)) JsonSerializer.Serialize(stream, value, Json);
            File.Move(temporaryFile, file, overwrite: true);
        }
        finally { File.Delete(temporaryFile); }
    }
}
