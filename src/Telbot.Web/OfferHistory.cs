using Telbot.Core;

namespace Telbot.Web;

internal sealed record HistoryItem(string Id, DateTimeOffset ReceivedAt, string Source, string Message, string? Link,
    FilterMatch[] Matches, string[]? DiscordNames = null);

internal sealed class OfferHistory
{
    private readonly object gate = new();
    private readonly string file;
    private readonly TimeProvider clock;
    private readonly List<HistoryItem> items;

    public OfferHistory(string rootDirectory, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        file = Path.Combine(AppPaths.GetDataDirectory(rootDirectory), "history.json");
        items = File.Exists(file) ? LocalFiles.Read<List<HistoryItem>>(file) : [];
        Prune();
    }

    public HistoryItem[] List()
    {
        lock (gate)
        {
            Prune();
            return items.OrderByDescending(item => item.ReceivedAt).ToArray();
        }
    }

    public int Count { get { lock (gate) return items.Count(item => item.ReceivedAt >= Cutoff); } }
    private DateTimeOffset Cutoff => clock.GetUtcNow().AddHours(-24);

    public bool Add(Offer offer, string[] discordNames)
    {
        lock (gate)
        {
            var cutoff = Cutoff;
            items.RemoveAll(item => item.ReceivedAt < cutoff);
            string id = offer.EventKey ?? Guid.NewGuid().ToString("N");
            if (items.Any(item => item.Id == id)) return false;

            items.Add(new(id, new DateTimeOffset(offer.ReceivedAt), offer.Source,
                offer.IsProtected ? "View the protected post in Telegram." : offer.Message, offer.Link, offer.Matches ?? [], discordNames));
            LocalFiles.Write(file, items);
            return true;
        }
    }

    public void Prune()
    {
        lock (gate)
        {
            var cutoff = Cutoff;
            if (items.RemoveAll(item => item.ReceivedAt < cutoff) > 0) LocalFiles.Write(file, items);
        }
    }
}
