using TL;
using WTelegram;

using Telbot.Core;

namespace Telbot.Telegram;

internal static class TelegramMedia
{
    private const int MaxImageBytes = 8 * 1024 * 1024;

    public static bool IsProtected(IPeerInfo? chat) => chat switch
    {
        TL.Channel channel => channel.flags.HasFlag(TL.Channel.Flags.noforwards),
        Chat group => group.flags.HasFlag(Chat.Flags.noforwards),
        _ => false,
    };

    public static Func<CancellationToken, Task<OfferImage?>>? CreateImageLoader(Client client, MessageMedia? media,
        Func<CancellationToken, Task<TL.Message?>>? refreshMessage = null)
    {
        var download = CreateMediaLoader(client, media);
        bool pendingPreview = media is MessageMediaWebPage { webpage: WebPagePending };
        if (refreshMessage is null || (download is null && !pendingPreview)) return download;

        return async cancellationToken =>
        {
            if (download is not null)
            {
                try
                {
                    var image = await download(cancellationToken);
                    if (image is not null) return image;
                }
                catch (RpcException error) when (error.Message.StartsWith("FILE_REFERENCE_", StringComparison.Ordinal)
                    || error.Message == "FILEREF_UPGRADE_NEEDED") { }
            }
            else if (pendingPreview)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }

            var message = await refreshMessage(cancellationToken);
            if (message is null || message.flags.HasFlag(TL.Message.Flags.noforwards)) return null;
            var downloadUpdated = CreateMediaLoader(client, message.media);
            return downloadUpdated is null ? null : await downloadUpdated(cancellationToken);
        };
    }

    private static Func<CancellationToken, Task<OfferImage?>>? CreateMediaLoader(Client client, MessageMedia? media)
    {
        if (media is MessageMediaDocument { document: Document doc, ttl_seconds: 0 }
            && doc.size is > 0 and <= MaxImageBytes && doc.mime_type is "image/jpeg" or "image/png" or "image/webp" or "image/gif")
            return cancellationToken => DownloadAsync((output, progress) => client.DownloadFileAsync(doc, output, progress: progress), cancellationToken);

        Photo? photo = media switch
        {
            MessageMediaPhoto { photo: Photo image, ttl_seconds: 0 } => image,
            MessageMediaWebPage { webpage: WebPage { photo: Photo image } } => image,
            _ => null,
        };

        var size = photo?.sizes?.Where(t => t is PhotoSize or PhotoSizeProgressive or PhotoCachedSize
                && t.FileSize is > 0 and <= MaxImageBytes)
            .MaxBy(t => (long)t.Width * t.Height);
        if (photo is null || size is null) return null;
        if (size is PhotoCachedSize cache)
            return cancellationToken =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(Identify(cache.bytes));
            };

        return cancellationToken => DownloadAsync((output, progress) => client.DownloadFileAsync(photo, output, size, progress), cancellationToken);
    }

    private static async Task<OfferImage?> DownloadAsync(Func<Stream, Client.ProgressCallback, Task> download, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var output = new MemoryStream();
        await download(output, (received, _) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (received > MaxImageBytes) throw new IOException("The image exceeds the size limit.");
        });
        cancellationToken.ThrowIfCancellationRequested();
        return output.Length <= MaxImageBytes ? Identify(output.ToArray()) : null;
    }

    private static OfferImage? Identify(byte[] bytes) => bytes switch
    {
        [0xFF, 0xD8, 0xFF, ..] => new(bytes, "offer.jpg", "image/jpeg"),
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => new(bytes, "offer.png", "image/png"),
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => new(bytes, "offer.webp", "image/webp"),
        [0x47, 0x49, 0x46, 0x38, 0x37 or 0x39, 0x61, ..] => new(bytes, "offer.gif", "image/gif"),
        _ => null,
    };
}
