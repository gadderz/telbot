# Contributing to Telbot

## Development

Use the .NET 10 SDK, Node.js, and pnpm. From the repository root, run `dotnet build Telbot.sln` to compile the solution. Run `pnpm --dir src/Telbot.Web/ClientApp install --frozen-lockfile --ignore-scripts` to install frontend dependencies and `pnpm --dir src/Telbot.Web/ClientApp run build` after editing the dashboard. Run `start.cmd` on Windows to open the dashboard and test native alerts.

If you change the legacy TOML importer, update `config.example.toml` and check an existing configuration with `start.cmd --validate`.

Keep Telegram API credentials, session files, and Discord webhook URLs in the ignored local configuration and data files. Use placeholders in examples and bug reports.

## Commit messages

Write commit subjects in English using Conventional Commits. Use a lowercase type and a short verb phrase that describes the change. Add a scope such as `filters`, `telegram`, `discord`, or `windows` when it helps identify the affected area. [Conventional Commits 1.0.0](https://www.conventionalcommits.org/en/v1.0.0/)

```text
<type>(<optional-scope>): <summary>
```

Use `feat` for a feature, `fix` for a bug fix, `docs` for documentation, `refactor` for internal changes that preserve behavior, and `test` for test changes. `build`, `ci`, and `chore` are also available for maintenance work. Keep unrelated changes in separate commits so each change can be reviewed on its own.

```text
feat(filters): support chat aliases
fix(discord): retry when a photo reference expires
docs: document webhook setup
```

Add a body after a blank line if the reason for the change needs context. Mark breaking changes with `!` before the colon or a `BREAKING CHANGE:` footer. Explain what users need to change when an existing configuration or command stops working.
