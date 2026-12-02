namespace Telbot.Core;

public sealed record DesktopAlert(string Title, string Source, string Message, string? Link, byte[]? Image = null)
{
    public static DesktopAlert FromOffer(Offer offer) => new(offer.FilterName, offer.Source, offer.Message, offer.Link);

    public static DesktopAlert Preview { get; } = new("OLED TV", "Telbot · Test alert",
        "A 55-inch OLED TV is on sale. New Telegram offers will appear here when they match your filters.", null);
}
