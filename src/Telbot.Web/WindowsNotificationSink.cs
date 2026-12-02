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
    private readonly Channel<Offer> queue = Channel.CreateBounded<Offer>(new BoundedChannelOptions(50)
    {
        SingleReader = true,
    });

    public void Publish(Offer offer)
    {
        if (!File.Exists(Executable)) throw new InvalidOperationException("Build Telbot to install the WinUI notification popup.");
        if (!queue.Writer.TryWrite(offer))
            throw new InvalidOperationException("The Windows notification queue is full.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var offer in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                var image = await GetPreviewAsync(offer, stoppingToken);
                await ShowAsync(DesktopAlert.FromOffer(offer) with { Image = image }, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning("Could not display the WinUI popup ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    private async Task<byte[]?> GetPreviewAsync(Offer offer, CancellationToken stoppingToken)
    {
        if (offer.IsProtected || offer.DownloadImageAsync is not { } loadImage) return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try { return (await loadImage(timeout.Token).WaitAsync(timeout.Token))?.Bytes; }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            logger.LogDebug("Could not load the Windows alert preview ({ErrorType}).", error.GetType().Name);
            return null;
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
