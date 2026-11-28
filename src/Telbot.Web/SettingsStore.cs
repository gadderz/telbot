using System.Text.Json;
using System.Text.RegularExpressions;
using Telbot.Core;
using Telbot.Telegram;

namespace Telbot.Web;

internal sealed record SavedChat(long Id, string Name, int[] Topics);
internal sealed record RuleSettings(FilterRule[] Rules, string[] GlobalExclusions);
internal sealed record LocalSettings(TelegramCredentials? Telegram, SavedChat[] Chats, RuleSettings Filters, string? DiscordWebhookUrl = null);
internal sealed record SettingsSnapshot(LocalSettings Settings, MonitoringPlan Plan, string? SettingsError = null);

internal sealed class SettingsStore
{
    private readonly object gate = new();
    private readonly string file;
    private SettingsSnapshot current;

    public SettingsStore(string rootDirectory)
    {
        file = Path.Combine(AppPaths.GetDataDirectory(rootDirectory), "settings.json");
        var empty = new LocalSettings(null, [], new([], []));
        try
        {
            var settings = File.Exists(file) ? LocalFiles.Read<LocalSettings>(file) : empty;
            current = CreateSnapshot(settings);
        }
        catch (Exception error) when (error is ArgumentException or IOException or JsonException or UnauthorizedAccessException)
        {
            current = CreateSnapshot(empty) with { SettingsError = "Could not load the local settings. Review .data/settings.json." };
        }
    }

    public SettingsSnapshot Current => Volatile.Read(ref current);

    public void SaveDiscord(Uri? webhook) =>
        Update(settings => settings with { DiscordWebhookUrl = webhook?.GetLeftPart(UriPartial.Path) });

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
                || (rule.Enabled && rule.Destinations == NotificationDestinations.None)))
            throw new ArgumentException("Give each rule a name and terms, and choose a destination for each enabled rule.");
        if (rules.Rules.Select(rule => rule.Id).Distinct().Count() != rules.Rules.Length)
            throw new ArgumentException("Rule IDs must be unique.");

        Update(settings => settings with { Filters = rules });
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
