# Tufix CP Desk — Homelab Setup (Linux PC)

**Goal:** Run Tufix CP Desk as a persistent, auto-starting local service on your Linux PC (homelab), accessible only at `http://localhost:5080`.

> **Safety boundary (from the project README):** Tufix CP Desk binds to loopback only and is **not** designed to be exposed to a LAN, reverse proxy, or the public internet. Do **not** open port 5080 beyond `127.0.0.1`, do not port-forward it, and do not put it behind a public reverse proxy. It is a simulation/workflow tool, not a production service.

## Quick install (Ubuntu)

A one-line installer is provided at `install-ubuntu.sh`. It handles the .NET 9 SDK, builds from source, installs to `/opt/tufixcp`, creates the systemd user service, enables boot auto-start via user lingering, and starts the app:

```bash
curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh | bash
```

Or download and run manually:

```bash
curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh -o install-ubuntu.sh
chmod +x install-ubuntu.sh
bash install-ubuntu.sh --from-source
```

### Component Protection context (homelab)

Tufix CP Desk simulates **Component Protection (CP)** concepts at the workflow level.
CP is a factory anti-theft system that cryptographically locks electronic control
modules to a specific vehicle's VIN and central gateway. The homelab instance models
the *record-keeping and staging* side of legitimate component replacement — vehicle and
module inventory, staged work orders, compatibility assessment, ownership review,
independent referral approval, provider-referral recording, closure, and an attributable
audit trail.

On this Linux PC the simulator compares local record IDs only. It does not connect to
any vehicle bus, gateway, or OEM server, does not implement a production cryptographic
protocol, and stores no anti-theft keys or OEM credentials. See
`docs/COMPONENT_PROTECTION_REFERENCE.md` for the full CP technical reference.

---

## 1. Prerequisites

On your Linux PC:

```bash
# Option A: .NET 9 SDK (to build from source)
# Option B: nothing — run the self-contained publish output (no runtime install needed)

# Verify .NET 9 (optional)
dotnet --version
```

---

## 2. Install the program

From the repository root:

```bash
# Build + publish a self-contained linux-x64 single-file executable
dotnet publish TufixCp.csproj -c Release -r linux-x64 --self-contained true \
  /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true

# Install to /opt/tufixcp
sudo install -d -m 0755 /opt/tufixcp
cp -a bin/Release/net9.0/linux-x64/publish/. /opt/tufixcp/
chmod 0755 /opt/tufixcp/TufixCp
sudo chown -R $USER:$USER /opt/tufixcp
```

The app will store data at:
- Records: `~/.local/share/TufixCP/data.json`
- Simulation journal: `~/.local/share/TufixCP/simulation/`

---

## 3. systemd user service (auto-starts on login)

Enable user-service lingering so the app starts when the PC boots (not just when you log in manually):

```bash
sudo loginctl enable-linger $USER
```

Create `~/.config/systemd/user/tufixcp.service`:

```ini
[Unit]
Description=Tufix CP Desk — local component-protection workspace
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
ExecStart=/opt/tufixcp/TufixCp
WorkingDirectory=/opt/tufixcp
Environment=ASPNETCORE_URLS=http://127.0.0.1:5080
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
Restart=on-failure
RestartSec=5

# Hardening
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full
ReadWritePaths=%h/.local/share/TufixCP

[Install]
WantedBy=default.target
```

Enable and start:

```bash
systemctl --user daemon-reload
systemctl --user enable --now tufixcp.service
systemctl --user status tufixcp.service
```

View logs:

```bash
journalctl --user -u tufixcp.service -f
```

---

## 4. First-run bootstrap

Watch the service log for the one-time setup code:

```bash
journalctl --user -u tufixcp.service -n 50 --no-pager
```

Look for:

```
FIRST-RUN SETUP CODE (one-time, invalidated on use):
    <base64url code>
```

Open a browser on this PC to `http://localhost:5080`, enter the setup code, and create the initial administrator account (passcode min. 14 characters). Thereafter, sign in with individual accounts.

---

### Interface language (i18n)

After signing in, a **Language** selector appears in the top-right of the app header.
Choose from English, Spanish, French, German, Portuguese, Italian, Dutch, or Polish.
Your choice is saved in browser storage and persists across reloads. Translations cover
interface strings only; this remains a simulation/workflow tool with no real vehicle
connectivity.

---

## 5. Automated backups (systemd timer)

Back up `data.json` daily. Create `~/.config/systemd/user/tufixcp-backup.service`:

```ini
[Unit]
Description=Back up Tufix CP Desk data file

[Service]
Type=oneshot
ExecStart=/bin/bash -c 'cp ~/.local/share/TufixCP/data.json ~/.local/share/tufixcp/backups/data-$(date +%F-%H%M).json && mkdir -p ~/.local/share/tufixcp/backups'
```

Create `~/.config/systemd/user/tufixcp-backup.timer`:

```ini
[Unit]
Description=Daily Tufix CP Desk backup

[Timer]
OnCalendar=daily
Persistent=true

[Install]
WantedBy=timers.target
```

```bash
mkdir -p ~/.local/share/tufixcp/backups
systemctl --user daemon-reload
systemctl --user enable --now tufixcp-backup.timer
```

Restore: stop the service, copy a backup over `data.json`, restart.

---

## 6. Health check

```bash
curl -s http://127.0.0.1:5080/api/health
# Expect: 200 OK
```

Add to cron if you want uptime monitoring:

```bash
# crontab -e
*/5 * * * * curl -sf http://127.0.0.1:5080/api/health >/dev/null 2>&1 || systemctl --user restart tufixcp.service
```

---

## 7. Access on this PC

- Browser: `http://localhost:5080`
- The UI can be installed as a PWA (Chromium: **Install app**).
- **Loopback only** — other devices on your network cannot reach it by design.

---

## 8. Stop / restart / remove

```bash
systemctl --user stop tufixcp.service
systemctl --user restart tufixcp.service
systemctl --user disable --now tufixcp.service
rm ~/.config/systemd/user/tufixcp.service
sudo rm -rf /opt/tufixcp
# Remove data only if you no longer need it:
# rm -rf ~/.local/share/TufixCP
```

---

## 9. What NOT to do (homelab safety)

| Don't | Why |
|---|---|
| Expose port 5080 to your LAN | App binds loopback only; not hardened for network exposure |
| Port-forward 5080 on your router | No authentication for unauthenticated network access; simulation only |
| Put it behind a public reverse proxy / domain | Violates the loopback-only design; no WAF, no MFA, no encrypted data at rest |
| Store full VINs, customer names, ID scans, or credentials in records | Data file is not encrypted; only last-4 VIN suffixes and masked references |

---

*Tufix CP Desk v2.0.0 — homelab deployment, local only.*