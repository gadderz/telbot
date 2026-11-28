#if WINDOWS
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Telbot.Core;

namespace Telbot.Web;

internal sealed class WindowsNotificationSink(ILogger<WindowsNotificationSink> logger) : BackgroundService, INotificationSink
{
    private static readonly string Executable = Path.Combine(AppContext.BaseDirectory, "popup", "Telbot.Windows.exe");
    private readonly Channel<DesktopAlert> queue = Channel.CreateBounded<DesktopAlert>(new BoundedChannelOptions(50)
    {
        SingleReader = true,
    });

    public void Publish(Offer offer)
    {
        if (!File.Exists(Executable)) throw new InvalidOperationException("Build Telbot to install the WinUI notification popup.");
        if (!queue.Writer.TryWrite(DesktopAlert.FromOffer(offer)))
            throw new InvalidOperationException("The Windows notification queue is full.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var alert in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try { await ShowAsync(alert, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning("Could not display the WinUI popup ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    public static async Task ShowAsync(DesktopAlert alert, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Executable)
        {
            WorkingDirectory = Path.GetDirectoryName(Executable)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the WinUI notification popup.");
        try
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(alert).AsMemory(), cancellationToken);
            process.StandardInput.Close();
            string? response = await process.StandardOutput.ReadLineAsync(cancellationToken).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            if (response != "ready")
                throw new InvalidOperationException("The WinUI notification popup did not start.");
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"The WinUI notification popup exited with code 0x{process.ExitCode:X8}.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
        }
    }
}
#endif
