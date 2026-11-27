using TL;
using WTelegram;

using Telbot.Core;

namespace Telbot.Telegram;

internal static class TelegramTopics
{
    public static bool IsForum(ChatBase chat) => chat is TL.Channel channel && channel.flags.HasFlag(TL.Channel.Flags.forum);

    public static int Identify(MessageReplyHeaderBase? reply)
    {
        if (reply is not MessageReplyHeader header || !header.flags.HasFlag(MessageReplyHeader.Flags.forum_topic))
            return 1; // Telegram omits the forum flag on messages in the General topic.

        return header.reply_to_top_id > 0 ? header.reply_to_top_id : header.reply_to_msg_id;
    }

    public static async Task<Dictionary<int, string>> ListAsync(Client client, TL.Channel channel, CancellationToken cancellationToken)
    {
        var peer = new InputPeerChannel(channel.id, channel.access_hash);
        var topics = new Dictionary<int, string>();
        var offset = (Date: default(DateTime), Message: 0, Topic: 0);
        var seenOffsets = new HashSet<(DateTime, int, int)>();
        while (seenOffsets.Add(offset))
        {
            var page = await client.Messages_GetForumTopics(peer, offset.Date, offset.Message, offset.Topic, limit: 100)
                .WaitAsync(cancellationToken);
            var pageTopics = page.topics.OfType<ForumTopic>().ToArray();
            foreach (var topic in pageTopics) topics[topic.id] = topic.title;
            if (pageTopics.Length == 0 || topics.Count >= page.count) return topics;

            var last = pageTopics[^1];
            var date = page.flags.HasFlag(Messages_ForumTopics.Flags.order_by_create_date)
                ? last.date : page.messages.FirstOrDefault(message => message.ID == last.top_message)?.Date ?? default;
            offset = (date, last.top_message, last.id);
        }
        throw new InvalidOperationException("Telegram returned a repeated page of topics. Try listing them again.");
    }
}
