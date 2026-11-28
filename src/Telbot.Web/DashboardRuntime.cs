using System.Threading.Channels;
using Telbot.Core;
using Telbot.Discord;
using Telbot.Telegram;

namespace Telbot.Web;

internal sealed record LoginChallenge(Guid Id, string Title, string Instructions, bool MaskInput);
internal sealed record DashboardState(string Status, bool Connected, bool Monitoring, LoginChallenge? Login,
    string? Error, string DiscordStatus, string? DeliveryError, bool WindowsAvailable, int HistoryCount);

internal sealed record DesktopDelivery(INotificationSink? Sink);

internal sealed class DashboardRuntime : BackgroundService
{
    private readonly string rootDirectory;
    private readonly SettingsStore settings;
    private readonly OfferHistory history;
    private readonly INotificationSink? desktop;
    private readonly ILogger<DashboardRuntime> logger;
    private readonly object gate = new();
    private readonly Channel<Offer> inbox = Channel.CreateBounded<Offer>(512);
    private readonly TelegramMonitor telegram;
    private TelegramCatalog? catalog;
    private bool monitoring;
    private string status = "idle";
    private string? error;
    private string? deliveryError;
    private CancellationTokenSource? connectionStop;
    private Task? connection;
    private (LoginChallenge Challenge, TaskCompletionSource<string> Answer)? pendingLogin;
    private DiscordNotificationSink? discord;
    private CancellationTokenSource? discordStop;
    private Task? discordWorker;
    private string discordStatus = "Disabled";
    private int discordGeneration;

    public DashboardRuntime(RepositoryLocation location, SettingsStore settings, OfferHistory history, DesktopDelivery desktop,
        ILogger<DashboardRuntime> logger)
    {
        rootDirectory = location.Path;
        this.settings = settings;
        this.history = history;
        this.desktop = desktop.Sink;
        this.logger = logger;
        telegram = new TelegramMonitor(rootDirectory, RequestLogin);
        try { ConfigureDiscord(DiscordWebhook.Read(rootDirectory)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        { discordStatus = "Check the saved webhook"; }
    }

    public DashboardState State
    {
        get { lock (gate) return new(status, catalog is not null, monitoring && catalog is not null,
            pendingLogin?.Challenge, error, discordStatus, deliveryError, desktop is not null, history.Count); }
    }

    public TelegramCatalog GetCatalog()
    {
        lock (gate) return catalog ?? throw new InvalidOperationException("Connect Telegram in Setup before loading chats and topics.");
    }

    public TelegramChat[] Chats { get { lock (gate) return catalog?.Chats ?? []; } }
    public bool DiscordConfigured { get { lock (gate) return discord is not null; } }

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

    public void SaveDiscord(string url)
    {
        lock (gate)
        {
            DiscordWebhook.Save(rootDirectory, url);
            ConfigureDiscord(DiscordWebhook.Read(rootDirectory));
        }
    }

    public void TestDesktop()
    {
        if (desktop is null) throw new InvalidOperationException("Desktop alerts require the Windows build.");
        desktop.Publish(new(DateTime.Now, "Test alert", "Telbot", "Desktop alerts are working.", null));
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(ConsumeOffers(stoppingToken), PruneHistory(stoppingToken));

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await DisconnectAsync(cancellationToken);
        Task? worker;
        CancellationTokenSource? stop;
        lock (gate)
        {
            stop = discordStop;
            stop?.Cancel();
            worker = discordWorker;
            discordStop = null;
            discord = null;
            discordWorker = null;
        }
        if (worker is not null && stop is not null)
            await DisposeDiscordWorker(worker, stop).WaitAsync(cancellationToken);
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

    private void ConfigureDiscord(Uri? webhook)
    {
        int generation = ++discordGeneration;
        if (discordStop is not null && discordWorker is not null)
        {
            discordStop.Cancel();
            _ = DisposeDiscordWorker(discordWorker, discordStop);
        }
        discordStop = null;
        discord = null;
        discordWorker = null;
        discordStatus = webhook is null ? "Disabled" : "Webhook configured";
        if (webhook is null) return;

        var cancellation = discordStop = new CancellationTokenSource();
        var sink = discord = new DiscordNotificationSink(webhook, new CallbackProgress<string>(value =>
        {
            lock (gate) if (discordGeneration == generation) discordStatus = value;
        }));
        discordWorker = Task.Run(async () =>
        {
            try { await sink.RunAsync(cancellation.Token); }
            catch (Exception) { lock (gate) if (discordGeneration == generation) discordStatus = "Discord delivery failed"; }
        });
    }

    private static async Task DisposeDiscordWorker(Task worker, CancellationTokenSource stop)
    {
        try { await worker; }
        finally { stop.Dispose(); }
    }

    private async Task ConsumeOffers(CancellationToken stoppingToken)
    {
        await foreach (var offer in inbox.Reader.ReadAllAsync(stoppingToken))
        {
            try { if (!history.Add(offer)) continue; }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            { ReportDeliveryError("Could not save the alert history.", failure); }

            var desktopOffer = ForDestination(offer, NotificationDestinations.Desktop);
            if (desktopOffer is not null && desktop is not null)
            {
                try { desktop.Publish(desktopOffer); }
                catch (Exception failure) { ReportDeliveryError("Could not display a Windows notification.", failure); }
            }

            var discordOffer = ForDestination(offer, NotificationDestinations.Discord);
            if (discordOffer is not null) lock (gate) discord?.Publish(discordOffer);
        }
    }

    internal static Offer? ForDestination(Offer offer, NotificationDestinations destination)
    {
        var matches = offer.Matches?.Where(match => (match.Destinations & destination) != 0).ToArray() ?? [];
        return matches.Length == 0 ? null : offer with { FilterName = string.Join(" · ", matches.Select(match => match.Name).Distinct()), Matches = matches };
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
}

internal sealed class CallbackProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
