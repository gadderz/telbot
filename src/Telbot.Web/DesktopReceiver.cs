#if WINDOWS
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Telbot.Core;

namespace Telbot.Web;

internal static class DesktopReceiver
{
    public static async Task RunAsync(string rootDirectory, int port)
    {
        string directory = AppPaths.GetDataDirectory(rootDirectory);
        Directory.CreateDirectory(directory);
        string cursorFile = Path.Combine(directory, $"desktop-relay-{port}.json");
        using var lease = OpenLease(Path.ChangeExtension(cursorFile, ".lock"));
        DesktopRelayCursor? cursor = null;
        try { if (File.Exists(cursorFile)) cursor = LocalFiles.Read<DesktopRelayCursor>(cursorFile); }
        catch (Exception error) when (error is IOException or JsonException) { }

        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, args) => { args.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        try { await ReceiveAsync(port, cursorFile, cursor, stop.Token); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static FileStream OpenLease(string path)
    {
        try { return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException error) { throw new IOException("A desktop receiver is already running for this port, or its lock is unavailable.", error); }
    }

    private static async Task ReceiveAsync(int port, string cursorFile, DesktopRelayCursor? cursor, CancellationToken stoppingToken)
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"),
            Timeout = TimeSpan.FromSeconds(8),
            MaxResponseContentBufferSize = 12 * 1024 * 1024,
        };
        client.DefaultRequestHeaders.Add("X-Telbot-Client", "receiver");
        var pause = TimeSpan.FromSeconds(2);
        bool connected = false;
        string? lastProblem = null;
        Console.WriteLine($"Listening for Telbot alerts through the SSH tunnel on 127.0.0.1:{port}.");
        while (!stoppingToken.IsCancellationRequested)
        {
            DesktopRelayReply? reply;
            try
            {
                string path = cursor is null ? "api/desktop/relay" : $"api/desktop/relay?stream={cursor.Stream:D}&after={cursor.Sequence}";
                using var response = await client.GetAsync(path, stoppingToken);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    throw new InvalidOperationException("Start the server with --relay-desktop and check the SSH tunnel.");
                response.EnsureSuccessStatusCode();
                reply = await response.Content.ReadFromJsonAsync<DesktopRelayReply>(stoppingToken);
                if (reply is null || reply.Stream == Guid.Empty || reply.Sequence < 0)
                    throw new JsonException("Invalid alert response.");
            }
            catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException
                || (error is OperationCanceledException && !stoppingToken.IsCancellationRequested))
            {
                string problem = error is InvalidOperationException ? error.Message : "Waiting for the Telbot server.";
                if (lastProblem != problem) Console.Error.WriteLine(problem);
                lastProblem = problem;
                connected = false;
                await Task.Delay(pause, stoppingToken);
                continue;
            }

            if (!connected) Console.WriteLine("Connected to the Telbot desktop relay.");
            connected = true;
            lastProblem = null;
            if (reply.Alert is { } alert)
            {
                try { await WindowsNotificationSink.ShowAsync(alert, stoppingToken); }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Console.Error.WriteLine("Could not display the Windows popup. The alert will be retried.");
                    await Task.Delay(pause, stoppingToken);
                    continue;
                }
            }
            var next = new DesktopRelayCursor(reply.Stream, reply.Sequence);
            if (next != cursor)
            {
                cursor = next;
                try { LocalFiles.Write(cursorFile, next); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { Console.Error.WriteLine("Could not save the desktop relay position."); }
            }
            if (reply.Alert is null) await Task.Delay(pause, stoppingToken);
        }
    }
}
#endif
