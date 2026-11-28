using TL;

namespace Telbot.Telegram;

public sealed record TelegramChat(long Id, string Name, string? Username, bool IsForum);

public sealed class TelegramCatalog
{
    private readonly Func<CancellationToken, Task<Dictionary<long, ChatBase>>> refresh;
    private readonly Func<TL.Channel, CancellationToken, Task<Dictionary<int, string>>> topics;
    private Dictionary<long, ChatBase> chats;

    internal TelegramCatalog(Dictionary<long, ChatBase> chats,
        Func<CancellationToken, Task<Dictionary<long, ChatBase>>> refresh,
        Func<TL.Channel, CancellationToken, Task<Dictionary<int, string>>> topics)
    {
        this.chats = chats;
        this.refresh = refresh;
        this.topics = topics;
    }

    internal bool TryGet(long id, out ChatBase? chat) => Volatile.Read(ref chats).TryGetValue(id, out chat);

    public TelegramChat[] Chats => Volatile.Read(ref chats).Select(entry => new TelegramChat(entry.Key,
        entry.Value.Title, (entry.Value as TL.Channel)?.username, TelegramTopics.IsForum(entry.Value))).ToArray();

    public async Task<TelegramChat[]> RefreshAsync(CancellationToken cancellationToken)
    {
        var updated = await refresh(cancellationToken);
        Volatile.Write(ref chats, updated);
        return Chats;
    }

    public Task<Dictionary<int, string>> ListTopicsAsync(long chatId, CancellationToken cancellationToken)
    {
        if (!TryGet(chatId, out var chat) || chat is not TL.Channel channel || !TelegramTopics.IsForum(channel))
            throw new ArgumentException("Select a Telegram group that has forum topics.");

        return topics(channel, cancellationToken);
    }
}
