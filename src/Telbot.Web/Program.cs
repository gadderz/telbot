using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.FileProviders;
using Telbot.Core;
using Telbot.Telegram;

namespace Telbot.Web;

internal sealed record RepositoryLocation(string Path);
internal sealed record DiscordRequest(string Name, string? Url);
internal sealed record LoginAnswer(Guid Id, string Value);

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var root = new RepositoryLocation(Directory.GetCurrentDirectory());
        try
        {
            if (args.Length > 0 && args[0] == "--receive-alerts")
            {
                int receiverPort = args.Length switch
                {
                    1 => 5280,
                    2 when int.TryParse(args[1], out int number) && number is > 0 and <= 65535 => number,
                    _ => throw new ArgumentException("Usage: --receive-alerts [local SSH tunnel port]"),
                };
#if WINDOWS
                await DesktopReceiver.RunAsync(root.Path, receiverPort);
                return 0;
#else
                throw new InvalidOperationException("The desktop receiver requires the Windows build.");
#endif
            }
            var settings = new SettingsStore(root.Path);
            if (await RunCommand(args, settings) is int result) return result;
            await RunDashboard(args, root, settings);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static async Task RunDashboard(string[] options, RepositoryLocation root, SettingsStore settings)
    {
        if (options.Any(option => option is not ("--monitor" or "--open-browser" or "--relay-desktop")))
            throw new ArgumentException("Unknown flag. Run start.cmd --help for available options.");
        string client = Path.Combine(AppContext.BaseDirectory, "dashboard");
        if (!File.Exists(Path.Combine(client, "index.html"))) client = Path.Combine(root.Path, "src", "Telbot.Web", "ClientApp", "dist");
        if (!File.Exists(Path.Combine(client, "index.html")))
            throw new InvalidOperationException("Build the dashboard with pnpm in src/Telbot.Web/ClientApp, or run start.cmd from the repository root.");

        bool relayEnabled = options.Contains("--relay-desktop");
        int port = int.TryParse(Environment.GetEnvironmentVariable("TELBOT_PORT"), out int configured) && configured is > 0 and <= 65535
            ? configured : relayEnabled ? 5280 : 5278;
        string address = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ContentRootPath = root.Path });
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.Listen(IPAddress.Loopback, port);
            server.Limits.MaxRequestBodySize = 1024 * 1024;
        });
        builder.Services.AddSingleton(root);
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(_ => new OfferHistory(root.Path));
        if (relayEnabled)
        {
            builder.Services.AddSingleton(new DesktopRelay(TimeProvider.System));
            builder.Services.AddHostedService(services => services.GetRequiredService<DesktopRelay>());
            builder.Services.AddSingleton(services => new DesktopDelivery(services.GetRequiredService<DesktopRelay>(), IsRelay: true));
        }
        else
        {
#if WINDOWS
            builder.Services.AddSingleton<WindowsNotificationSink>();
            builder.Services.AddHostedService(services => services.GetRequiredService<WindowsNotificationSink>());
            builder.Services.AddSingleton(services => new DesktopDelivery(services.GetRequiredService<WindowsNotificationSink>()));
#else
            builder.Services.AddSingleton(new DesktopDelivery(null));
#endif
        }
        builder.Services.AddSingleton<DashboardRuntime>();
        builder.Services.AddHostedService(services => services.GetRequiredService<DashboardRuntime>());
        var app = builder.Build();
        using var frontend = new PhysicalFileProvider(client);

        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Host.Port != port || request.Host.Host is not ("127.0.0.1" or "localhost"))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (request.Path.StartsWithSegments("/api"))
            {
                context.Response.Headers.CacheControl = "no-store";
                string origin = request.Headers.Origin.ToString();
                if ((origin.Length > 0 && origin != $"http://{request.Host}") || request.Headers["Sec-Fetch-Site"] == "cross-site")
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                if (!HttpMethods.IsGet(request.Method) && request.Headers["X-Telbot-Client"] != "dashboard")
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            try { await next(context); }
            catch (Exception error) when (!context.Response.HasStarted && request.Path.StartsWithSegments("/api"))
            {
                var (code, message) = error switch
                {
                    ArgumentException or FormatException => (400, error.Message),
                    KeyNotFoundException => (404, error.Message),
                    InvalidOperationException => (409, error.Message),
                    IOException or UnauthorizedAccessException => (500, "Could not access the local data directory."),
                    _ => (500, "The request could not be completed."),
                };
                context.Response.StatusCode = code;
                await context.Response.WriteAsJsonAsync(new { error = message });
            }
        });

        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = frontend });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = frontend });
        MapApi(app);
        if (relayEnabled)
        {
            app.MapGet("/api/desktop/relay", (HttpRequest request, Guid? stream, long? after, DesktopRelay relay) =>
                request.Headers["X-Telbot-Client"] == "receiver" ? Results.Ok(relay.Read(stream, after)) : Results.StatusCode(403));
        }

        var runtime = app.Services.GetRequiredService<DashboardRuntime>();
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            if (options.Contains("--monitor"))
            {
                try { runtime.Connect(startMonitoring: true); }
                catch (InvalidOperationException error) { Console.Error.WriteLine(error.Message); }
            }
            if (options.Contains("--open-browser"))
            {
                try { using var browser = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
                catch (Exception) { Console.WriteLine($"Open Telbot at {address}."); }
            }
        });
        await app.RunAsync();
    }

    private static void MapApi(WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/state", (DashboardRuntime runtime) => runtime.State);
        api.MapGet("/settings", (SettingsStore store) =>
        {
            var snapshot = store.Current;
            var current = snapshot.Settings;
            return new
            {
                current.Filters, current.Chats, snapshot.SettingsError,
                apiId = current.Telegram?.ApiId,
                telegramConfigured = current.Telegram is not null,
                discordWebhooks = current.DiscordWebhooks.Select(hook => new
                    { hook.Id, hook.Name, hasUrl = !string.IsNullOrWhiteSpace(hook.Url) }),
            };
        });
        api.MapGet("/history", (OfferHistory history) => history.List());
        api.MapGet("/telegram/chats", (DashboardRuntime runtime) => runtime.Chats);
        api.MapPost("/telegram/chats/refresh", (DashboardRuntime runtime, CancellationToken token) => runtime.GetCatalog().RefreshAsync(token));
        api.MapGet("/telegram/topics/{id:long}", async (long id, DashboardRuntime runtime, CancellationToken token) =>
            (await runtime.GetCatalog().ListTopicsAsync(id, token)).Select(item => new { id = item.Key, title = item.Value }));
        api.MapPut("/rules", (RuleSettings value, SettingsStore store) => { store.SaveRules(value); return Results.NoContent(); });
        api.MapPut("/chats", (SavedChat[] value, SettingsStore store, DashboardRuntime runtime) =>
        {
            var available = runtime.Chats.ToDictionary(chat => chat.Id);
            if (value.Any(chat => chat is { Topics.Length: > 0 } && available.TryGetValue(chat.Id, out var match) && !match.IsForum))
                throw new ArgumentException("Topic selection applies only to forum groups.");
            store.SaveChats(value);
            return Results.NoContent();
        });
        api.MapPut("/telegram/credentials", (TelegramCredentials value, DashboardRuntime runtime) => { runtime.SaveTelegram(value); return Results.NoContent(); });
        api.MapPost("/discord", (DiscordRequest value, DashboardRuntime runtime) =>
        {
            Guid id = runtime.SaveDiscord(null, value.Name, value.Url);
            return Results.Created($"/api/discord/{id}", new { id });
        });
        api.MapPut("/discord/{id:guid}", (Guid id, DiscordRequest value, DashboardRuntime runtime) =>
        {
            runtime.SaveDiscord(id, value.Name, value.Url);
            return Results.NoContent();
        });
        api.MapDelete("/discord/{id:guid}", (Guid id, DashboardRuntime runtime) =>
        {
            runtime.DeleteDiscord(id);
            return Results.NoContent();
        });
        api.MapPost("/telegram/connect", (DashboardRuntime runtime) => { runtime.Connect(startMonitoring: false); return Results.Accepted(); });
        api.MapPost("/telegram/disconnect", async (DashboardRuntime runtime, CancellationToken token) => { await runtime.DisconnectAsync(token); return Results.NoContent(); });
        api.MapPost("/telegram/login", (LoginAnswer answer, DashboardRuntime runtime) => { runtime.AnswerLogin(answer.Id, answer.Value); return Results.Accepted(); });
        api.MapPost("/monitor/start", (DashboardRuntime runtime) => { runtime.Connect(startMonitoring: true); return Results.Accepted(); });
        api.MapPost("/monitor/stop", (DashboardRuntime runtime) => { runtime.StopMonitoring(); return Results.NoContent(); });
        api.MapPost("/desktop/test", (DashboardRuntime runtime) => { runtime.TestDesktop(); return Results.NoContent(); });
    }

    private static async Task<int?> RunCommand(string[] options, SettingsStore settings)
    {
        if (options.Contains("--help") || options.Contains("-h"))
        {
            Console.WriteLine("Telbot [--monitor] [--relay-desktop] [--open-browser]");
            Console.WriteLine("Telbot --receive-alerts [local SSH tunnel port] | --validate | --test-alert");
            return 0;
        }
        if (options.Contains("--validate"))
        {
            var snapshot = settings.Current;
            if (snapshot.SettingsError is not null) throw new ArgumentException(snapshot.SettingsError);
            if (snapshot.Settings.Telegram is null) throw new ArgumentException("Telegram API credentials are missing. Save them in Setup.");
            Console.WriteLine($"Configuration is valid. {snapshot.Settings.Chats.Length} chats and {snapshot.Settings.Filters.Rules.Length} alert rules.");
            return 0;
        }
        if (options.Contains("--test-alert"))
        {
#if WINDOWS
            await WindowsNotificationSink.ShowAsync(DesktopAlert.Preview, CancellationToken.None);
            return 0;
#else
            throw new InvalidOperationException("Use the Windows build for a desktop alert test.");
#endif
        }

        return null;
    }
}
