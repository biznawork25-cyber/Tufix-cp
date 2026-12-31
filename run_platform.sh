#!/usr/bin/env bash
#
# Convenience runner for the Tufix CP Desk Automation Platform.
#
# Usage:
#   ./run_platform.sh setup
#   ./run_platform.sh health
#   ./run_platform.sh workflow --actor admin --vin-suffix A1B2
#   ./run_platform.sh state
#   ./run_platform.sh audit --actor admin
#
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PLATFORM_DIR="${SCRIPT_DIR}/tufixcp_automation"

# Activate venv if present
if [[ -x "${PLATFORM_DIR}/.venv/bin/python" ]]; then
    export PATH="${PLATFORM_DIR}/.venv/bin:$PATH"
fi

exec python3 -m tufixcp_automation.platform "$@"
