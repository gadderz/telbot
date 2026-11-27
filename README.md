# Telbot

Telbot watches selected Telegram groups, channels, and forum topics for messages that match your filters. It shows desktop alerts on Windows and can forward matching posts to a Discord text channel through a webhook. The filter engine and notification contract are shared so future desktop hosts and delivery options can use the same rules.

## Get started on Windows

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Copy `config.example.toml` to `config.toml`. Create a Telegram API application and enter its `api_id` and `api_hash` in `[telegram]`. [Telegram API setup](https://core.telegram.org/api/obtaining_api_id)
3. From the repository root, run `start.cmd --list-chats` and sign in when prompted. This lists the negative IDs of the groups and channels available to your account. Add the IDs or aliases to `[chats].ids`.
4. Run `start.cmd` and choose **Start monitoring**. Use **Test alert** to preview an alert on your desktop.

The Windows dashboard shows connection status and up to 100 recent alerts from the current session. Select an alert to read the message and open its original post when a link is available.

### Commands

Run these commands from the repository root in PowerShell.

```powershell
dotnet build Telbot.sln
.\start.cmd --validate
.\start.cmd --list-chats
.\start.cmd --list-topics hardware
.\start.cmd --monitor
```

`--monitor` opens the dashboard and starts monitoring automatically. `--list-chats` and `--list-topics` use the same Telegram session as the monitor, so pause monitoring before running either command. Restart monitoring after editing `config.toml`.

## Configure chats, topics, and filters

```toml
[chats]
ids = ["hardware", -1009876543210]

[chats.aliases]
hardware = -1001234567890

[chats.topics]
hardware = [1234, 5678]

[filters]
keywords = ["refrigerator", "air fryer"]
prefixes = ["voucher"]
exclude = ["refurbished"]

[filters.groups."OLED TV"]
all = ["tv", "oled"]
exclude = ["in-store only"]
```

- `chats.ids` accepts aliases and negative Telegram chat IDs. Replace the example IDs with values from `--list-chats`.
- A chat listed under `chats.topics` is limited to the selected forum topics. List topic IDs with `--list-topics` using a chat alias, title, ID, or `@username`. A chat without a topic selection is monitored in full.
- Each keyword is an independent match. An entry such as `"air fryer"` matches that phrase. Each prefix matches the beginning of a message, after leading punctuation or emoji.
- A filter group requires every entry in `all`, in any order. Its `exclude` entries apply to that group. `filters.exclude` applies to all alerts. Matching is insensitive to case and accents.

Existing configurations with Portuguese TOML keys are supported. `iniciar.cmd` and the previous Portuguese command-line options also work.

## Forward alerts to Discord

Create a webhook for a text channel in your Discord server. With Telbot stopped, choose **Configure Discord** in the dashboard, paste the webhook URL, and save. Then start monitoring. [Discord webhook setup](https://support.discord.com/hc/en-us/articles/228383668-Intro-to-Webhooks)

Discord alerts include the matching rule, source, message excerpt, and original Telegram link when available. Eligible photos and link previews are included as attachments. Protected Telegram posts use a link and alert metadata when available. The dashboard shows the latest Discord delivery result.

Keep `config.toml`, the Telegram session, and the Discord webhook URL local. Git ignores `config.toml`, `.data/`, and the legacy `.dados/` folder. Telbot reuses `.dados/` when upgrading an existing installation.

## Repository layout

| Project | Responsibility |
| --- | --- |
| [`Telbot.Core`](src/Telbot.Core/) | TOML configuration, message filters, offer model, and notification contract |
| [`Telbot.Telegram`](src/Telbot.Telegram/) | Telegram sign-in, chat and topic discovery, message monitoring, and photo retrieval |
| [`Telbot.Discord`](src/Telbot.Discord/) | Webhook notifications, attachments, and rate-limit handling |
| [`Telbot.Windows`](src/Telbot.Windows/) | Windows Forms dashboard and desktop pop-ups |

The core, Telegram, and Discord projects target `net10.0`. The Windows host targets `net10.0-windows` and wires the notification sinks together. To add a delivery destination, implement `INotificationSink` in a project that references the core and register it in the host. A sink receives a matched `Offer` and can queue network delivery on its own worker. External sinks should honor the offer's content protection flag.

## Roadmap

- Desktop notifications on macOS and Linux
- Mobile push notifications
- Email notifications

For development and commit conventions, see the [contribution guide](CONTRIBUTING.md).
