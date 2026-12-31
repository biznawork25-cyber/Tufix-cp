# Tufix CP Desk — Linux OS Program Specification

**Program:** Tufix CP Desk (TufixCp)
**Version:** 2.0.0
**Platform:** Linux (self-contained .NET 9 single-file executable)
**Interface:** Local web workspace, `http://localhost:5080` (loopback only)
**Mode:** Simulation — no vehicle bus, OEM server, or ECU connectivity

---

## 1. Purpose

Tufix CP Desk is a local service-administration application for organizing legitimate
component-replacement work. It keeps a local inventory of vehicles and modules, tracks
staged work orders through compatibility, ownership, referral, and closure stages,
maintains role-based accounts (administrator / technician / reviewer), and keeps an
attributable audit trail.

This specification covers deployment and operation of the program on a Linux operating
system: system requirements, build, installation, configuration, runtime operation,
security boundaries, data locations, backup, upgrade, and removal.

> **Safety boundary:** this is a workflow and educational simulation, not an automotive
> diagnostic or adaptation tool. It does not connect to CAN, LIN, FlexRay, J2534, ODIS,
> OEM servers, or any vehicle; it cannot unlock, adapt, code, or change a real module.
> The local JSON data file is not encrypted. Protect the operating-system account and
> device that hold it.

### Component Protection context (Linux deployment)

Tufix CP Desk simulates **Component Protection (CP)** concepts at the workflow level.
CP is a factory anti-theft system that cryptographically locks electronic control
modules to a specific vehicle's VIN and central gateway (pioneered by the Volkswagen
Group and used by manufacturers such as Mercedes-Benz). The Linux build of Tufix CP
Desk models the *record-keeping and staging* side of legitimate component replacement
— vehicle/module inventory, compatibility assessment, ownership review, independent
referral approval, provider-referral recording, closure, and an attributable audit
trail.

On Linux, the simulator compares local record IDs only. It does not connect to any
vehicle bus, gateway, or OEM server, does not implement a production cryptographic
protocol, and stores no anti-theft keys or OEM credentials. See
`docs/COMPONENT_PROTECTION_REFERENCE.md` for the full CP technical reference.

---

## 2. Supported platforms

| Item | Specification |
|---|---|
| Target framework | .NET 9 (`net9.0`) |
| Runtime identifier | `linux-x64` (x86-64) |
| Publish mode | Self-contained, single file (`PublishSingleFile`, `SelfContained true`) |
| Distributions | glibc-based Linux: Ubuntu 22.04+, Debian 12+, RHEL 9+, Fedora 40+, openSUSE, Arch |
| Architecture | amd64 / x86-64 only |
| User mode | Runs as an unprivileged standard user (no root required after install) |

The `.csproj` declares `RuntimeIdentifiers` as `win-x64;linux-x64;osx-x64;osx-arm64`, so a
Linux build requires no project change.

---

## 3. System requirements

| Resource | Minimum | Recommended |
|---|---|---|
| CPU | 1 core, x86-64 | 2+ cores |
| RAM | 512 MB | 1 GB |
| Disk (installed app) | ~150 MB self-contained publish | 500 MB with backups |
| Disk (data) | Data file grows with use; allow at least 1 GB | — |
| Network | Loopback interface only | — |
| Display | Any modern browser (PWA-capable optional) | Chromium/Firefox |

To build from source you additionally need the **.NET 9 SDK**. To run a published
self-contained executable, no .NET runtime must be preinstalled.

---

## 4. Build from source on Linux

Run from the repository root (the directory containing `TufixCp.sln`):

```bash
# Restore dependencies
dotnet restore TufixCp.sln

# Build
dotnet build TufixCp.sln -c Release

# Publish a self-contained linux-x64 single-file executable
dotnet publish TufixCp.csproj -c Release -r linux-x64 --self-contained true \
  /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
```

Output is produced under:

```
bin/Release/net9.0/linux-x64/publish/
```

and contains the executable `TufixCp` (no extension). Copy that folder to the install
location in section 5.

To run directly from source without publishing:

```bash
dotnet run --project TufixCp.csproj -c Release --no-launch-profile
```

The program prints its listening address, data-file path, simulation-journal path, and
(any first-run) setup code to the terminal.

---

## 5. Installation on Linux

### Recommended layout

| Path | Purpose |
|---|---|
| `/opt/tufixcp/` | Program files (self-contained publish output) |
| `/opt/tufixcp/TufixCp` | Executable |
| `~/.local/share/TufixCP/data.json` | Local JSON record store |
| `~/.local/share/TufixCP/simulation/` | Simulation journal snapshots |
| `~/.config/systemd/user/tufixcp.service` | User systemd unit |
| `~/.local/share/tufixcp/` | Rotated logs (optional, if journald unavailable) |

