using System.Globalization;
using System.Net.Sockets;
using TL;
using WTelegram;

using Telbot.Core;

namespace Telbot.Telegram;

public enum ConnectionStatus { Connecting, Monitoring, Reconnecting }

public sealed record LoginPrompt(string Title, string Instructions, bool MaskInput = true, string ConfirmButtonText = "Continue");
public sealed record TelegramCredentials(int ApiId, string ApiHash);
public sealed record MonitoringPlan(IReadOnlyDictionary<long, HashSet<int>> Chats, MessageFilter Filter);

public sealed class TelegramMonitor(string rootDirectory, Func<LoginPrompt, CancellationToken, string> prompt)
{
    private const long ChannelIdOffset = 1_000_000_000_000L;
    private readonly string dataDirectory = AppPaths.GetDataDirectory(rootDirectory);

    public Task<Dictionary<long, string>> ListAsync(AppConfiguration config, CancellationToken cancellationToken) =>
        ListAsync(new TelegramCredentials(config.ApiId, config.ApiHash), cancellationToken);

    public async Task<Dictionary<long, string>> ListAsync(TelegramCredentials credentials, CancellationToken cancellationToken)
    {
        using var sessionLock = AcquireSessionLock();
        await using var client = new Client(CreateLoginProvider(credentials, cancellationToken));
        await client.LoginUserIfNeeded().WaitAsync(cancellationToken);
        var groups = await LoadChatsAsync(client, cancellationToken);
        return groups.ToDictionary(item => item.Key, item => item.Value.Title);
    }

    public Task<(long Id, string Name, Dictionary<int, string> Topics)> ListTopicsAsync(
        AppConfiguration config, string query, CancellationToken cancellationToken) =>
        ListTopicsAsync(new(config.ApiId, config.ApiHash), config.Aliases, query, cancellationToken);

    public async Task<(long Id, string Name, Dictionary<int, string> Topics)> ListTopicsAsync(
        TelegramCredentials credentials, IReadOnlyDictionary<string, long> aliases, string query, CancellationToken cancellationToken)
    {
        using var sessionLock = AcquireSessionLock();
        await using var client = new Client(CreateLoginProvider(credentials, cancellationToken));
        await client.LoginUserIfNeeded().WaitAsync(cancellationToken);
        var groups = await LoadChatsAsync(client, cancellationToken);
        var username = query.Trim().TrimStart('@');
        var title = MessageFilter.Normalize(query);
        bool byId = long.TryParse(query, NumberStyles.Integer, CultureInfo.InvariantCulture, out long chatId)
            || (!query.TrimStart().StartsWith('@') && aliases.TryGetValue(query.Trim(), out chatId));
        var matches = groups.Where(group => byId ? group.Key == chatId :
            (group.Value is TL.Channel channel && string.Equals(channel.username, username, StringComparison.OrdinalIgnoreCase))
            || MessageFilter.Normalize(group.Value.Title) == title).ToArray();

        if (matches.Length == 0) throw new ArgumentException("Chat not found in the Telegram account. Run start.cmd --list-chats to find it.");
        if (matches.Length > 1) throw new ArgumentException("More than one chat has that name. Use the negative ID from start.cmd --list-chats.");
        var (id, group) = matches[0];
        if (!TelegramTopics.IsForum(group)) throw new ArgumentException($"{group.Title} has no forum topics.");

        return (id, group.Title, await TelegramTopics.ListAsync(client, (TL.Channel)group, cancellationToken));
    }

    public Task RunAsync(AppConfiguration config, IProgress<ConnectionStatus> status,
        IProgress<Offer> offers, CancellationToken cancellationToken)
    {
        var topics = config.Topics;
        var plan = new MonitoringPlan(config.Ids.ToDictionary(id => id, id => topics.GetValueOrDefault(id) ?? []), config.Filter);
        return RunAsync(new(config.ApiId, config.ApiHash), () => plan, status, offers, _ => { }, cancellationToken);
    }

