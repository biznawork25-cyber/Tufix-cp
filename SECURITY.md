# Security Policy — Tufix CP Desk

## Honest security model

**No system is impenetrable.** Tufix CP Desk is designed with defense-in-depth controls
that reduce risk, but it cannot and does not claim to be invulnerable to every
conceivable threat — rational or otherwise. Treat it as a **local simulation and
workflow tool**, not as a hardened production security appliance.

## Intended trust boundary

- **Loopback only.** The service binds strictly to `127.0.0.1:5080` (Kestrel
  `ListenLocalhost`). It is not designed to be exposed to a LAN, reverse proxy,
  or the public internet.
- **Local trust.** All users of the machine can potentially reach the loopback
  service. Protect the operating-system account and device.
- **No vehicle/OEM connectivity.** The app cannot unlock, adapt, code, or
  communicate with real modules, CAN buses, OEM servers, or any vehicle.

## Controls in place (defense in depth)

| Control | Implementation |
|---|---|
| Network binding | Loopback `127.0.0.1:5080` only |
| Session auth | HTTP-only, SameSite=Strict `tufix-session` cookie, 8-hour lifetime, no sliding expiration |
| CSRF | Origin header check on all mutating API requests |
| Rate limiting | Per-IP, per-endpoint sliding-window limiter on auth endpoints (login, bootstrap, password change) |
| Request timeout | 30-second guard on every request |
| Passwords | Salted PBKDF2-SHA256 (100k iterations), 14–128 char requirement, account lockout after repeated failures |
| Authorization | Server-side role checks (Administrator / Technician / Reviewer); Separation of Duties enforced in the workflow engine |
| Response headers | CSP, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Cache-Control: no-store`, `Permissions-Policy`, `Cross-Origin-Embedder-Policy`, `Cross-Origin-Opener-Policy` |
| Logging | Structured Serilog request logging with levels; console + rolling file |
| Privileges | Designed to run as an unprivileged user; Dockerfile uses a non-root user |
| Data at rest | JSON file in per-user app-data directory, **not encrypted** |

## What is NOT protected / out of scope

- Encryption of `data.json` at rest (protect via OS file permissions and device encryption)
- Network exposure beyond loopback (do not open port 5080 externally)
- Multi-factor authentication, SSO, or centralized identity
- Encrypted backups or cloud sync
- Protection against a compromised host OS or local malware
- Real automotive diagnostic/adaptation functionality

## Reporting security concerns

If you discover a security issue, please contact the repository owner via GitHub
issues (public) or email `biznawork25@gmail.com`. Do not submit exploitable
details in public issues if the issue is not yet patched.

## Deployment hardening recommendations

1. Run as a dedicated unprivileged OS user (systemd user service or Docker `USER`).
2. Keep the host OS patched and use full-disk encryption.
3. Back up `~/.local/share/TufixCP/data.json` to a location you control.
4. Never bind to or proxy port 5080 beyond `127.0.0.1`.
5. Review logs regularly via `journalctl --user -u tufixcp.service` or the `logs/` directory.

## Maintenance

Security-relevant dependencies are tracked in `TufixCp.csproj`. The CI pipeline
builds with warnings-as-errors and runs the xUnit test suite on every push.
