using System.Diagnostics;

using Telbot.Core;
using Telbot.Telegram;
using Telbot.Discord;

namespace Telbot.Windows;

internal sealed class MainWindow : Form
{
    private const int HistoryLimit = 100;
    private readonly string rootDirectory;
    private readonly TelegramMonitor telegram;
    private readonly DesktopNotificationSink desktopNotifications = new();
    private readonly ToolTip tooltips = new();
    private readonly Button monitorButton = Theme.CreateButton("Start monitoring", primary: true);
    private readonly Button openMessageButton = Theme.CreateButton("Open in Telegram");
    private readonly Label status = Theme.CreateLabel("Stopped", Theme.Bold);
    private readonly Label summary = Theme.CreateLabel("", color: Theme.MutedText);
    private readonly Label statusDetail = Theme.CreateLabel("", color: Theme.MutedText);
    private readonly Label discordStatus = Theme.CreateLabel("", color: Theme.MutedText);
    private readonly LinkLabel configureDiscordLink = new() { Text = "Configure Discord", AutoSize = true, Anchor = AnchorStyles.Right, UseMnemonic = false };
    private readonly Label alertCount = Theme.CreateLabel("0 alerts", color: Theme.MutedText);
    private readonly TextBox preview = new()
    {
        BorderStyle = BorderStyle.None, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        Height = 62, Dock = DockStyle.Fill, BackColor = Theme.Background, ForeColor = Theme.TextColor,
        AccessibleName = "Selected alert message",
    };
    private readonly DataGridView history = new();
    private readonly Label emptyHistory = Theme.CreateLabel("No alerts in this session", Theme.Heading, Theme.MutedText);
    private readonly TableLayoutPanel footer = new()
    {
        AutoSize = true, Dock = DockStyle.Fill, BackColor = Theme.Background,
        Margin = Padding.Empty, ColumnCount = 2, Padding = new Padding(14, 6, 14, 6),
    };
    private CancellationTokenSource? monitoringCancellation;
    private bool closeOnStop;

