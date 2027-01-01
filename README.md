# Tufix CP Desk — Ultra Modern

Tufix CP Desk is a cross-platform local service-administration app for organizing legitimate component-replacement work. It provides individual accounts, role-based access, vehicle and module records, staged work orders, ownership-evidence checklists, independent approvals, provider-referral records, and an attributable audit trail — served through a modern, responsive web workspace.

## What it does

- Keeps a local inventory of vehicle references using **only the last four VIN characters**.
- Tracks modules using an inventory suffix, category, and optional demo vehicle binding.
- Provides administrator, technician, and reviewer roles, with server-side authorization checks.
- Stores salted PBKDF2-SHA256 password hashes, supports account disablement, requires 14-character passwords, and applies a temporary sign-in lockout after repeated failures.
- Records repair work through compatibility assessment, ownership review, independent referral approval, referral recording, and closure.
- Prevents an ownership submitter from reviewing their own case and requires a different reviewer to approve the referral (Separation of Duties).
- Captures a minimal evidence checklist and a masked reference suffix; does not upload or retain identity or registration documents.
- Records account, evidence, referral, and workflow events with the acting username (immutable audit trail).
- Simulates a match or restricted-mode outcome by comparing demo record IDs.
- Uses a one-time first-run administrator setup code and an eight-hour, HTTP-only browser session.
- Stores records in a JSON file in the current user's application-data directory.
- Real-time work-order updates via SignalR (optional WebSocket hub).
- Structured logging with Serilog; OpenTelemetry traces/metrics (optional OTLP export).
- Health endpoints (`/api/health`, `/api/health/live`, `/api/health/ready`) for observability.
- Rate limiting on auth endpoints and 30-second request timeout guard (defense in depth).
- PWA installable as a standalone app; works offline for the app shell.

## Ultra-modern stack

- **.NET 9 / ASP.NET Core** minimal APIs, self-contained single-file publish
- **SignalR** real-time hub for live work-order notifications
- **Serilog** structured logging (console + rolling file)
- **OpenTelemetry** traces and metrics (OTLP exporter when `OTEL_EXPORTER_OTLP_ENDPOINT` is set)
- **Health Checks** liveness/readiness endpoints
- **Vanilla JS** frontend (zero JS framework dependencies) with strict CSP
- **PWA** manifest + service worker for offline shell and installability
- **Docker** multi-stage build (build → test → publish → distroless runtime) + docker-compose
- **GitHub Actions** CI/CD: build with warnings-as-errors, xUnit tests, publish, Docker image to GHCR

## Important safety and privacy boundaries

This is a workflow application and educational simulation, **not an automotive diagnostic or adaptation tool**. It does not connect to CAN, LIN, FlexRay, J2534, ODIS, OEM servers, or any vehicle; it does not send ECU commands; and it cannot unlock, adapt, code, or change a real module. The simulator compares ordinary local record IDs. It does not implement a production cryptographic protocol or store anti-theft keys, OEM credentials, plaintext account passwords, full VINs, or full module serial numbers. Account passwords are stored as salted PBKDF2-SHA256 hashes.

Use the app only with information you are authorized to handle. Keep customer names, full VINs, document images, security data, and credentials out of its records. The evidence checklist records a technician's attestation; it does **not** establish identity or legal ownership. The local JSON data file is **not encrypted**; protect the operating-system account and device that hold it. The app binds to loopback (`localhost`) and is not designed to be exposed to a LAN, reverse proxy, or the public internet.

This is not a certified production identity-verification, compliance, or case-management platform. It has no centralized identity provider, MFA, encrypted database, secure document vault, backups, or OEM integration. Before an actual repair business deploys it, conduct a security/privacy review and add appropriate managed hosting, encryption, backup, access recovery, and legal/process controls. For real module replacement or adaptation, use the vehicle manufacturer's authorized procedures and provider.

## Requirements

- **.NET 9 SDK** (to build from source) — or use the self-contained publish output (no runtime preinstall needed)
- A modern browser
- Docker (optional, for containerized deployment)

## Install as a browser app (PWA)

The interface can be installed as a Progressive Web App from a supported browser. Browsers treat `localhost` as a secure context for local development. Chromium-based browsers show an **Install app** button when installation is available; on iPhone or iPad, use **Add to Home Screen**.

## Run locally

From this directory:

```bash
dotnet run --project TufixCp.csproj -c Release --no-launch-profile
```

Open [http://localhost:5080](http://localhost:5080). On first run, copy the one-time administrator setup code printed in the terminal and create the initial administrator account. The code is valid only for that first setup. The administrator can then create individual technician and reviewer accounts; users should change their temporary password after signing in. Keep the terminal open while using the app.

The app binds only to the loopback interface on port `5080`. Stop it with `Ctrl+C`.

## Docker deployment

```bash
# Build and run with compose (data persisted in a named volume)
docker compose up --build

# Access from another container on the tufixcp-net network; port 5080 is NOT
# published to the host by design (loopback-only service).
```

The Dockerfile publishes a self-contained linux-x64 single-file executable into a distroless runtime image, running as a non-root user.

## Ubuntu Linux installation

A complete Ubuntu installer is provided at `install-ubuntu.sh`. It installs the .NET 9 SDK, builds from source, installs to `/opt/tufixcp`, creates the systemd user service, enables user lingering for boot auto-start, and starts the app:

```bash
curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh | bash
```

Or download and inspect first:

```bash
curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh -o install-ubuntu.sh
chmod +x install-ubuntu.sh
bash install-ubuntu.sh --from-source
```

## Data location

The JSON database is stored under the operating system's per-user application data folder, in `TufixCP/data.json`:

- Windows: `%LOCALAPPDATA%\TufixCP\data.json`
- macOS: `~/Library/Application Support/TufixCP/data.json`
- Linux: `~/.local/share/TufixCP/data.json`

Back up this file only to a location you control. The application does not provide cloud sync or encrypted backups.

## Main screens

- **Dashboard:** record counts, recent work orders, safety boundaries.
- **Vehicles:** shop labels, make/model/year, masked VIN suffixes.
- **Modules:** module category, inventory suffix, simulated identity binding.
- **Work Orders:** repair tracking through server-gated compatibility, ownership, approval, referral, and closure stages.
- **Ownership:** evidence checklist submission and separate reviewer decision.
- **Referrals:** provider-referral recording (independently approved).
- **Simulator:** local match/mismatch examples, no vehicle communication.
- **Audit:** recent actions attributed to their signed-in user.
- **Team:** administrator-managed users, roles, disablement (admin only).

## Role and approval flow

1. A technician or administrator creates the vehicle, module, and work order.
2. The technician records a compatibility finding. An incompatible finding blocks the order.
3. For a compatible item, the technician submits the ownership checklist and masked reference.
4. A reviewer or administrator other than the submitter rechecks the checklist and approves or rejects the case.
5. A different reviewer or administrator approves the referral; neither the work-order creator nor ownership reviewer may provide this approval.
6. A technician or administrator records the authorized provider referral using a masked reference. A reviewer or administrator may close the referred order.

These are administrative attestations only; the app does not validate documents or determine legal ownership.

## Security

See `SECURITY.md` for the honest security model, controls in place, what is out of scope, and deployment hardening recommendations. Report security concerns via GitHub issues or email.
