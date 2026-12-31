#!/usr/bin/env bash
#
# Tufix CP Desk — Ubuntu Linux Installer
#
# Installs Tufix CP Desk as a self-contained, loopback-only local service on
# Ubuntu. Supports building from source (.NET SDK) or running from a
# pre-published release.
#
# Safety: this application is a workflow & educational simulation. It binds to
# 127.0.0.1:5080 only and never connects to vehicle buses, OEM servers, or
# external providers. It cannot unlock, adapt, or code real modules.
#
# Usage:
#   curl -fsSL https://raw.githubusercontent.com/biznawork25-cyber/Tufix-cp/main/install-ubuntu.sh | bash
#   or:
#   bash install-ubuntu.sh [--from-source | --from-release VERSION]
#
set -euo pipefail

APP_NAME="tufixcp"
APP_DIR="/opt/${APP_NAME}"
USER_DATA_DIR="${HOME}/.local/share/TufixCP"
SERVICE_FILE="${HOME}/.config/systemd/user/tufixcp.service"
PORT="5080"
BIND_ADDR="127.0.0.1"
REPO="https://github.com/biznawork25-cyber/Tufix-cp.git"
DOTNET_VERSION="9.0.x"

FROM_SOURCE=0
RELEASE_VERSION=""

log()  { printf '[tufixcp-install] %s\n' "$*"; }
warn() { printf '[tufixcp-install][warn] %s\n' "$*" >&2; }
err()  { printf '[tufixcp-install][error] %s\n' "$*" >&2; exit 1; }

usage() {
    cat <<EOF
Usage: $0 [--from-source | --from-release VERSION] [--help]

Options:
  --from-source        Build from source (requires .NET 9 SDK or installs it)
  --from-release V     Download a published release asset (not yet implemented)
  --help               Show this help

Default: --from-source
EOF
    exit 0
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --from-source) FROM_SOURCE=1; shift ;;
        --from-release) RELEASE_VERSION="${2:-}"; shift 2 ;;
        --help|-h) usage ;;
        *) err "Unknown option: $1" ;;
    esac
done

# ----------------------------------------------------------------
# 1. Prerequisites
# ----------------------------------------------------------------
if [[ "$EUID" -eq 0 ]]; then
    err "Do not run this script as root. It uses sudo only when needed."
fi

if ! command -v sudo >/dev/null 2>&1; then
    err "sudo is required but not installed. Install it and re-run."
fi

if [[ ! -f /etc/os-release ]] || ! grep -qi 'ID=ubuntu\|ID_LIKE=ubuntu' /etc/os-release; then
    warn "This script targets Ubuntu. Continuing anyway on $(grep '^PRETTY_NAME=' /etc/os-release | cut -d= -f2 | tr -d '"')."
fi

UBUNTU_VERSION=$(grep '^VERSION_ID=' /etc/os-release | cut -d= -f2 | tr -d '"' || echo "unknown")
log "Detected Ubuntu ${UBUNTU_VERSION} as user $(whoami)"

# ----------------------------------------------------------------
# 2. .NET 9 SDK (from source only)
# ----------------------------------------------------------------
ensure_dotnet_sdk() {
    if command -v dotnet >/dev/null 2>&1; then
        local ver
        ver=$(dotnet --version 2>/dev/null || echo "unknown")
        log ".NET SDK already installed: ${ver}"
        return 0
    fi

    log ".NET 9 SDK not found. Installing from Microsoft package feed..."
    sudo apt-get update -y
    sudo apt-get install -y curl gnupg apt-transport-https

    # Microsoft package repository for Ubuntu
    local ubuntu_codename
    ubuntu_codename=$(grep '^VERSION_CODENAME=' /etc/os-release | cut -d= -f2 | tr -d '"')
    if [[ -z "$ubuntu_codename" ]]; then
        err "Could not detect Ubuntu codename. Install .NET 9 SDK manually."
    fi

    curl -fsSL https://packages.microsoft.com/config/ubuntu/${UBUNTU_VERSION}/packages-microsoft-prod.deb \
        -o /tmp/packages-microsoft-prod.deb
    sudo dpkg -i /tmp/packages-microsoft-prod.deb || true
    sudo apt-get update -y
    sudo apt-get install -y dotnet-sdk-9.0 aspnetcore-runtime-9.0

    if ! command -v dotnet >/dev/null 2>&1; then
        err ".NET 9 SDK installation failed. Install manually and re-run."
    fi
    log ".NET SDK installed: $(dotnet --version)"
}

