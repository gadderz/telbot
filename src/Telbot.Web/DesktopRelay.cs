using System.Threading.Channels;
using Telbot.Core;

namespace Telbot.Web;

internal sealed record DesktopRelayReply(Guid Stream, long Sequence, DesktopAlert? Alert);
internal sealed record DesktopRelayCursor(Guid Stream, long Sequence);

internal sealed class DesktopRelay(TimeProvider clock) : BackgroundService, INotificationSink
{
    private const int MaxAlerts = 24;
    private const int MaxImageBytes = 24 * 1024 * 1024;
    private static readonly TimeSpan Retention = TimeSpan.FromMinutes(10);
    private readonly Guid stream = Guid.NewGuid();
    private readonly object gate = new();
    private readonly Queue<(long Sequence, DateTimeOffset ReceivedAt, DesktopAlert Alert)> alerts = [];
    private readonly Channel<Offer> queue = Channel.CreateBounded<Offer>(new BoundedChannelOptions(50) { SingleReader = true });
    private long latest;
    private int imageBytes;

    public void Publish(Offer offer)
    {
        if (!queue.Writer.TryWrite(offer))
            throw new InvalidOperationException("The desktop relay queue is full.");
    }

    public DesktopRelayReply Read(Guid? clientStream, long? after)
    {
        lock (gate)
        {
            Prune();
            long sequence = stream == clientStream ? Math.Clamp(after ?? 0, 0, latest) : 0;
            foreach (var item in alerts)
                if (item.Sequence > sequence) return new(stream, item.Sequence, item.Alert);
            return new(stream, latest, null);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var offer in queue.Reader.ReadAllAsync(stoppingToken))
        {
            var alert = await DesktopAlert.LoadAsync(offer, stoppingToken);
            lock (gate)
            {
                Prune();
                alerts.Enqueue((++latest, clock.GetUtcNow(), alert));
                imageBytes += alert.Image?.Length ?? 0;
                while (alerts.Count > MaxAlerts || imageBytes > MaxImageBytes) RemoveOldest();
            }
        }
    }

    private void Prune()
    {
        var cutoff = clock.GetUtcNow() - Retention;
        while (alerts.TryPeek(out var item) && item.ReceivedAt < cutoff) RemoveOldest();
    }

    private void RemoveOldest() => imageBytes -= alerts.Dequeue().Alert.Image?.Length ?? 0;
}