    public async Task RunAsync(TelegramCredentials credentials, Func<MonitoringPlan?> readPlan, IProgress<ConnectionStatus> status,
        IProgress<Offer> offers, Action<TelegramCatalog?> catalogChanged, CancellationToken cancellationToken)
    {
        var login = CreateLoginProvider(credentials, cancellationToken);
        using var sessionLock = AcquireSessionLock();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            status.Report(ConnectionStatus.Connecting);
            try
            {
                await using var client = new Client(login);
                var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                client.OnOther += update =>
                {
                    if (update is ReactorError error)
                        disconnected.TrySetException(new IOException("The connection was interrupted.", error.Exception));
                    return Task.CompletedTask;
                };

                await client.LoginUserIfNeeded().WaitAsync(cancellationToken);
                var chats = await LoadChatsAsync(client, cancellationToken);
                var catalog = new TelegramCatalog(chats, token => LoadChatsAsync(client, token),
                    (channel, token) => TelegramTopics.ListAsync(client, channel, token));
                SubscribeToMessages(client, catalog, readPlan, offers, cancellationToken);
                try
                {
                    catalogChanged(catalog);
                    status.Report(ConnectionStatus.Monitoring);
                    await disconnected.Task.WaitAsync(cancellationToken);
                }
                finally { catalogChanged(null); }
            }
            catch (Exception error) when (error is IOException or SocketException or TimeoutException)
            {
                status.Report(ConnectionStatus.Reconnecting);
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            }
        }
    }

    private Func<string, string?> CreateLoginProvider(TelegramCredentials config, CancellationToken cancellationToken)
    {
        Helpers.Log = (_, _) => { };
        string apiId = config.ApiId.ToString(CultureInfo.InvariantCulture);
        string apiHash = config.ApiHash;
        string? phone = null;
        return key => key switch
        {
            "api_id" => apiId,
            "api_hash" => apiHash,
            "session_pathname" => Path.Combine(dataDirectory, "telegram-dotnet.session"),
            "user_id" => "-1", // Reuse the account from the local session.
            "phone_number" => phone ??= prompt(new("Telegram account", "Enter your phone number with its country code, such as +55.", false), cancellationToken).Trim(),
            "verification_code" => prompt(new("Telegram code", "Enter or paste the code you received in Telegram."), cancellationToken).Trim(),
            "password" => prompt(new("Two-step verification", "Enter your Telegram password."), cancellationToken),
            "email" => prompt(new("Telegram", "Enter the email address requested by Telegram.", false), cancellationToken).Trim(),
            "email_verification_code" => prompt(new("Email verification code", "Enter or paste the code you received by email."), cancellationToken).Trim(),
            "first_name" => throw new ArgumentException("Use the phone number of an existing Telegram account."),
            _ => null,
        };
    }

    private FileStream AcquireSessionLock()
    {
        Directory.CreateDirectory(dataDirectory);
        try
        {
            return new FileStream(Path.Combine(dataDirectory, "monitor.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException error)
        {
            throw new IOException("Another instance owns the Telegram session. Stop it before starting this one.", error);
        }
    }

    private static async Task<Dictionary<long, ChatBase>> LoadChatsAsync(Client client, CancellationToken cancellationToken)
    {
        var dialogs = await client.Messages_GetAllDialogs().WaitAsync(cancellationToken);
        return dialogs.Dialogs.OfType<Dialog>()
            .Where(dialog => Id(dialog.peer) != 0)
            .Select(dialog => (Id: Id(dialog.peer), Chat: dialogs.chats.GetValueOrDefault(dialog.peer.ID)))
            .Where(item => item.Chat is Chat or TL.Channel)
            .DistinctBy(item => item.Id)
            .ToDictionary(item => item.Id, item => item.Chat!);
    }

    private static void SubscribeToMessages(Client client, TelegramCatalog catalog, Func<MonitoringPlan?> readPlan,
        IProgress<Offer> offers, CancellationToken cancellationToken)
    {
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()).UtcDateTime;
        client.OnUpdates += updates =>
        {
            if (updates is UpdateShortChatMessage shortMessage)
            {
                if (!shortMessage.flags.HasFlag(UpdateShortChatMessage.Flags.out_))
                    CheckMessage(-shortMessage.chat_id, shortMessage.id, shortMessage.date, shortMessage.message);
                return Task.CompletedTask;
            }

            foreach (var update in updates.UpdateList)
            {
                if (update is UpdateNewMessage { message: TL.Message message }
                    && !message.flags.HasFlag(TL.Message.Flags.out_))
                {
                    bool isProtected = message.flags.HasFlag(TL.Message.Flags.noforwards)
                        || TelegramMedia.IsProtected(updates.UserOrChat(message.peer_id));
                    CheckMessage(Id(message.peer_id), message.id, message.date, message.message, message.media, isProtected, message.reply_to);
                }
            }
            return Task.CompletedTask;
        };

        void CheckMessage(long id, int messageId, DateTime date, string? text, MessageMedia? media = null, bool isProtected = false,
            MessageReplyHeaderBase? reply = null)
        {
            if (cancellationToken.IsCancellationRequested || date < start || string.IsNullOrWhiteSpace(text)) return;
            var plan = readPlan();
            if (plan is null || !plan.Chats.TryGetValue(id, out var allowedTopics) || !catalog.TryGet(id, out var group) || group is null) return;
            int topic = TelegramTopics.Identify(reply);
            if (allowedTopics.Count > 0 && (!TelegramTopics.IsForum(group) || !allowedTopics.Contains(topic))) return;
            var matches = plan.Filter.Evaluate(text).ToArray();
            if (matches.Length == 0) return;

            string? link = group is TL.Channel channel ? Link(channel, messageId, topic) : null;
            isProtected |= TelegramMedia.IsProtected(group);
            var downloadImage = isProtected ? null : TelegramMedia.CreateImageLoader(client, media,
                token => RefreshMessageAsync(client, group, messageId, token));
            offers.Report(new Offer(DateTime.Now, string.Join(" · ", matches.Select(match => match.Name).Distinct()), group.Title,
                text, link, downloadImage, isProtected, $"{id}/{messageId}", matches));
        }
    }

    private static async Task<TL.Message?> RefreshMessageAsync(Client client, ChatBase group, int messageId, CancellationToken cancellationToken)
    {
        InputMessage[] ids = [new InputMessageID { id = messageId }];
        var request = group is TL.Channel channel
            ? client.Channels_GetMessages(new InputChannel(channel.id, channel.access_hash), ids)
            : client.Messages_GetMessages(ids);
        var result = await request.WaitAsync(cancellationToken);
        var message = result.Messages.OfType<TL.Message>().FirstOrDefault(item => item.id == messageId);
        return message is not null && !TelegramMedia.IsProtected(result.UserOrChat(message.peer_id)) ? message : null;
    }

    private static long Id(Peer peer) => peer switch
    {
        PeerChannel channel => -ChannelIdOffset - channel.channel_id,
        PeerChat group => -group.chat_id,
        _ => 0,
    };

    private static string Link(TL.Channel channel, int message, int topic)
    {
        string chat = string.IsNullOrEmpty(channel.username) ? $"c/{channel.id}" : channel.username;
        string path = TelegramTopics.IsForum(channel) && topic > 1 ? $"{topic}/{message}" : $"{message}";
        return $"https://t.me/{chat}/{path}";
    }
}