### Install the program files

```bash
sudo install -d -m 0755 /opt/tufixcp
cp -a bin/Release/net9.0/linux-x64/publish/. /opt/tufixcp/
chmod 0755 /opt/tufixcp/TufixCp
chown -R $USER:$USER /opt/tufixcp
```

### systemd user service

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
# Loopback-only listener; no LAN exposure by design.
Environment=ASPNETCORE_URLS=http://127.0.0.1:5080
Environment=ASPNETCORE_ENVIRONMENT=Production
# Data and simulation directories follow XDG on Linux:
#   ~/.local/share/TufixCP/data.json
#   ~/.local/share/TufixCP/simulation/
Environment=DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
Restart=on-failure
RestartSec=5

# Hardening (user service; adjust if your distro supports these directives)
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full
ReadWritePaths=%h/.local/share/TufixCP %h/.cache

[Install]
WantedBy=default.target
```

Enable and start:

```bash
systemctl --user daemon-reload
systemctl --user enable --now tufixcp.service
systemctl --user status tufixcp.service
journalctl --user -u tufixcp.service -f
```

Stop with `systemctl --user stop tufixcp.service`.

#### Ubuntu one-line installer

A complete Ubuntu installer is provided at `install-ubuntu.sh`. It handles the .NET 9 SDK, builds from source, installs to `/opt/tufixcp`, creates the systemd user service, enables user lingering for boot auto-start, and starts the app:

```bash
curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh | bash
```

Or download and inspect first:

```bash
curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh -o install-ubuntu.sh
chmod +x install-ubuntu.sh
bash install-ubuntu.sh --from-source
```

The installer supports Ubuntu 22.04 through 26.04 LTS. It installs the app as a loopback-only local service on `http://127.0.0.1:5080`.

### Firewall

The program binds only to the loopback interface (`127.0.0.1`, port `5080`). It is **not**
designed to be exposed to a LAN, reverse proxy, or the public internet. Do not open port
5080 in `ufw`, `firewalld`, or `nftables` for external access. If your distribution's
loopback policy blocks local services, allow loopback only:

```bash
# ufw example — loopback only, no external ports
sudo ufw allow in on lo from 127.0.0.1 to 127.0.0.1 port 5080
```

---

## 6. Configuration

Configuration files are read from the publish directory next to the executable:

- `appsettings.json` — base configuration
- `appsettings.Development.json` — overrides when `ASPNETCORE_ENVIRONMENT=Development`

Common overrides via environment variables (read by the .NET host):

| Variable | Example | Meaning |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` | Enables/disables Swagger UI and developer features |
| `ASPNETCORE_URLS` | `http://127.0.0.1:5080` | Listening address (hard-coded loopback in Program.cs) |
| `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT` | `1` | Invariant globalization (matches publish settings) |

The program is not configured through environment variables for data paths; data locations
follow the OS per-user application-data conventions:

- Linux: `~/.local/share/TufixCP/data.json`
- Simulation journal: `~/.local/share/TufixCP/simulation/`

---

### User interface language (i18n)

The web interface supports multiple languages. A **Language** selector appears in the
top-right of the app header after sign-in. The chosen language is persisted in
`localStorage` and survives reloads. Supported languages include English, Spanish,
French, German, Portuguese, Italian, Dutch, and Polish.

Translations cover interface strings only; they do not enable any real vehicle
connectivity, OEM access, or component unlocking. This application remains a
simulation and workflow tool.

---

## 7. First-run bootstrap

