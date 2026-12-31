# Tufix CP Desk Automation Platform

An automated platform to operate the **Tufix CP Desk** simulation app on your
Linux homelab PC. It manages the service lifecycle, automates first-run
bootstrap, drives the local API through complete component-replacement
workflows, monitors health with auto-restart, and records a defensive security
audit trail.

## What it does

| Module | Purpose |
|--------|---------|
| `service.py` | systemd user service start/stop/restart/status |
| `client.py` | HTTP client for the Tufix CP Desk REST API (cookie auth) |
| `bootstrap.py` | First-run admin setup from the journal setup code |
| `workflows.py` | End-to-end lifecycle: vehicle → module → work order → compatibility → ownership → referral → close |
| `security.py` | Defensive auth, rate limiting, audit logging, credential helpers |
| `monitor.py` | Health polling with optional auto-restart and uptime reporting |
| `platform.py` | Top-level orchestrator + CLI |

## Safety boundary

Tufix CP Desk is a **workflow and educational simulation** — not a real
automotive tool. This platform operates the local simulation app only
(`http://127.0.0.1:5080`). It does **not** connect to vehicle buses (CAN,
LIN, FlexRay, J2534), OEM servers, or external providers. It cannot unlock,
adapt, code, or change real modules, and it does not implement automotive
anti-theft or immobilizer systems.

## Quick start

### 1. Install dependencies

```bash
cd tufixcp_automation
python3 -m venv .venv
source .venv/bin/activate
pip install -r requirements.txt
```

### 2. Make sure Tufix CP Desk is running

Use the Ubuntu installer or the systemd user service:

```bash
systemctl --user start tufixcp.service
systemctl --user status tufixcp.service
```

The app must be reachable at `http://127.0.0.1:5080`.

### 3. Run platform setup (service + bootstrap admin)

```bash
python3 -m tufixcp_automation.platform setup
```

This ensures the service is running, detects the one-time setup code from the
journal, creates the administrator account, and signs in.

### 4. Run a full lifecycle workflow

```bash
python3 -m tufixcp_automation.platform workflow --actor admin \
  --vin-suffix A1B2 --make Volkswagen --model Golf --year 2024
```

This drives the app through: create vehicle → create module → create work
order → compatibility → ownership submission → independent review → referral
approval → record referral → close. All separation-of-duties rules are enforced
by the backend.

### 5. Check health

```bash
python3 -m tufixcp_automation.platform health
```

### 6. View full application state

```bash
python3 -m tufixcp_automation.platform state
```

### 7. View platform audit log

```bash
python3 -m tufixcp_automation.platform audit --actor admin
```

## Configuration

Copy `config.py` defaults or create a `config.yaml` next to the platform:

```yaml
base_url: "http://127.0.0.1:5080"
admin_username: "tufix-admin"
admin_password: "ChangeMe-2026!"
health_check_interval: 30
default_vehicle_make: "Volkswagen"
default_vehicle_model: "Golf"
default_vehicle_year: 2024
```

Or set environment variables prefixed with `TUFIXCP_`, e.g.
`TUFIXCP_BASE_URL=http://127.0.0.1:5080`.

## Monitoring with auto-restart

```python
from tufixcp_automation.platform import TufixCpPlatform

platform = TufixCpPlatform()
platform.setup()
platform.monitor.start_monitoring(auto_restart=True)
```

## Data locations

- App data: `~/.local/share/TufixCP/data.json` (unencrypted JSON — protect with
  filesystem permissions/disk encryption)
- Platform logs: `~/.local/share/tufixcp/health.log`
- Backups: `~/.local/share/tufixcp/backups/`

## Disclaimer

Not associated with or endorsed by any vehicle manufacturer. Simulation only.
For real component replacement or adaptation, use the vehicle manufacturer's
authorized procedures and provider.