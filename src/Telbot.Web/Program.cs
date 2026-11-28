using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.FileProviders;
using Telbot.Core;
using Telbot.Telegram;

namespace Telbot.Web;

internal sealed record RepositoryLocation(string Path);
internal sealed record DiscordRequest(string Url);
internal sealed record LoginAnswer(Guid Id, string Value);

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var root = new RepositoryLocation(Directory.GetCurrentDirectory());
        string[] options = args.Select(EnglishFlag).ToArray();
        try
        {
            var settings = new SettingsStore(root.Path);
            if (await RunCommand(options, root, settings) is int result) return result;
            await RunDashboard(options, root, settings);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(AppConfiguration.DescribeError(error));
            return 1;
        }
    }

    private static async Task RunDashboard(string[] options, RepositoryLocation root, SettingsStore settings)
    {
        if (options.Any(option => option is not ("--monitor" or "--open-browser")))
            throw new ArgumentException("Unknown flag. Run start.cmd --help for available options.");
        string client = Path.Combine(root.Path, "src", "Telbot.Web", "ClientApp", "dist");
        if (!File.Exists(Path.Combine(client, "index.html")))
            throw new InvalidOperationException("Build the dashboard with pnpm in src/Telbot.Web/ClientApp, or run start.cmd from the repository root.");

        int port = int.TryParse(Environment.GetEnvironmentVariable("TELBOT_PORT"), out int configured) && configured is > 0 and <= 65535 ? configured : 5278;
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
#if WINDOWS
        builder.Services.AddSingleton<Telbot.Windows.WindowsNotificationSink>();
        builder.Services.AddSingleton(services => new DesktopDelivery(services.GetRequiredService<Telbot.Windows.WindowsNotificationSink>()));
#else
        builder.Services.AddSingleton(new DesktopDelivery(null));
#endif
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
        api.MapGet("/settings", (SettingsStore store, DashboardRuntime runtime) =>
        {
            var snapshot = store.Current;
            var current = snapshot.Settings;
            return new
            {
                current.Filters, current.Chats, snapshot.ImportError,
                apiId = current.Telegram?.ApiId,
                telegramConfigured = current.Telegram is not null,
                discordConfigured = runtime.DiscordConfigured,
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
        api.MapPut("/discord", (DiscordRequest value, DashboardRuntime runtime) =>
        {
            if (value.Url is null) throw new ArgumentException("Enter a webhook URL or an empty string to disable Discord.");
            runtime.SaveDiscord(value.Url);
            return Results.NoContent();
        });
        api.MapPost("/telegram/connect", (DashboardRuntime runtime) => { runtime.Connect(startMonitoring: false); return Results.Accepted(); });
        api.MapPost("/telegram/disconnect", async (DashboardRuntime runtime, CancellationToken token) => { await runtime.DisconnectAsync(token); return Results.NoContent(); });
        api.MapPost("/telegram/login", (LoginAnswer answer, DashboardRuntime runtime) => { runtime.AnswerLogin(answer.Id, answer.Value); return Results.Accepted(); });
        api.MapPost("/monitor/start", (DashboardRuntime runtime) => { runtime.Connect(startMonitoring: true); return Results.Accepted(); });
        api.MapPost("/monitor/stop", (DashboardRuntime runtime) => { runtime.StopMonitoring(); return Results.NoContent(); });
        api.MapPost("/desktop/test", (DashboardRuntime runtime) => { runtime.TestDesktop(); return Results.NoContent(); });
    }

    private static async Task<int?> RunCommand(string[] options, RepositoryLocation root, SettingsStore settings)
    {
        if (options.Contains("--help") || options.Contains("-h"))
        {
            Console.WriteLine("Telbot [--monitor | --list-chats | --list-topics <group> | --validate | --test-alert]");
            return 0;
        }
        if (options.Contains("--validate"))
        {
            var snapshot = settings.Current;
            if (snapshot.ImportError is not null) throw new ArgumentException(snapshot.ImportError);
            if (snapshot.Settings.Telegram is null) throw new ArgumentException("Telegram API credentials are missing.");
            Console.WriteLine($"Configuration is valid. {snapshot.Settings.Chats.Length} chats and {snapshot.Plan.Filter.RuleCount} alert rules.");
            return 0;
        }
        if (options.Contains("--test-alert"))
        {
#if WINDOWS
            using var windows = new Telbot.Windows.WindowsNotificationSink();
            windows.Publish(new(DateTime.Now, "Test alert", "Telbot", "Desktop alerts are working.", null));
            await Task.Delay(TimeSpan.FromSeconds(12));
            return 0;
#else
            throw new InvalidOperationException("Use the Windows build for a desktop alert test.");
#endif
        }

        int topics = Array.IndexOf(options, "--list-topics");
        if (topics >= 0 || options.Contains("--list-chats"))
        {
            string? query = topics >= 0 && options.Length > topics + 1 ? options[topics + 1] : null;
            if (topics >= 0 && string.IsNullOrWhiteSpace(query)) throw new ArgumentException("Enter a group name, alias, ID, or @username.");
            var current = settings.Current.Settings;
            var credentials = current.Telegram ?? throw new InvalidOperationException("Save Telegram API credentials in Setup first.");
            var monitor = new TelegramMonitor(root.Path, (prompt, _) =>
                throw new InvalidOperationException($"Telegram requires sign-in. Complete Setup in the dashboard ({prompt.Title})."));
            if (query is null)
            {
                foreach (var (id, name) in await monitor.ListAsync(credentials, CancellationToken.None)) Console.WriteLine($"{id,16}  {name}");
            }
            else
            {
                var aliases = current.Chats.GroupBy(chat => chat.Name, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single().Id, StringComparer.OrdinalIgnoreCase);
                var (id, name, entries) = await monitor.ListTopicsAsync(credentials, aliases, query, CancellationToken.None);
                Console.WriteLine($"{name} · Chat ID {id}");
                foreach (var (topic, title) in entries) Console.WriteLine($"{topic,16}  {title}");
            }
            return 0;
        }
        return null;
    }

    private static string EnglishFlag(string value) => value switch
    {
        "--validar" => "--validate", "--listar" => "--list-chats", "--topicos" => "--list-topics",
        "--monitorar" => "--monitor", "--testar" => "--test-alert", _ => value,
    };
}