# ----------------------------------------------------------------
# 3. Clone or update repository
# ----------------------------------------------------------------
WORK_DIR="${HOME}/Tufix-cp"
if [[ "$FROM_SOURCE" -eq 1 ]]; then
    ensure_dotnet_sdk

    if [[ -d "${WORK_DIR}/.git" ]]; then
        log "Existing Tufix-cp checkout found at ${WORK_DIR}; updating..."
        git -C "${WORK_DIR}" pull --ff-only
    else
        log "Cloning Tufix-cp repository to ${WORK_DIR}..."
        git clone "${REPO}" "${WORK_DIR}"
    fi

    cd "${WORK_DIR}"

    log "Publishing self-contained linux-x64 single-file executable..."
    dotnet publish TufixCp.csproj -c Release -r linux-x64 --self-contained true \
        /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true

    PUBLISH_DIR="${WORK_DIR}/bin/Release/net9.0/linux-x64/publish"
else
    err "--from-release is not yet implemented. Use --from-source."
fi

if [[ ! -x "${PUBLISH_DIR}/TufixCp" ]]; then
    err "Publish output not found at ${PUBLISH_DIR}/TufixCp"
fi

# ----------------------------------------------------------------
# 4. Install program files
# ----------------------------------------------------------------
log "Installing program files to ${APP_DIR}..."
sudo install -d -m 0755 "${APP_DIR}"
sudo cp -a "${PUBLISH_DIR}/." "${APP_DIR}/"
sudo chmod 0755 "${APP_DIR}/TufixCp"
sudo chown -R "$(whoami):$(whoami)" "${APP_DIR}"

log "Program installed at ${APP_DIR}/TufixCp"

# ----------------------------------------------------------------
# 5. Create data directories
# ----------------------------------------------------------------
install -d -m 0700 "${USER_DATA_DIR}"
log "Data directory: ${USER_DATA_DIR}"

# ----------------------------------------------------------------
# 6. systemd user service
# ----------------------------------------------------------------
install -d -m 0700 "${HOME}/.config/systemd/user"

cat > "${SERVICE_FILE}" <<UNIT
[Unit]
Description=Tufix CP Desk — local component-protection workspace
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
ExecStart=${APP_DIR}/TufixCp
WorkingDirectory=${APP_DIR}
Environment=ASPNETCORE_URLS=http://${BIND_ADDR}:${PORT}
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
Restart=on-failure
RestartSec=5

NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=full
ReadWritePaths=%h/.local/share/TufixCP

[Install]
WantedBy=default.target
UNIT

log "systemd user service written to ${SERVICE_FILE}"

# Enable lingering so the service starts at boot (before login)
if command -v loginctl >/dev/null 2>&1; then
    sudo loginctl enable-linger "$(whoami)" 2>/dev/null || warn "Could not enable user lingering (service starts at login instead of boot)"
fi

systemctl --user daemon-reload
systemctl --user enable --now tufixcp.service

# ----------------------------------------------------------------
# 7. Wait for service and report
# ----------------------------------------------------------------
log "Waiting for Tufix CP Desk to start on http://${BIND_ADDR}:${PORT}..."
for i in $(seq 1 30); do
    if curl -sf "http://${BIND_ADDR}:${PORT}/api/health" >/dev/null 2>&1; then
        log "Tufix CP Desk is running at http://${BIND_ADDR}:${PORT}"
        break
    fi
    sleep 1
done

cat <<EOF

================================================================
  Tufix CP Desk — Ubuntu install complete
================================================================

  Program:     ${APP_DIR}/TufixCp
  URL:         http://${BIND_ADDR}:${PORT}
  Data dir:    ${USER_DATA_DIR}
  Service:     systemctl --user {start|stop|status|restart} tufixcp.service
  Logs:        journalctl --user -u tufixcp.service -f

  First run:   Open http://${BIND_ADDR}:${PORT} in a browser and use the
               one-time setup code printed in the service log:
               journalctl --user -u tufixcp.service -n 40 --no-pager

  Safety:      Loopback only (127.0.0.1:${PORT}). Do not expose port ${PORT}
               beyond this machine. This is a simulation/workflow tool — it
               does not connect to real vehicles or OEM servers.

================================================================

EOF
