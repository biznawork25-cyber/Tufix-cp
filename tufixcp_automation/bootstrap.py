"""
Tufix CP Desk Automation Platform — Bootstrap Automation

Handles first-run setup: detects the one-time administrator setup code from the
systemd journal and creates the initial admin account. The setup code is
printed to the terminal/journal only once and is invalidated after use.

Safety: operates only on the local loopback API. No external communication.
"""

from __future__ import annotations

import re
import subprocess
from typing import Optional

from .client import TufixCpClient, TufixCpError
from .config import PlatformConfig


SETUP_CODE_PATTERN = re.compile(r"FIRST-RUN SETUP CODE[^\n]*\n\s*([A-Za-z0-9_-]+)")


def extract_setup_code_from_journal(lines: int = 80) -> Optional[str]:
    """Scan the systemd journal for the one-time setup code.

    Returns the code string, or None if not found (e.g., admin already exists).
    """
    try:
        result = subprocess.run(
            [
                "systemctl",
                "--user",
                "journalctl",
                "--user",
                "-u",
                "tufixcp.service",
                "-n",
                str(lines),
                "--no-pager",
            ],
            capture_output=True,
            text=True,
            check=False,
        )
    except FileNotFoundError:
        return None

    output = result.stdout
    match = SETUP_CODE_PATTERN.search(output)
    if match:
        return match.group(1)
    return None


def bootstrap_if_needed(
    client: TufixCpClient,
    config: PlatformConfig,
    setup_code: Optional[str] = None,
) -> dict:
    """Ensure an administrator account exists.

    - If bootstrap is not needed, returns the current state.
    - If a setup_code is provided, uses it; otherwise attempts to extract it
      from the journal.
    - Creates the admin account with config.admin_username / admin_password.
    - Signs in with the new account so the client is authenticated.

    Returns a dict describing what happened.
    """
    result: dict = {
        "bootstrapped": False,
        "authenticated": False,
        "admin_exists": False,
        "message": "",
    }

    # Check whether first-run setup is still required
    try:
        status = client.setup_status()
    except TufixCpError as exc:
        # If the app is not reachable, surface a clear error
        raise TufixCpError(f"Cannot reach Tufix CP Desk API: {exc}") from exc

    needs_admin = status.get("needsAdministrator", False)
    result["admin_exists"] = not needs_admin

    if not needs_admin:
        # Admin already exists — sign in with configured credentials
        try:
            client.login(config.admin_username, config.admin_password)
            result["authenticated"] = True
            result["message"] = "Administrator already exists; signed in."
            return result
        except TufixCpError:
            # Credentials may differ; caller should handle
            result["message"] = (
                "Administrator exists but login with configured credentials failed."
            )
            return result

    # Bootstrap needed — obtain the one-time setup code
    if not setup_code:
        setup_code = extract_setup_code_from_journal()
    if not setup_code:
        raise TufixCpError(
            "First-run bootstrap is required but no setup code was found. "
            "Check the service journal (systemctl --user journalctl -u tufixcp.service) "
            "for the FIRST-RUN SETUP CODE."
        )

    # Create the administrator account
    try:
        client.bootstrap(setup_code, config.admin_username, config.admin_password)
    except TufixCpError as exc:
        raise TufixCpError(f"Bootstrap failed: {exc}") from exc

    result["bootstrapped"] = True

    # Sign in so subsequent calls are authenticated
    try:
        client.login(config.admin_username, config.admin_password)
        result["authenticated"] = True
        result["message"] = "Bootstrap complete; administrator signed in."
    except TufixCpError as exc:
        result["message"] = (
            f"Bootstrap succeeded but login failed: {exc}. Sign in manually."
        )

    return result
