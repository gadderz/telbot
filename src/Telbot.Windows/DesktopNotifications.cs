using System.Diagnostics;

using Telbot.Core;

namespace Telbot.Windows;

internal sealed class DesktopNotificationSink : INotificationSink, IDisposable
{
    private readonly Queue<Offer> queue = new();
    private AlertWindow? window;

    public static Offer CreateExample() => new(DateTime.Now, "OLED TV", "Test alert",
        "A 55-inch OLED TV is on sale. Alerts include the matching rule, the source and a message excerpt.", null);

    public void Publish(Offer offer)
    {
        queue.Enqueue(offer with { DownloadImageAsync = null });
        if (window is null) ShowNext();
    }

    public void Dispose()
    {
        queue.Clear();
        window?.Dispose();
    }

    private void ShowNext()
    {
        if (!queue.TryDequeue(out var offer)) return;
        window = new AlertWindow(offer);
        window.FormClosed += (_, _) =>
        {
            window = null;
            ShowNext();
        };
        window.Show();
    }
}

internal sealed class AlertWindow : Form
{
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 12_000 };
    private readonly TableLayoutPanel content;

    public AlertWindow(Offer offer)
    {
        Text = "Telbot · Telegram alerts";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.White;
        ClientSize = new Size(392, 180);

        content = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top, Padding = new Padding(18, 14, 18, 14), MinimumSize = new Size(388, 0),
        };
        var title = Theme.CreateLabel(Theme.Summarize(offer.FilterName, 65), Theme.Heading, Theme.Accent);
        var source = Theme.CreateLabel(Theme.Summarize(offer.Source, 80), color: Theme.MutedText);
        var description = Theme.CreateLabel(Theme.Summarize(offer.Message, 280));
        description.Margin = new Padding(3, 12, 3, 0);
        foreach (var label in new[] { title, source, description })
        {
            label.MaximumSize = new Size(348, 0);
            content.Controls.Add(label);
        }

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        if (offer.Link is string link)
        {
            var openButton = Theme.CreateButton("Open message", primary: true);
            openButton.Click += (_, _) =>
            {
                if (Theme.Open(this, new ProcessStartInfo(link) { UseShellExecute = true })) Close();
            };
            buttons.Controls.Add(openButton);
        }
        var closeButton = Theme.CreateButton("Close");
        closeButton.Click += (_, _) => Close();
        buttons.Controls.Add(closeButton);
        content.Controls.Add(buttons);
        Controls.Add(content);
        timer.Tick += (_, _) => Close();
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        int height = content.GetPreferredSize(new Size(ClientSize.Width, 0)).Height;
        ClientSize = new Size(ClientSize.Width, Math.Max(140, height));
        var screen = Screen.PrimaryScreen?.WorkingArea ?? Screen.GetWorkingArea(this);
        Location = new Point(Math.Max(screen.Left, screen.Right - Width - 22), screen.Top + 22);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        timer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}
