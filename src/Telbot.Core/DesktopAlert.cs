namespace Telbot.Core;

public sealed record DesktopAlert(string Title, string Source, string Message, string? Link, byte[]? Image = null)
{
    public static DesktopAlert FromOffer(Offer offer) => new(offer.FilterName, offer.Source, offer.Message, offer.Link);

    public static async Task<DesktopAlert> LoadAsync(Offer offer, CancellationToken cancellationToken)
    {
        var alert = FromOffer(offer);
        if (offer.IsProtected || offer.DownloadImageAsync is not { } loadImage) return alert;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            var image = await loadImage(timeout.Token).WaitAsync(timeout.Token);
            return image?.Bytes is { Length: > 0 and <= 8 * 1024 * 1024 } bytes ? alert with { Image = bytes } : alert;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception) { return alert; }
    }

    public static DesktopAlert Preview { get; } = new("OLED TV", "Telbot · Test alert",
        "A 55-inch OLED TV is on sale. New Telegram offers will appear here when they match your filters.", null);
}
