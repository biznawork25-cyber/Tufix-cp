"""
Tufix CP Desk Automation Platform — Service Manager

Manages the Tufix CP Desk systemd user service: start, stop, restart, status,
and health checks. Operates as the current (unprivileged) user — no root
required after installation.
"""

from __future__ import annotations

import subprocess
import time
from dataclasses import dataclass
from typing import Optional

from .config import PlatformConfig


@dataclass
class ServiceStatus:
    running: bool
    enabled: bool
    active_state: str
    load_state: str
    sub_state: str
    main_pid: Optional[int]
    message: str


class ServiceManager:
    """Manage the Tufix CP Desk systemd user service."""

    def __init__(self, config: PlatformConfig) -> None:
        self.cfg = config

    # ------------------------------------------------------------------ #
    # systemd helpers
    # ------------------------------------------------------------------ #
    def _run(self, *args: str) -> subprocess.CompletedProcess:
        return subprocess.run(
            ["systemctl", "--user", *args],
            capture_output=True,
            text=True,
            check=False,
        )

    def is_enabled(self) -> bool:
        result = self._run("is-enabled", self.cfg.service_name)
        return result.returncode == 0

    def is_active(self) -> bool:
        result = self._run("is-active", self.cfg.service_name)
        return result.returncode == 0

    def status(self) -> ServiceStatus:
        """Return a parsed view of the service status."""
        enabled = self.is_enabled()
        active = self.is_active()

        result = self._run(
            "show",
            self.cfg.service_name,
            "--property=ActiveState,LoadState,SubState,MainPID",
        )
        props: dict[str, str] = {}
        if result.returncode == 0:
            for line in result.stdout.splitlines():
                if "=" in line:
                    key, val = line.split("=", 1)
                    props[key.strip()] = val.strip()

        main_pid_raw = props.get("MainPID", "")
        main_pid: Optional[int] = None
        if main_pid_raw and main_pid_raw != "0":
            try:
                main_pid = int(main_pid_raw)
            except ValueError:
                main_pid = None

        if active:
            message = f"Service is active (PID {main_pid})"
        else:
            message = "Service is not running"

        return ServiceStatus(
            running=active,
            enabled=enabled,
            active_state=props.get("ActiveState", "unknown"),
            load_state=props.get("LoadState", "unknown"),
            sub_state=props.get("SubState", "unknown"),
            main_pid=main_pid,
            message=message,
        )

    # ------------------------------------------------------------------ #
    # Actions
    # ------------------------------------------------------------------ #
    def start(self) -> tuple[bool, str]:
        """Start the service. Returns (success, message)."""
        result = self._run("start", self.cfg.service_name)
        if result.returncode == 0:
            return True, "Service started."
        return False, result.stderr.strip() or "Failed to start service."

    def stop(self) -> tuple[bool, str]:
        """Stop the service."""
        result = self._run("stop", self.cfg.service_name)
        if result.returncode == 0:
            return True, "Service stopped."
        return False, result.stderr.strip() or "Failed to stop service."

    def restart(self) -> tuple[bool, str]:
        """Restart the service."""
        result = self._run("restart", self.cfg.service_name)
        if result.returncode == 0:
            return True, "Service restarted."
        return False, result.stderr.strip() or "Failed to restart service."

    def enable(self) -> tuple[bool, str]:
        """Enable the service to start on login/boot."""
        result = self._run("enable", self.cfg.service_name)
        if result.returncode == 0:
            return True, "Service enabled."
        return False, result.stderr.strip() or "Failed to enable service."

    def disable(self) -> tuple[bool, str]:
        """Disable the service."""
        result = self._run("disable", self.cfg.service_name)
        if result.returncode == 0:
            return True, "Service disabled."
        return False, result.stderr.strip() or "Failed to disable service."

    # ------------------------------------------------------------------ #
    # Lifecycle helpers used by the platform
    # ------------------------------------------------------------------ #
    def ensure_running(self, wait_seconds: int = 30) -> tuple[bool, str]:
        """Ensure the service is running; start it if needed, then wait for health."""
        status = self.status()
        if not status.running:
            ok, msg = self.start()
            if not ok:
                return False, f"Failed to start: {msg}"

        # Wait for the HTTP health endpoint to respond
        deadline = time.time() + wait_seconds
        last_error = ""
        while time.time() < deadline:
            st = self.status()
            if st.running:
                # Give the app a moment to bind the port
                try:
                    import requests  # type: ignore

                    resp = requests.get(
                        f"{PlatformConfig().base_url}/api/health", timeout=2
                    )
                    if resp.status_code == 200:
                        return True, "Service is running and healthy."
                except Exception as exc:
                    last_error = str(exc)
            time.sleep(1)

        return False, f"Service did not become healthy in time ({last_error})."

    def logs(self, lines: int = 40) -> str:
        """Return recent journal logs for the service."""
        result = self._run(
            "journalctl",
            "--user",
            "-u",
            self.cfg.service_name,
            "-n",
            str(lines),
            "--no-pager",
        )
        return result.stdout or result.stderr or ""
