using System.Threading.Channels;
using Telbot.Core;
using Telbot.Discord;
using Telbot.Telegram;

namespace Telbot.Web;

internal sealed record LoginChallenge(Guid Id, string Title, string Instructions, bool MaskInput);
internal sealed record DashboardState(string Status, bool Connected, bool Monitoring, LoginChallenge? Login,
    string? Error, IReadOnlyDictionary<Guid, string> DiscordStatuses, string? DeliveryError, bool WindowsAvailable, int HistoryCount,
    bool DesktopRelayEnabled);

internal sealed record DesktopDelivery(INotificationSink? Sink, bool IsRelay = false);

internal sealed class DashboardRuntime : BackgroundService
{
    private readonly SettingsStore settings;
    private readonly OfferHistory history;
    private readonly INotificationSink? desktop;
    private readonly bool desktopRelayEnabled;
    private readonly ILogger<DashboardRuntime> logger;
    private readonly object gate = new();
    private readonly Channel<Offer> inbox = Channel.CreateBounded<Offer>(512);
    private readonly SemaphoreSlim imageDownloads = new(3);
    private readonly Dictionary<Guid, DiscordWorker> discord = [];
    private readonly TelegramMonitor telegram;
    private TelegramCatalog? catalog;
    private bool monitoring;
    private string status = "idle";
    private string? error;
    private string? deliveryError;
    private CancellationTokenSource? connectionStop;
    private Task? connection;
    private (LoginChallenge Challenge, TaskCompletionSource<string> Answer)? pendingLogin;
    private bool stopping;

    public DashboardRuntime(RepositoryLocation location, SettingsStore settings, OfferHistory history, DesktopDelivery desktop,
        ILogger<DashboardRuntime> logger)
    {
        this.settings = settings;
        this.history = history;
        this.desktop = desktop.Sink;
        desktopRelayEnabled = desktop.IsRelay;
        this.logger = logger;
        telegram = new TelegramMonitor(location.Path, RequestLogin);
        ConfigureDiscord();
    }

    public DashboardState State
    {
        get { lock (gate) return new(status, catalog is not null, monitoring && catalog is not null,
            pendingLogin?.Challenge, error, settings.Current.Settings.DiscordWebhooks.ToDictionary(hook => hook.Id,
                hook => discord.TryGetValue(hook.Id, out var worker) ? worker.Status :
                    string.IsNullOrWhiteSpace(hook.Url) ? "Webhook URL required" : "Check the saved webhook"),
            deliveryError, desktop is not null, history.Count, desktopRelayEnabled); }
    }

    public TelegramCatalog GetCatalog()
    {
        lock (gate) return catalog ?? throw new InvalidOperationException("Connect Telegram in Setup before loading chats and topics.");
    }

    public TelegramChat[] Chats { get { lock (gate) return catalog?.Chats ?? []; } }

    public void Connect(bool startMonitoring)
    {
        lock (gate)
        {
            var current = settings.Current;
            var credentials = current.Settings.Telegram ?? throw new InvalidOperationException("Save your Telegram API credentials in Setup first.");
            if (startMonitoring && (current.Plan.Chats.Count == 0 || !current.Settings.Filters.Rules.Any(rule => rule.Enabled)))
                throw new InvalidOperationException("Select at least one chat and enable a filter before starting.");

            monitoring |= startMonitoring;
            error = null;
            if (connection is { IsCompleted: false }) return;

            connectionStop?.Dispose();
            var cancellation = connectionStop = new CancellationTokenSource();
            status = "connecting";
            connection = Task.Run(() => RunTelegramAsync(credentials, cancellation.Token));
        }
    }

