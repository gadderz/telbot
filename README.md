# Telbot

Telbot monitors Telegram groups, channels, and forum topics for promotions you care about. Create message filters in the local dashboard and choose where each filter sends alerts. Windows desktop notifications and Discord webhooks are supported today.

## Get started on Windows

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), [Node.js 22.12 or newer](https://nodejs.org/en/download), and [pnpm](https://pnpm.io/installation).
2. Run `start.cmd` from the repository root. It builds the dashboard on the first launch and opens it at [127.0.0.1:5278](http://127.0.0.1:5278).
3. In **Setup**, save the API ID and API hash from your Telegram application. Select **Connect Telegram**, then complete the phone number, sign-in code, and two-step verification prompts as they appear. [Telegram API setup](https://core.telegram.org/api/obtaining_api_id)
4. In **Telegram sources**, enable the groups and channels you want to watch. Expand a forum group to choose specific topics. Leave the topic selection empty to watch the entire group.
5. Add a named webhook in **Delivery** for each Discord channel you want to use. In **Filters**, create and enable rules and select Windows and any of your named Discord destinations for each rule. [Discord webhook setup](https://support.discord.com/hc/en-us/articles/228383668-Intro-to-Webhooks)
6. Select **Start monitoring**. You can close the browser tab while Telbot continues running. **Stop monitoring** pauses alerts and keeps Telegram connected so you can manage sources. Closing the Telbot console stops the service.

Run `start.cmd --monitor` to connect and start monitoring at launch with saved credentials and settings. Use `start.cmd --help` for diagnostic commands. Set `TELBOT_PORT` to run the dashboard on a different loopback port.

## Filters and destinations

| Match type | Behavior |
| --- | --- |
| Keyword or phrase | `air fryer` matches that phrase anywhere in a message. A rule with several phrases matches any of them. |
| Prefix | `voucher` matches the beginning of a message after leading punctuation or emoji. A rule with several prefixes matches any of them. |
| All terms | `tv` and `oled` match when both appear in the same message, in either order. |

Matching is insensitive to case and accents. Exclusions on a rule apply only to that rule. For example, excluding `no pix` on your OLED TV rule still allows a separate refrigerator rule to match. Global exclusions apply to all rules.

A message can match multiple rules. Telbot sends a single alert per destination and includes only the rules assigned to that destination. For example, send a soundbar rule to **Hardware** and an air fryer rule to **Home**. Rules can also send to Windows and any number of Discord destinations. A previously saved webhook appears as **Discord** with its original rules linked to it.

Windows alerts use a WinUI 3 popup that follows your Windows theme. The popup previews an available Telegram photo or link-preview image. If Telegram protects the image or the preview cannot be loaded, the alert still appears as text. Alerts appear near the top-right corner without taking focus and dismiss after 12 seconds. Hover over a popup to keep it open, or choose **Open in Telegram** when a publication link is available. Preview an alert from **Delivery → Test desktop alert** or with `start.cmd --test-alert`.

**History** shows matching promotions captured by the running monitor over the past 24 hours, including after a restart. Discord alerts can include eligible Telegram photos and link previews. Protected posts use a link and alert metadata when available.

## Local data

The dashboard binds to the local computer. The ignored `.data/` directory holds the Telegram session, alert history, and `settings.json`, which stores the dashboard settings and credentials. For a fresh setup, close Telbot and move `.data/` out of the repository before restarting.

## Repository layout

| Project | Responsibility |
| --- | --- |
| [`Telbot.Web`](src/Telbot.Web/) | ASP.NET Core host, React dashboard, settings, routing, and history |
| [`Telbot.Core`](src/Telbot.Core/) | Filter engine, offer model, and notification contract |
| [`Telbot.Telegram`](src/Telbot.Telegram/) | Telegram authentication, chat and topic discovery, monitoring, and media retrieval |
| [`Telbot.Discord`](src/Telbot.Discord/) | Webhook delivery, attachments, and rate-limit handling |
| [`Telbot.Windows`](src/Telbot.Windows/) | WinUI 3 notification popup with the Windows App SDK bundled in the build |

To run the dashboard and Discord delivery on macOS or Linux, build the frontend with `pnpm --dir src/Telbot.Web/ClientApp install --frozen-lockfile --ignore-scripts` and `pnpm --dir src/Telbot.Web/ClientApp run build`. Then run `dotnet run --project src/Telbot.Web -f net10.0 -- --open-browser` from the repository root. Native desktop alerts on macOS and Linux, mobile push, and email are planned delivery destinations.

See the [contribution guide](CONTRIBUTING.md) for development and commit conventions.

See the [Proxmox deployment guide](docs/proxmox.md) to run monitoring and Discord delivery in a Linux guest and receive WinUI popups from it over SSH.
