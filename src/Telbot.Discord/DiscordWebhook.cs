using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Channels;

using Telbot.Core;

namespace Telbot.Discord;

public static class DiscordWebhook
{
    private static string GetPath(string rootDirectory) => Path.Combine(AppPaths.GetDataDirectory(rootDirectory), "discord-webhook.txt");

    public static Uri? Read(string rootDirectory)
    {
        try
        {
            return Parse(File.ReadAllText(GetPath(rootDirectory)));
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public static void Save(string rootDirectory, string text)
    {
        Uri? webhook = Parse(text);
        string file = GetPath(rootDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string tempFile = Path.Combine(Path.GetDirectoryName(file)!, Path.GetRandomFileName());
        try
        {
            using (var stream = File.Open(tempFile, FileMode.CreateNew))
            using (var writer = new StreamWriter(stream))
                writer.Write(webhook?.GetLeftPart(UriPartial.Path) ?? "");
            File.Move(tempFile, file, overwrite: true);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    private static Uri? Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.Host != "discord.com" || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || !Regex.IsMatch(uri.AbsolutePath, @"\A/api/(?:v[0-9]+/)?webhooks/[0-9]+/[A-Za-z0-9_-]+\z"))
            throw new FormatException("Paste the full URL from Discord using Copy Webhook URL.");

        return new UriBuilder(uri) { Query = "wait=true" }.Uri;
    }
}

public sealed class DiscordNotificationSink(Uri webhook, IProgress<string> status, HttpClient? client = null, TimeSpan? downloadTimeout = null)
    : INotificationSink
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Channel<Offer> queue = Channel.CreateBounded<Offer>(new BoundedChannelOptions(50) { SingleReader = true });
    private readonly SemaphoreSlim downloads = new(3, 3);
    private volatile bool disabled;

    public void Publish(Offer offer)
    {
        if (!disabled && !queue.Writer.TryWrite(offer)) status.Report("Queue is full. Alert skipped.");
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var offer in queue.Reader.ReadAllAsync(cancellationToken))
            {
                if (!await SendAsync(offer, cancellationToken)) break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally
        {
            disabled = true;
            queue.Writer.TryComplete();
        }
    }

    private async Task<bool> SendAsync(Offer offer, CancellationToken cancellationToken)
    {
        var (image, missingImageReason) = await GetImageAsync(offer, cancellationToken);
        const int maxAttempts = 3;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            TimeSpan delay;
            try
            {
                using var body = CreateRequestContent(offer, image);
                using var reply = await (client ?? Http).PostAsync(webhook, body, cancellationToken);
                if (reply.IsSuccessStatusCode)
                {
                    string detail = image is not null ? "with image" :
                        missingImageReason is null ? "" : $"without image ({missingImageReason})";
                    status.Report($"Last alert sent{detail}at {DateTime.Now:HH:mm:ss}");
                    return true;
                }

                if (image is not null && reply.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnsupportedMediaType)
                {
                    missingImageReason = $"Discord rejected the attachment with HTTP {(int)reply.StatusCode}";
                    image = null;
                    attempt--;
                    continue;
                }

                if (reply.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                {
                    status.Report("Webhook unavailable. Check the URL.");
                    return false;
                }

                if (reply.StatusCode != HttpStatusCode.TooManyRequests)
                {
                    status.Report($"Discord rejected the alert with HTTP ({(int)reply.StatusCode})");
                    return true;
                }

                delay = await ReadRetryDelayAsync(reply, cancellationToken);
            }
            catch (Exception error) when (error is HttpRequestException or IOException
                || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                status.Report("Could not connect to Discord");
                return true;
            }

            status.Report("Waiting for the Discord rate limit");
            await Task.Delay(delay, cancellationToken);
        }

        status.Report("Discord rate limit reached. Alert skipped.");
        return true;
    }

    private async Task<(OfferImage? Imagem, string? Match)> GetImageAsync(Offer offer, CancellationToken cancellationToken)
    {
        if (offer.IsProtected) return (null, "protected Telegram post");
        if (offer.DownloadImageAsync is not { } download) return (null, "the post has no available image");
        if (!downloads.Wait(0, cancellationToken)) return (null, "Telegram downloads are still pending");

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(downloadTimeout ?? TimeSpan.FromSeconds(16));
        var downloadTask = TryDownloadAsync(download, limit.Token);
        try
        {
            return await downloadTask.WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "image download timed out");
        }
    }

    private async Task<(OfferImage?, string?)> TryDownloadAsync(Func<CancellationToken, Task<OfferImage?>> download,
        CancellationToken cancellationToken)
    {
        try
        {
            var image = await download(cancellationToken);
            return image is null ? (null, "image unavailable from Telegram") : (image, null);
        }
        catch (OperationCanceledException) { return (null, "image download timed out"); }
        catch (Exception) { return (null, "Telegram image download failed"); }
        finally { downloads.Release(); }
    }

    private static HttpContent CreateRequestContent(Offer offer, OfferImage? image)
    {
        var payload = new
        {
            allowed_mentions = new { parse = Array.Empty<string>() },
            attachments = image is null ? null : new[] { new { id = 0, filename = image.Name } },
            embeds = new[]
            {
                new
                {
                    title = Truncate(offer.FilterName, 120),
                    description = offer.IsProtected ? "View the original post in Telegram." : Truncate(offer.Message, 650),
                    footer = new { text = Truncate(offer.Source, 160) },
                    timestamp = offer.ReceivedAt.ToUniversalTime(),
                    url = offer.Link,
                    image = image is null ? null : new { url = $"attachment://{image.Name}" },
                    color = 0x006766,
                },
            },
        };

        var json = JsonContent.Create(payload, options: JsonOptions);
        if (image is null) return json;

        var file = new ByteArrayContent(image.Bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(image.ContentType);
        var body = new MultipartFormDataContent();
        body.Add(json, "payload_json");
        body.Add(file, "files[0]", image.Name);
        return body;
    }

    private static async Task<TimeSpan> ReadRetryDelayAsync(HttpResponseMessage reply, CancellationToken cancellationToken)
    {
        if (reply.Headers.TryGetValues("Retry-After", out var values)
            && double.TryParse(values.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            && double.IsFinite(seconds) && seconds >= 0)
            return RetryDelay(seconds);

        if (reply.Headers.RetryAfter?.Date is DateTimeOffset date)
            return RetryDelay(Math.Max(0, (date - DateTimeOffset.UtcNow).TotalSeconds));

        try
        {
            using var json = await JsonDocument.ParseAsync(await reply.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("retry_after", out var value)
                && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out seconds) && double.IsFinite(seconds) && seconds >= 0)
                return RetryDelay(seconds);
        }
        catch (JsonException) { }
        return TimeSpan.FromSeconds(5);
    }

    private static TimeSpan RetryDelay(double seconds) => TimeSpan.FromSeconds(Math.Clamp(seconds, 0.25, 86_400));

    private static string Truncate(string text, int limit)
    {
        text = text.Trim();
        if (text.Length <= limit) return text;
        int end = limit - 1;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end] + "…";
    }
}