    public void StopMonitoring() { lock (gate) monitoring = false; }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Task? active;
        lock (gate)
        {
            active = connection;
            monitoring = false;
            connectionStop?.Cancel();
        }
        if (active is not null) await active.WaitAsync(cancellationToken);
    }

    public void SaveTelegram(TelegramCredentials credentials)
    {
        lock (gate)
        {
            if (connection is { IsCompleted: false }) throw new InvalidOperationException("Disconnect Telegram before changing credentials.");
            settings.SaveTelegram(credentials);
        }
    }

    public void AnswerLogin(Guid id, string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512) throw new ArgumentException("Enter a value for the Telegram prompt.");
        lock (gate)
        {
            if (pendingLogin is not { } pending || pending.Challenge.Id != id || !pending.Answer.TrySetResult(value))
                throw new InvalidOperationException("The login prompt has expired. Check the current prompt in Setup.");
        }
    }

    public Guid SaveDiscord(Guid? id, string name, string? url)
    {
        lock (gate)
        {
            if (stopping) throw new InvalidOperationException("Telbot is shutting down.");
            Guid savedId = settings.SaveDiscord(id, name, url);
            ConfigureDiscord();
            return savedId;
        }
    }

    public void DeleteDiscord(Guid id)
    {
        lock (gate)
        {
            if (stopping) throw new InvalidOperationException("Telbot is shutting down.");
            settings.DeleteDiscord(id);
            ConfigureDiscord();
        }
    }

    public void TestDesktop()
    {
        if (desktop is null) throw new InvalidOperationException("Desktop alerts require the Windows build or the desktop relay.");
        var example = DesktopAlert.Preview;
        desktop.Publish(new(DateTime.Now, example.Title, example.Source, example.Message, example.Link));
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(ConsumeOffers(stoppingToken), PruneHistory(stoppingToken));

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await DisconnectAsync(cancellationToken);
        Task[] workers;
        lock (gate)
        {
            stopping = true;
            workers = discord.Values.Select(worker => worker.StopAsync()).ToArray();
            discord.Clear();
        }
        await Task.WhenAll(workers).WaitAsync(cancellationToken);
        await base.StopAsync(cancellationToken);
    }

    private async Task RunTelegramAsync(TelegramCredentials credentials, CancellationToken stoppingToken)
    {
        try
        {
            await telegram.RunAsync(credentials, ReadPlan, new CallbackProgress<ConnectionStatus>(value =>
            {
                lock (gate) status = value switch
                {
                    ConnectionStatus.Monitoring => "connected",
                    ConnectionStatus.Reconnecting => "reconnecting",
                    _ => "connecting",
                };
            }), new CallbackProgress<Offer>(offer =>
            {
                if (!inbox.Writer.TryWrite(offer))
                    lock (gate) deliveryError = "The alert queue is full.";
            }), value => { lock (gate) catalog = value; }, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception failure)
        {
            lock (gate) error = failure.Message;
        }
        finally
        {
            lock (gate)
            {
                status = error is null ? "idle" : "error";
                catalog = null;
                monitoring = false;
                pendingLogin = null;
            }
        }
    }

    private MonitoringPlan? ReadPlan()
    {
        lock (gate) return monitoring ? settings.Current.Plan : null;
    }

    private string RequestLogin(LoginPrompt prompt, CancellationToken stoppingToken)
    {
        var challenge = new LoginChallenge(Guid.NewGuid(), prompt.Title, prompt.Instructions, prompt.MaskInput);
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) pendingLogin = (challenge, answer);
        try { return answer.Task.WaitAsync(TimeSpan.FromMinutes(5), stoppingToken).GetAwaiter().GetResult(); }
        finally { lock (gate) if (pendingLogin?.Challenge.Id == challenge.Id) pendingLogin = null; }
    }

    private void ConfigureDiscord()
    {
        var hooks = settings.Current.Settings.DiscordWebhooks;
        foreach (var entry in discord.ToArray())
        {
            if (hooks.Any(hook => hook.Id == entry.Key && hook.Url == entry.Value.Url)) continue;
            discord.Remove(entry.Key);
            _ = entry.Value.StopAsync();
        }
        foreach (var hook in hooks)
        {
            if (hook.Url is not { } url || discord.ContainsKey(hook.Id)) continue;
            try
            {
                if (DiscordWebhook.Parse(url) is { } webhook) discord.Add(hook.Id, new DiscordWorker(url, webhook));
            }
            catch (FormatException) { }
        }
    }

    private async Task ConsumeOffers(CancellationToken stoppingToken)
    {
        await foreach (var received in inbox.Reader.ReadAllAsync(stoppingToken))
        {
            var hookIds = DiscordTargets(received);
            var hookNames = settings.Current.Settings.DiscordWebhooks
                .Where(hook => hookIds.Contains(hook.Id)).Select(hook => hook.Name).ToArray();
            try { if (!history.Add(received, hookNames)) continue; }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            { ReportDeliveryError("Could not save the alert history.", failure); }

            var offer = ShareImage(received, imageDownloads, stoppingToken);
            var desktopOffer = ForDestination(offer, NotificationDestinations.Desktop);
            if (desktopOffer is not null && desktop is not null)
            {
                try { desktop.Publish(desktopOffer); }
                catch (Exception failure) { ReportDeliveryError("Could not display a Windows notification.", failure); }
            }

            lock (gate)
            {
                foreach (Guid id in hookIds)
                {
                    if (discord.TryGetValue(id, out var worker)
                        && ForDestination(offer, NotificationDestinations.Discord, id) is { } discordOffer)
                        worker.Publish(discordOffer);
                }
            }
        }
    }

    internal static Guid[] DiscordTargets(Offer offer) =>
        offer.Matches?.SelectMany(match => match.DiscordWebhookIds ?? []).Distinct().ToArray() ?? [];

    internal static Offer? ForDestination(Offer offer, NotificationDestinations destination, Guid? discordId = null)
    {
        var matches = offer.Matches?.Where(match => (match.Destinations & destination) != 0
            && (discordId is null || match.DiscordWebhookIds?.Contains(discordId.Value) == true)).ToArray() ?? [];
        return matches.Length == 0 ? null : offer with { FilterName = string.Join(" · ", matches.Select(match => match.Name).Distinct()), Matches = matches };
    }

    internal static Offer ShareImage(Offer offer, SemaphoreSlim slots, CancellationToken stoppingToken)
    {
        if (offer.IsProtected) return offer with { DownloadImageAsync = null };
        if (offer.DownloadImageAsync is not { } download) return offer;

        var shared = new Lazy<Task<OfferImage?>>(async () =>
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            limit.CancelAfter(TimeSpan.FromSeconds(16));
            await slots.WaitAsync(limit.Token);
            try { return await download(limit.Token); }
            finally { slots.Release(); }
        });
        return offer with { DownloadImageAsync = token => shared.Value.WaitAsync(token) };
    }

    private async Task PruneHistory(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { history.Prune(); }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            { ReportDeliveryError("Could not update the alert history.", failure); }
        }
    }

    private void ReportDeliveryError(string message, Exception failure)
    {
        logger.LogWarning("{Message} ({FailureType})", message, failure.GetType().Name);
        lock (gate) deliveryError = message;
    }

    private sealed class DiscordWorker
    {
        private readonly CancellationTokenSource stop = new();
        private readonly DiscordNotificationSink sink;
        private readonly Task worker;
        private string status = "Webhook configured";

        public DiscordWorker(string url, Uri webhook)
        {
            Url = url;
            sink = new DiscordNotificationSink(webhook, new CallbackProgress<string>(value => Volatile.Write(ref status, value)));
            worker = Task.Run(async () =>
            {
                try { await sink.RunAsync(stop.Token); }
                catch (Exception) { Volatile.Write(ref status, "Discord delivery failed"); }
            });
        }

        public string Url { get; }
        public string Status => Volatile.Read(ref status);
        public void Publish(Offer offer) => sink.Publish(offer);

        public async Task StopAsync()
        {
            using (stop)
            {
                await stop.CancelAsync();
                await worker;
            }
        }
    }
}

internal sealed class CallbackProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
