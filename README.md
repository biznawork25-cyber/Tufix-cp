# Tufix CP Desk

Tufix CP Desk is a cross-platform local service-administration app for organizing legitimate component-replacement work. It provides individual accounts, role-based access, vehicle and module records, staged work orders, ownership-evidence checklists, independent approvals, provider-referral records, and an attributable audit trail.

## What it does

- Keeps a local inventory of vehicle references using **only the last four VIN characters**.
- Tracks modules using an inventory suffix, category, and optional demo vehicle binding.
- Provides administrator, technician, and reviewer roles, with server-side authorization checks.
- Stores salted PBKDF2 password hashes, supports account disablement, requires 14-character passwords, and applies a temporary sign-in lockout after repeated failures.
- Records repair work through compatibility assessment, ownership review, independent referral approval, referral recording, and closure.
- Prevents an ownership submitter from reviewing their own case and requires a different reviewer to approve the referral.
- Captures a minimal evidence checklist and a masked reference suffix; it does not upload or retain identity or registration documents.
- Records account, evidence, referral, and workflow events with the acting username.
- Simulates a match or restricted-mode outcome by comparing demo record IDs.
- Uses a one-time first-run administrator setup code and an eight-hour, HTTP-only browser session.
- Stores records in a JSON file in the current user's application-data directory.

## Important safety and privacy boundaries

This is a workflow application and educational simulation, **not an automotive diagnostic or adaptation tool**. It does not connect to CAN, LIN, FlexRay, J2534, ODIS, OEM servers, or any vehicle; it does not send ECU commands; and it cannot unlock, adapt, code, or change a real module. The simulator compares ordinary local record IDs. It does not implement a production cryptographic protocol or store anti-theft keys, OEM credentials, plaintext account passwords, full VINs, or full module serial numbers. Account passwords are stored as salted PBKDF2 hashes.

Use the app only with information you are authorized to handle. Keep customer names, full VINs, document images, security data, and credentials out of its records. The evidence checklist records a technician's attestation; it does **not** establish identity or legal ownership. The local JSON data file is **not encrypted**; protect the operating-system account and device that hold it. The app binds to loopback (`localhost`) and is not designed to be exposed to a LAN, reverse proxy, or the public internet.

This is not a certified production identity-verification, compliance, or case-management platform. It has no centralized identity provider, MFA, encrypted database, secure document vault, backups, or OEM integration. Before an actual repair business deploys it, conduct a security/privacy review and add appropriate managed hosting, encryption, backup, access recovery, and legal/process controls. For real module replacement or adaptation, use the vehicle manufacturer's authorized procedures and provider.

## Requirements

- .NET 8 SDK
- A modern browser

No third-party NuGet or JavaScript packages are required.

## Install as a browser app

The interface can be installed as a Progressive Web App (PWA) from a supported browser when served over HTTPS. Browsers treat `localhost` as a secure context for local development. Chromium-based browsers show an **Install app** button when installation is available; on iPhone or iPad, use the browser's **Add to Home Screen** option.

This is an installable web app, not a native App Store or Play Store application. The app shell can load offline, but signing in and working with records still requires the server. API responses and session data are never cached by the service worker.

## Run locally

From this directory:

```powershell
dotnet run --no-launch-profile
```

Open [http://localhost:5080](http://localhost:5080). On first run, copy the one-time administrator setup code printed in the terminal and create the initial administrator account. The code is valid only for that first setup. The administrator can then create individual technician and reviewer accounts; users should change their temporary password after signing in. Keep the terminal open while using the app.

The app binds only to the loopback interface on port `5080`. Stop it with `Ctrl+C`.

The local address makes PWA installation available for testing, but it does not publish the app to the internet or make it available to other devices.

`dotnet run` requires the .NET 8 ASP.NET Core runtime. To create a self-contained executable that does not require that runtime to be preinstalled, publish for your platform and launch the generated app:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true
.\bin\Release\net8.0\win-x64\publish\TufixCp.exe
```

For other platforms, use a matching runtime identifier (for example `linux-x64`, `osx-x64`, or `osx-arm64`) and run the generated app from `bin/Release/net8.0/<RID>/publish/`.

## Data location

The JSON database is stored under the operating system's per-user application data folder, in `TufixCP/data.json`:

- Windows: `%LOCALAPPDATA%\TufixCP\data.json`
- macOS: `~/Library/Application Support/TufixCP/data.json`
- Linux: `~/.local/share/TufixCP/data.json`

Back up this file only to a location you control. The application does not provide cloud sync or encrypted backups.

## Main screens

- **Overview:** record counts, recent work orders, and safety boundaries.
- **Vehicles:** shop labels, make/model/year, and masked VIN suffixes.
- **Modules:** module category, inventory suffix, and a simulated identity binding.
- **Work orders:** repair tracking through server-gated compatibility, ownership, approval, referral, and closure stages.
- **Ownership review:** evidence checklist submission and separate reviewer decision.
- **Team accounts:** administrator-managed users, roles, and disablement.
- **Provider referrals:** records an independently approved referral; does not contact the provider.
- **Handshake simulator:** local match/mismatch examples, with no vehicle communication.
- **Audit trail:** recent actions attributed to their signed-in user.

## Role and approval flow

1. A technician or administrator creates the vehicle, module, and work order.
2. The technician records a compatibility finding. An incompatible finding blocks the order.
3. For a compatible item, the technician submits the ownership checklist and masked reference.
4. A reviewer or administrator other than the submitter rechecks the checklist and approves or rejects the case.
5. A different reviewer or administrator approves the referral; neither the work-order creator nor ownership reviewer may provide this approval.
6. A technician or administrator records the authorized provider referral using a masked reference. A reviewer or administrator may close the referred order.

These are administrative attestations only; the app does not validate documents or determine legal ownership.
