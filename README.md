# Telbot

Telbot monitors Telegram groups, channels, and forum topics for promotions you care about. Create message filters in the local dashboard and choose where each filter sends alerts. Windows desktop notifications and Discord webhooks are supported today.

## Get started on Windows

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), [Node.js 22.12 or newer](https://nodejs.org/en/download), and [pnpm](https://pnpm.io/installation).
2. Run `start.cmd` from the repository root. It builds the dashboard on the first launch and opens it at [127.0.0.1:5278](http://127.0.0.1:5278).
3. In **Setup**, save the API ID and API hash from your Telegram application. Select **Connect Telegram**, then complete the phone number, sign-in code, and two-step verification prompts as they appear. [Telegram API setup](https://core.telegram.org/api/obtaining_api_id)
4. In **Telegram sources**, enable the groups and channels you want to watch. Expand a forum group to choose specific topics. Leave the topic selection empty to watch the entire group.
5. In **Filters**, create and enable rules and select Windows, Discord, or both for each rule. To enable Discord delivery, add a webhook in **Delivery**. [Discord webhook setup](https://support.discord.com/hc/en-us/articles/228383668-Intro-to-Webhooks)
6. Select **Start monitoring**. You can close the browser tab while Telbot continues running. **Stop monitoring** pauses alerts and keeps Telegram connected so you can manage sources. Closing the Telbot console stops the service.

Run `start.cmd --monitor` to connect and start monitoring at launch with saved credentials and settings. Use `start.cmd --help` for diagnostic commands. Set `TELBOT_PORT` to run the dashboard on a different loopback port.

## Filters and destinations

| Match type | Behavior |
| --- | --- |
| Keyword or phrase | `air fryer` matches that phrase anywhere in a message. A rule with several phrases matches any of them. |
| Prefix | `voucher` matches the beginning of a message after leading punctuation or emoji. A rule with several prefixes matches any of them. |
| All terms | `tv` and `oled` match when both appear in the same message, in either order. |

Matching is insensitive to case and accents. Exclusions on a rule apply only to that rule. For example, excluding `no pix` on your OLED TV rule still allows a separate refrigerator rule to match. Global exclusions apply to all rules.

A message can match multiple rules. Telbot sends a single alert per destination and includes the names of the rules assigned to that destination. A Windows-only soundbar rule and a Windows-and-Discord air fryer rule can run side by side.

**History** shows matching promotions captured by the running monitor over the past 24 hours, including after a restart. Discord alerts can include eligible Telegram photos and link previews. Protected posts use a link and alert metadata when available.

## Upgrade an existing installation

Close the previous Telbot app before connecting from the dashboard so the new process can reuse your Telegram session. On first launch, the dashboard loads your existing groups, topic selections, keywords, prefixes, rule groups, and exclusions from `config.toml`. Imported filters target Windows and Discord to preserve existing delivery behavior. The dashboard also reuses the saved webhook and the existing `.dados` directory, when present.

Once dashboard settings are saved, `settings.json` becomes the active configuration. For an optional TOML starting point, see [`config.example.toml`](config.example.toml). The dashboard binds to the local computer. The ignored `.data/` or `.dados/` directory holds credentials, session files, webhook settings, and history.

## Repository layout

| Project | Responsibility |
| --- | --- |
| [`Telbot.Web`](src/Telbot.Web/) | ASP.NET Core host, React dashboard, settings, routing, and history |
| [`Telbot.Core`](src/Telbot.Core/) | Filter engine, legacy configuration, offer model, and notification contract |
| [`Telbot.Telegram`](src/Telbot.Telegram/) | Telegram authentication, chat and topic discovery, monitoring, and media retrieval |
| [`Telbot.Discord`](src/Telbot.Discord/) | Webhook delivery, attachments, and rate-limit handling |
| [`Telbot.Windows`](src/Telbot.Windows/) | Native Windows desktop pop-ups |

To run the dashboard and Discord delivery on macOS or Linux, build the frontend with `pnpm --dir src/Telbot.Web/ClientApp install --frozen-lockfile --ignore-scripts` and `pnpm --dir src/Telbot.Web/ClientApp run build`. Then run `dotnet run --project src/Telbot.Web -f net10.0 -- --open-browser` from the repository root. Native desktop alerts on macOS and Linux, mobile push, and email are planned delivery destinations.

See the [contribution guide](CONTRIBUTING.md) for development and commit conventions.