    public MainWindow(string rootDirectory, bool startOnOpen = false)
    {
        this.rootDirectory = rootDirectory;
        telegram = new TelegramMonitor(rootDirectory, (request, token) => LoginDialog.Prompt(this, this, request, token));
        Text = "Telbot";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(890, 635);
        MinimumSize = new Size(700, 600);
        BackColor = Theme.Background;
        Icon = SystemIcons.Information;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(BuildHeader(), 0, 0);
        layout.Controls.Add(BuildContent(), 0, 1);
        Controls.Add(layout);

        monitorButton.Click += async (_, _) =>
        {
            if (monitoringCancellation is null) await StartAsync();
            else RequestStop();
        };
        openMessageButton.Click += (_, _) => OpenSelectedOffer();
        ConfigureHistory();
        UpdateSummary();
        _ = LoadDiscordWebhook();
        UpdateStatus("Stopped", "Start monitoring to receive new alerts.");
        UpdateSelection();
        if (startOnOpen) Shown += async (_, _) => await StartAsync();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (monitoringCancellation is null) UpdateSummary();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (monitoringCancellation is null) return;
        e.Cancel = true;
        closeOnStop = true;
        RequestStop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            desktopNotifications.Dispose();
            tooltips.Dispose();
        }
        base.Dispose(disposing);
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, BackColor = Theme.HeaderBackground,
            ColumnCount = 2, RowCount = 1, Padding = new Padding(24, 23, 24, 23), Margin = Padding.Empty,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        status.Anchor = AnchorStyles.Right;
        status.Padding = new Padding(12, 6, 12, 6);
        header.Controls.Add(Theme.CreateLabel("Telegram alerts", Theme.Title, Color.White), 0, 0);
        header.Controls.Add(status, 1, 0);
        return header;
    }

    private Control BuildContent()
    {
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(24, 12, 24, 22), Margin = Padding.Empty };
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 7) };
        var testButton = Theme.CreateButton("Test alert");
        testButton.Click += (_, _) => desktopNotifications.Publish(DesktopNotificationSink.CreateExample());
        var editButton = Theme.CreateButton("Edit configuration");
        editButton.Click += (_, _) =>
        {
            var process = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
            process.ArgumentList.Add(Path.Combine(rootDirectory, "config.toml"));
            Theme.Open(this, process);
        };
        actions.Controls.AddRange([monitorButton, testButton, editButton]);
        summary.Margin = new Padding(3, 0, 3, 3);
        statusDetail.AutoSize = false;
        statusDetail.AutoEllipsis = true;
        statusDetail.Height = statusDetail.PreferredHeight + 8;
        statusDetail.TextAlign = ContentAlignment.MiddleLeft;
        statusDetail.Dock = DockStyle.Fill;
        statusDetail.Margin = new Padding(3, 0, 3, 2);
        content.Controls.Add(actions, 0, 0);
        content.Controls.Add(summary, 0, 1);
        content.Controls.Add(statusDetail, 0, 2);
        content.Controls.Add(BuildDiscordRow(), 0, 3);
        content.Controls.Add(BuildHistoryPanel(), 0, 4);
        return content;
    }

    private Control BuildDiscordRow()
    {
        var line = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 10) };
        line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        discordStatus.AutoSize = false;
        discordStatus.AutoEllipsis = true;
        discordStatus.Height = discordStatus.PreferredHeight + 6;
        discordStatus.TextAlign = ContentAlignment.MiddleLeft;
        discordStatus.Dock = DockStyle.Fill;
        configureDiscordLink.LinkColor = Theme.Accent;
        configureDiscordLink.VisitedLinkColor = Theme.Accent;
        configureDiscordLink.LinkClicked += (_, _) => EditDiscordWebhook();
        line.Controls.Add(discordStatus, 0, 0);
        line.Controls.Add(configureDiscordLink, 1, 0);
        return line;
    }

    private Control BuildHistoryPanel()
    {
        var border = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Border, Padding = new Padding(1), Margin = Padding.Empty };
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, ColumnCount = 1, RowCount = 3 };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        border.Controls.Add(panel);

        var title = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, Padding = new Padding(14, 11, 14, 11) };
        title.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        title.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        title.Controls.Add(Theme.CreateLabel("Recent alerts", Theme.Heading), 0, 0);
        alertCount.Anchor = AnchorStyles.Right;
        title.Controls.Add(alertCount, 1, 0);
        panel.Controls.Add(title, 0, 0);

        var list = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        history.Dock = DockStyle.Fill;
        emptyHistory.Dock = DockStyle.Fill;
        emptyHistory.AutoSize = false;
        emptyHistory.TextAlign = ContentAlignment.MiddleCenter;
        list.Controls.Add(history);
        list.Controls.Add(emptyHistory);
        history.Hide();
        panel.Controls.Add(list, 0, 1);

        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        openMessageButton.Anchor = AnchorStyles.Right;
        footer.Controls.Add(preview, 0, 0);
        footer.Controls.Add(openMessageButton, 1, 0);
        panel.Controls.Add(footer, 0, 2);
        return border;
    }

    private void ConfigureHistory()
    {
        history.AccessibleName = "Recent alerts";
        history.BackgroundColor = Color.White;
        history.BorderStyle = BorderStyle.None;
        history.GridColor = Theme.Border;
        history.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        history.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        history.ColumnHeadersHeight = 37;
        history.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        history.EnableHeadersVisualStyles = false;
        history.RowHeadersVisible = false;
        history.ReadOnly = true;
        history.AllowUserToAddRows = false;
        history.AllowUserToDeleteRows = false;
        history.AllowUserToResizeRows = false;
        history.MultiSelect = false;
        history.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        history.RowTemplate.Height = 36;
        history.DefaultCellStyle = new DataGridViewCellStyle
        {
            ForeColor = Theme.TextColor, SelectionForeColor = Theme.TextColor,
            SelectionBackColor = Color.FromArgb(213, 237, 234), Padding = new Padding(9, 0, 9, 0),
        };
        history.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(247, 250, 252);
        history.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Background, ForeColor = Theme.MutedText, Font = Theme.Bold,
            SelectionBackColor = Theme.Background, SelectionForeColor = Theme.MutedText, Padding = new Padding(9, 0, 9, 0),
        };
        history.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Time", Width = TextRenderer.MeasureText("00:00:00", Font).Width + 24 });
        history.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Rule", Width = 125 });
        history.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Source", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 38 });
        history.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Offer", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 62 });
        foreach (DataGridViewColumn column in history.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        history.CurrentCellChanged += (_, _) => UpdateSelection();
        history.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenSelectedOffer(); };
    }

    private void UpdateSummary()
    {
        try
        {
            var config = new AppConfiguration(rootDirectory);
            summary.Text = $"{config.Ids.Length} selected chats  · {config.Filter.RuleCount} alert rules";
        }
        catch (Exception error)
        {
            summary.Text = "Check your configuration in config.toml";
            tooltips.SetToolTip(summary, AppConfiguration.DescribeError(error));
            return;
        }
        tooltips.SetToolTip(summary, null);
    }

    private async Task StartAsync()
    {
        using var cancellation = new CancellationTokenSource();
        monitoringCancellation = cancellation;
        monitorButton.Text = "Stop monitoring";
        configureDiscordLink.Enabled = false;
        UpdateStatus("Connecting", "Connecting to Telegram…");
        var discordProgress = new Progress<string>(message =>
        {
            if (monitoringCancellation == cancellation && !cancellation.IsCancellationRequested) UpdateDiscordStatus(message);
        });
        var webhook = LoadDiscordWebhook();
        var discord = webhook is null ? null : new DiscordNotificationSink(webhook, discordProgress);
        INotificationSink[] sinks = discord is null ? [desktopNotifications] : [desktopNotifications, discord];
        Task deliveryTask = discord is null ? Task.CompletedTask : Task.Run(() => discord.RunAsync(cancellation.Token));
        var progress = new Progress<ConnectionStatus>(value =>
        {
            if (monitoringCancellation != cancellation || cancellation.IsCancellationRequested) return;
            switch (value)
            {
                case ConnectionStatus.Connecting:
                    UpdateStatus("Connecting", "Connecting to Telegram…");
                    break;
                case ConnectionStatus.Monitoring:
                    UpdateStatus("Monitoring", "Waiting for new messages in the selected groups and channels.");
                    break;
                case ConnectionStatus.Reconnecting:
                    UpdateStatus("Reconnecting", "Connection lost. Retrying in 30 seconds.");
                    break;
            }
        });
        var offers = new Progress<Offer>(offer =>
        {
            if (monitoringCancellation != cancellation || cancellation.IsCancellationRequested) return;
            RecordOffer(offer with { DownloadImageAsync = null });
            foreach (var sink in sinks) sink.Publish(offer);
        });

        try
        {
            await Task.Run(() => telegram.RunAsync(new AppConfiguration(rootDirectory), progress, offers, cancellation.Token));
        }
        catch (OperationCanceledException)
        {
            UpdateStatus("Stopped", "Start monitoring to receive new alerts.");
        }
        catch (Exception error)
        {
            UpdateStatus("Error", AppConfiguration.DescribeError(error));
        }
        finally
        {
            cancellation.Cancel();
            try { await deliveryTask; }
            catch (Exception) { UpdateDiscordStatus("Notification delivery failed"); }
            monitoringCancellation = null;
            monitorButton.Text = "Start monitoring";
            monitorButton.Enabled = true;
            configureDiscordLink.Enabled = true;
            UpdateSummary();
            if (closeOnStop) Close();
        }
    }

    private Uri? LoadDiscordWebhook()
    {
        try
        {
            var webhook = DiscordWebhook.Read(rootDirectory);
            UpdateDiscordStatus(webhook is null ? "Disabled" : "Webhook configured");
            return webhook;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException)
        {
            UpdateDiscordStatus("Check the webhook configuration");
            return null;
        }
    }

    private void EditDiscordWebhook()
    {
        try
        {
            string url = LoginDialog.Prompt(this, this, new("Configure Discord",
                "Paste the channel webhook URL. Save an empty value to disable delivery.", ConfirmButtonText: "Save"), CancellationToken.None);
            DiscordWebhook.Save(rootDirectory, url);
            _ = LoadDiscordWebhook();
        }
        catch (OperationCanceledException) { }
        catch (FormatException error)
        {
            MessageBox.Show(this, error.Message, "Invalid webhook", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Check write permissions for the local date folder.", "Could not save the webhook", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void UpdateDiscordStatus(string description)
    {
        discordStatus.Text = $"Discord · {description}";
        tooltips.SetToolTip(discordStatus, discordStatus.Text);
    }

    private void RequestStop()
    {
        if (monitoringCancellation is null || monitoringCancellation.IsCancellationRequested) return;
        monitorButton.Enabled = false;
        UpdateStatus("Stopping", "Disconnecting from Telegram…");
        monitoringCancellation.Cancel();
    }

    private void UpdateStatus(string title, string description)
    {
        status.Text = title;
        (status.BackColor, status.ForeColor) = title switch
        {
            "Monitoring" => (Color.FromArgb(210, 242, 230), Color.FromArgb(0, 82, 63)),
            "Error" => (Color.FromArgb(255, 226, 222), Color.FromArgb(129, 45, 36)),
            "Connecting" or "Reconnecting" or "Stopping" => (Color.FromArgb(253, 238, 207), Color.FromArgb(112, 72, 12)),
            _ => (Color.FromArgb(218, 229, 239), Theme.HeaderBackground),
        };
        statusDetail.Text = description;
        tooltips.SetToolTip(statusDetail, description);
    }

    private void RecordOffer(Offer offer)
    {
        bool isFirst = history.Rows.Count == 0;
        history.Rows.Insert(0, offer.ReceivedAt.ToString("HH:mm:ss"), offer.FilterName, offer.Source, Theme.Summarize(offer.Message, 140));
        history.Rows[0].Tag = offer;
        if (history.Rows.Count > HistoryLimit) history.Rows.RemoveAt(HistoryLimit);
        if (isFirst)
        {
            emptyHistory.Hide();
            history.Show();
            history.CurrentCell = history.Rows[0].Cells[0];
        }
        alertCount.Text = history.Rows.Count == 1 ? "1 alert" : $"{history.Rows.Count} alerts";
        UpdateSelection();
    }

    private Offer? SelectedOffer => history.CurrentRow?.Tag as Offer;

    private void UpdateSelection()
    {
        var offer = SelectedOffer;
        footer.Visible = offer is not null;
        openMessageButton.Enabled = offer?.Link is not null;
        openMessageButton.Visible = offer?.Link is not null;
        preview.Text = offer?.Message.ReplaceLineEndings(Environment.NewLine) ?? "";
    }

    private void OpenSelectedOffer()
    {
        if (SelectedOffer?.Link is string link) Theme.Open(this, new ProcessStartInfo(link) { UseShellExecute = true });
    }
}