On the first start, no administrator account exists. The program prints a **one-time
administrator setup code** to the terminal (and to the user's journal under systemd):

```
FIRST-RUN SETUP CODE (one-time, invalidated on use):
    <base64url code>
```

Open `http://localhost:5080` in a browser, enter the setup code, and create the initial
administrator account (min. 14-character passcode). The code is invalidated after use.
Thereafter, sign in with individual accounts. The administrator can create technician and
reviewer accounts.

---

## 8. Runtime operation

### Start / stop / status

```bash
systemctl --user start tufixcp.service
systemctl --user stop tufixcp.service
systemctl --user restart tufixcp.service
systemctl --user status tufixcp.service
journalctl --user -u tufixcp.service --since today
```

### Foreground run (testing)

```bash
/opt/tufixcp/TufixCp
```

Stop with `Ctrl+C`. The terminal shows the listening address, data paths, and startup
events.

### Health check

```bash
curl -s http://127.0.0.1:5080/api/health
```

Returns `200 OK` when the service is running. All other API routes require a valid
session cookie (`tufix-session`, HTTP-only, 8-hour lifetime) except the public auth,
setup-status, bootstrap, logout, and health routes.

### Browser access

Open `http://localhost:5080`. The interface can be installed as a PWA from a supported
browser (Chromium: **Install app**; iOS/iPadOS: **Add to Home Screen**). `localhost` is
treated as a secure context by browsers.

---

## 9. Security model (Linux deployment)

| Control | Implementation |
|---|---|
| Network binding | Loopback `127.0.0.1:5080` only (Kestrel `ListenLocalhost`) |
| Session auth | HTTP-only `tufix-session` cookie, 8-hour lifetime |
| CSRF | Origin check on mutating API requests |
| Passwords | Salted PBKDF2 hashes; min. 14 characters; lockout after repeated failures |
| Authorization | Server-side role checks (administrator / technician / reviewer) |
| Response headers | CSP, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `no-store`, referrer policy |
| Data at rest | JSON file, **not encrypted** — protect via OS account permissions and device encryption |
| Privileges | Run as unprivileged user; systemd `NoNewPrivileges=true`, `PrivateTmp=true` |

### Important deployment rules

1. **Never** bind to a LAN address or expose port 5080 beyond loopback.
2. **Never** store customer names, full VINs, document images, security data, or
   credentials in records — only the last four VIN characters and masked references.
3. Back up `~/.local/share/TufixCP/data.json` only to a location you control; there is
   no cloud sync or encrypted backup built in.
4. The simulator compares local record IDs only. It does not implement a production
   cryptographic protocol or store anti-theft keys or OEM credentials.

---

## 10. File locations on Linux

| Item | Path |
|---|---|
| Executable | `/opt/tufixcp/TufixCp` |
| Program directory | `/opt/tufixcp/` |
| Record store | `~/.local/share/TufixCP/data.json` |
| Simulation journal | `~/.local/share/TufixCP/simulation/` |
| systemd unit | `~/.config/systemd/user/tufixcp.service` |
| Logs | `journalctl --user -u tufixcp.service` |

---

## 11. Backup and restore

```bash
# Stop the service
systemctl --user stop tufixcp.service

# Back up the data file and simulation journal
cp ~/.local/share/TufixCP/data.json ~/tufixcp-backup-$(date +%F).json
cp -a ~/.local/share/TufixCP/simulation ~/tufixcp-sim-backup-$(date +%F)

# Restore (replace the live files with your backup copy, then restart)
cp ~/tufixcp-backup-YYYY-MM-DD.json ~/.local/share/TufixCP/data.json
systemctl --user start tufixcp.service
```

The application does not provide backups; schedule file-level backups of the data file
and simulation journal yourself.

---

## 12. Upgrade

1. Download/build the new release into a fresh publish folder.
2. `systemctl --user stop tufixcp.service`
3. Replace `/opt/tufixcp/` contents with the new publish output (keep `data.json` and
   `simulation/` outside the program directory so they survive the replace).
4. `systemctl --user start tufixcp.service`
5. Verify `http://localhost:5080/api/health` and sign in.

---

## 13. Uninstall

```bash
systemctl --user stop tufixcp.service
systemctl --user disable tufixcp.service
rm ~/.config/systemd/user/tufixcp.service
systemctl --user daemon-reload
sudo rm -rf /opt/tufixcp
# Remove user data only if you no longer need it:
# rm -rf ~/.local/share/TufixCP
```

---

## 14. Troubleshooting

| Symptom | Likely cause | Action |
|---|---|---|
| `command not found: dotnet` | .NET 9 SDK not installed | Install the .NET 9 SDK or run the self-contained publish output instead |
| Port 5080 already in use | Another instance running | Stop the existing instance/service, then retry |
| Browser cannot connect | Service not running or bound elsewhere | Check `systemctl --user status` and `journalctl`; confirm loopback binding |
| No setup code shown | Administrator already exists | Sign in with an existing account, or reset via the data file |
| Permission denied on `data.json` | Wrong file owner | `chown $USER:$USER ~/.local/share/TufixCP/data.json` |
| Service fails after upgrade | Stale native assets in publish folder | Republish cleanly into a new folder and replace `/opt/tufixcp/` contents |

Logs: `journalctl --user -u tufixcp.service -n 100 --no-pager`

---

## 15. Compatibility note

Published runtime identifiers in `TufixCp.csproj`: `win-x64;linux-x64;osx-x64;osx-arm64`.
This Linux specification targets `linux-x64`. The ARM64 Linux build is not covered by
this specification; use matching runtime identifiers (`linux-arm64` after adding it to the
project) if required.

---

*End of specification.* Tufix CP Desk v2.0.0 — simulation workspace, local only.