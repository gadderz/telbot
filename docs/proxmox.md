# Run Telbot on Proxmox

Run Telbot inside an unprivileged Debian or Ubuntu Linux container or VM with an IP on your LAN. Use the guest's address for SSH. The Proxmox management IP belongs to the hypervisor.

The server monitors Telegram, delivers Discord alerts, and exposes the dashboard and the desktop relay on its own loopback address. The Windows receiver connects through an SSH tunnel and shows the same WinUI popups, with images when available. Discord delivery runs independently while Windows is disconnected.

## Prepare the Linux guest

Set up OpenSSH access to the guest and verify its SSH host key. For a framework-dependent package, install the .NET 10 ASP.NET Core runtime. [Install .NET on Debian](https://learn.microsoft.com/dotnet/core/install/linux-debian) · [Install .NET on Ubuntu](https://learn.microsoft.com/dotnet/core/install/linux-ubuntu-install)

From a development checkout, build the dashboard and publish the portable application.

```powershell
pnpm --dir src/Telbot.Web/ClientApp install --frozen-lockfile --ignore-scripts
pnpm --dir src/Telbot.Web/ClientApp run build
dotnet publish src/Telbot.Web -c Release -f net10.0 -p:UseAppHost=false -o src/Telbot.Web/bin/server
```

For an x64 self-contained Linux build, add `-r linux-x64 --self-contained -p:TargetFrameworks=net10.0` in place of `-p:UseAppHost=false`. Set the service's `ExecStart` to `/opt/telbot/Telbot.Web --relay-desktop --monitor` and make the executable runnable with `sudo chmod 755 /opt/telbot/Telbot.Web`. [Linux runtime dependencies](https://learn.microsoft.com/dotnet/core/install/linux)

Copy the published server directory and the service file to the guest. Replace `admin@guest-ip` with its SSH account and address.

```powershell
scp -r src/Telbot.Web/bin/server admin@guest-ip:/tmp/telbot-server
scp deploy/telbot.service admin@guest-ip:/tmp/telbot.service
```

In the guest, install the application and enable the service.

```bash
getent passwd telbot >/dev/null || sudo useradd --system --user-group --home-dir /var/lib/telbot --shell /usr/sbin/nologin telbot
sudo install -d /opt/telbot
sudo cp -a /tmp/telbot-server/. /opt/telbot/
sudo install -m 644 /tmp/telbot.service /etc/systemd/system/telbot.service
sudo systemctl daemon-reload
sudo systemctl enable --now telbot
```

## Connect Windows and configure alerts

On Windows, open a terminal and keep the SSH tunnel running.

```powershell
ssh -NT -o ExitOnForwardFailure=yes -o ServerAliveInterval=20 -o ServerAliveCountMax=3 -L 127.0.0.1:5280:127.0.0.1:5280 admin@guest-ip
```

Open [the tunneled dashboard](http://127.0.0.1:5280). Complete Telegram setup on the server and configure your Discord webhooks and filters. Select **Windows** on any rule that should reach the receiver. Choose **Start monitoring** after setup. On subsequent boots the service starts monitoring with the saved configuration.

From another terminal in the Windows Telbot checkout, start the receiver.

```powershell
.\start.cmd --receive-alerts
```

Keep both commands running for desktop alerts. Choose **Delivery → Test desktop alert** in the tunneled dashboard to verify the route. The receiver resumes recent alerts after a brief disconnect. The relay keeps up to 24 alerts for ten minutes, subject to a shared 24 MiB image limit. The regular dashboard history is kept separately on the server.

If you transfer an existing Telegram session, stop the original Telbot instance first. Use SSH to transfer `settings.json` and `telegram-dotnet.session` into `/var/lib/telbot` and restrict both files to the `telbot` service account. Start only the server-side monitor with that session.
