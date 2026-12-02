using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Telbot.Core;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Imaging;

namespace Telbot.Windows;

public sealed partial class AlertWindow : Window
{
    private const int Width = 394;
    private const int Margin = 22;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmRoundCorners = 2;
    private readonly DispatcherQueueTimer expiry;
    private readonly Uri? link;

    public AlertWindow(DesktopAlert alert)
    {
        InitializeComponent();
        SourceText.Text = Summarize(alert.Source, 96);
        RuleText.Text = Summarize(alert.Title, 100);
        MessageText.Text = Summarize(alert.Message, 280);
        if (Uri.TryCreate(alert.Link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "t.me")
        {
            link = uri;
            Actions.Visibility = Visibility.Visible;
        }

        var presenter = OverlappedPresenter.Create();
        presenter.IsAlwaysOnTop = true;
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        SystemBackdrop = new DesktopAcrylicBackdrop();

        expiry = DispatcherQueue.CreateTimer();
        expiry.Interval = TimeSpan.FromSeconds(12);
        expiry.IsRepeating = false;
        expiry.Tick += (_, _) => Close();
        Card.PointerEntered += (_, _) => expiry.Stop();
        Card.PointerExited += (_, _) => expiry.Start();
        Closed += (_, _) => expiry.Stop();
    }

    public void ShowPopup()
    {
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        // Windows 11 can round a custom window even when it has no title bar.
        int rounded = DwmRoundCorners;
        _ = DwmSetWindowAttribute(hwnd, DwmWindowCornerPreference, ref rounded, sizeof(int));

        FitToWorkArea(hwnd);
        AppWindow.Show(activateWindow: false);
        expiry.Start();
    }

    public async Task LoadPreviewAsync(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 }) return;

        try
        {
            using var memory = new MemoryStream(bytes, writable: false);
            using var stream = memory.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            stream.Seek(0);
            var bitmap = new BitmapImage { AutoPlay = false };
            if ((long)decoder.OrientedPixelWidth * 328 >= (long)decoder.OrientedPixelHeight * 720)
                bitmap.DecodePixelWidth = (int)Math.Min(decoder.OrientedPixelWidth, 720);
            else
                bitmap.DecodePixelHeight = (int)Math.Min(decoder.OrientedPixelHeight, 328);

            await bitmap.SetSourceAsync(stream);
            ProductPreview.Source = bitmap;
            PreviewFrame.Visibility = Visibility.Visible;
        }
        catch (Exception error) when (error is ExternalException or ArgumentException or IOException or NotSupportedException)
        {
            // A missing codec or damaged attachment should not prevent the alert.
        }
    }

    private void FitToWorkArea(nint hwnd)
    {
        double scale = Math.Max(GetDpiForWindow(hwnd), 96u) / 96.0;
        var area = DisplayArea.Primary.WorkArea;
        int margin = (int)Math.Round(Margin * scale);
        int width = Math.Min(Width, Math.Max(1, (int)((area.Width - 2 * margin) / scale)));
        Card.Measure(new Size(width, double.PositiveInfinity));
        int pixelWidth = (int)Math.Ceiling(width * scale);
        int pixelHeight = Math.Min((int)Math.Ceiling(Card.DesiredSize.Height * scale), area.Height);
        AppWindow.ResizeClient(new SizeInt32(pixelWidth, pixelHeight));
        AppWindow.Move(new PointInt32(area.X + Math.Max(0, area.Width - AppWindow.Size.Width - margin), area.Y + margin));
    }

    private async void OpenMessage(object sender, RoutedEventArgs args)
    {
        if (link is null) return;
        OpenButton.IsEnabled = false;
        bool opened;
        try { opened = await global::Windows.System.Launcher.LaunchUriAsync(link); }
        catch (ExternalException) { opened = false; }
        if (opened) Close();
        else
        {
            OpenError.Visibility = Visibility.Visible;
            OpenButton.IsEnabled = true;
            FitToWorkArea(WinRT.Interop.WindowNative.GetWindowHandle(this));
        }
    }

    private void Dismiss(object sender, RoutedEventArgs args) => Close();

    private void DismissOnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }

    private static string Summarize(string text, int limit)
    {
        var characters = new StringInfo(string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        return characters.LengthInTextElements > limit ? characters.SubstringByTextElements(0, limit - 1) + "…" : characters.String;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
