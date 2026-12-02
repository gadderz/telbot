using System.Text.Json;
using Microsoft.UI.Xaml;
using Telbot.Core;

namespace Telbot.Windows;

public sealed partial class App : Application
{
    private AlertWindow? window;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            Console.InputEncoding = System.Text.Encoding.UTF8;
            string? payload = await Console.In.ReadLineAsync();
            var alert = payload is not null ? JsonSerializer.Deserialize<DesktopAlert>(payload) : null;
            if (alert is null)
            {
                Exit();
                return;
            }

            window = new AlertWindow(alert);
            window.Closed += (_, _) => Exit();
            await window.LoadPreviewAsync(alert.Image);
            window.ShowPopup();
            Console.Out.WriteLine("ready");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.GetType().Name);
            Environment.ExitCode = 1;
            Exit();
        }
    }
}
