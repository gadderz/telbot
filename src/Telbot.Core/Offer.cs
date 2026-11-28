namespace Telbot.Core;

public sealed record Offer(DateTime ReceivedAt, string FilterName, string Source, string Message, string? Link,
    Func<CancellationToken, Task<OfferImage?>>? DownloadImageAsync = null, bool IsProtected = false,
    string? EventKey = null, FilterMatch[]? Matches = null);

public sealed record OfferImage(byte[] Bytes, string Name, string ContentType);

public interface INotificationSink
{
    /// <summary>Accepts a matching offer without blocking its source. Network sinks can queue the offer for delivery.</summary>
    void Publish(Offer offer);
}
