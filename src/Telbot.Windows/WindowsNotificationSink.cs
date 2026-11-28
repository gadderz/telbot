using Telbot.Core;

namespace Telbot.Windows;

public sealed class WindowsNotificationSink : INotificationSink, IDisposable
{
    private readonly TaskCompletionSource<Control> dispatcher = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread thread;

    public WindowsNotificationSink()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "Telbot notifications" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public void Publish(Offer offer)
    {
        var window = dispatcher.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        window.BeginInvoke(() => ((DesktopNotificationSink)window.Tag!).Publish(offer));
    }

    private void Run()
    {
        try
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            using var notifications = new DesktopNotificationSink();
            using var window = new Control { Tag = notifications };
            _ = window.Handle;
            dispatcher.TrySetResult(window);
            Application.Run();
        }
        catch (Exception error) { dispatcher.TrySetException(error); }
    }

    public void Dispose()
    {
        if (dispatcher.Task.IsCompletedSuccessfully && !dispatcher.Task.Result.IsDisposed)
            dispatcher.Task.Result.BeginInvoke(Application.ExitThread);
        thread.Join(TimeSpan.FromSeconds(2));
    }
}
