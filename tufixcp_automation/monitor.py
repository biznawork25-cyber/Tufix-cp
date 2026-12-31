"""
Tufix CP Desk Automation Platform — Health Monitor

Periodically checks the Tufix CP Desk health endpoint and service status.
If the service becomes unhealthy, it can auto-restart (configurable). Results
are recorded to a log file for observability.

Safety: monitors only the local loopback app. No vehicle or OEM interaction.
"""

from __future__ import annotations

import datetime as _dt
import json
import os
import time
from dataclasses import dataclass, field
from typing import Callable

import requests

from .client import TufixCpClient, TufixCpError
from .config import PlatformConfig
from .service import ServiceManager


@dataclass
class HealthCheckResult:
    timestamp: str
    healthy: bool
    status_code: int | None
    latency_ms: float | None
    error: str | None
    service_running: bool


class HealthMonitor:
    """Poll the Tufix CP Desk health endpoint and optionally auto-restart."""

    def __init__(
        self,
        client: TufixCpClient,
        service: ServiceManager,
        config: PlatformConfig | None = None,
        on_unhealthy: Callable[[HealthCheckResult], None] | None = None,
        log_path: str | None = None,
    ) -> None:
        self.client = client
        self.service = service
        self.cfg = config or PlatformConfig()
        self.on_unhealthy = on_unhealthy
        self.log_path = log_path or os.path.expanduser(
            "~/.local/share/tufixcp/health.log"
        )
        self._running = False
        self._history: list[HealthCheckResult] = []

    # ------------------------------------------------------------------ #
    # Single check
    # ------------------------------------------------------------------ #
    def check_once(self) -> HealthCheckResult:
        """Perform one health check and return the result."""
        start = time.time()
        status_code: int | None = None
        error: str | None = None
        healthy = False

        try:
            # Try the HTTP endpoint first
            resp = requests.get(f"{self.cfg.base_url}/api/health", timeout=5)
            status_code = resp.status_code
            healthy = resp.status_code == 200
        except Exception as exc:
            error = str(exc)
            status_code = None

        # Cross-check with systemd service status
        svc_status = self.service.status()
        service_running = svc_status.running

        # If HTTP says unhealthy but service is running, the app may be
        # starting up; mark unhealthy only if both fail or service is down.
        if not healthy and service_running:
            healthy = False  # still unhealthy until HTTP responds 200

        latency_ms = (time.time() - start) * 1000

        result = HealthCheckResult(
            timestamp=_dt.datetime.now(_dt.timezone.utc).isoformat(),
            healthy=healthy,
            status_code=status_code,
            latency_ms=round(latency_ms, 1),
            error=error,
            service_running=service_running,
        )
        self._history.append(result)
        self._append_log(result)
        return result

    # ------------------------------------------------------------------ #
    # Auto-restart loop
    # ------------------------------------------------------------------ #
    def start_monitoring(
        self,
        interval: int | None = None,
        max_retries: int | None = None,
        auto_restart: bool = True,
    ) -> None:
        """Run the monitoring loop until stopped (blocking)."""
        interval = interval or self.cfg.health_check_interval
        max_retries = max_retries or self.cfg.health_check_retries
        self._running = True
        consecutive_failures = 0

        print(f"[monitor] Starting health monitoring (interval={interval}s, "
              f"auto_restart={auto_restart})")

        while self._running:
            result = self.check_once()

            if result.healthy:
                consecutive_failures = 0
            else:
                consecutive_failures += 1
                print(
                    f"[monitor] Unhealthy (#{consecutive_failures}): "
                    f"{result.error or 'non-200 response'}"
                )

                if (
                    auto_restart
                    and consecutive_failures >= max_retries
                    and result.service_running
                ):
                    print("[monitor] Service running but unhealthy — restarting...")
                    ok, msg = self.service.restart()
                    print(f"[monitor] Restart: {msg}")
                    consecutive_failures = 0

                if self.on_unhealthy:
                    try:
                        self.on_unhealthy(result)
                    except Exception as exc:  # pragma: no cover
                        print(f"[monitor] on_unhealthy callback error: {exc}")

            time.sleep(interval)

    def stop(self) -> None:
        """Request the monitoring loop to stop."""
        self._running = False

    # ------------------------------------------------------------------ #
    # Logging / history
    # ------------------------------------------------------------------ #
    def _append_log(self, result: HealthCheckResult) -> None:
        os.makedirs(os.path.dirname(self.log_path), exist_ok=True)
        entry = {
            "timestamp": result.timestamp,
            "healthy": result.healthy,
            "status_code": result.status_code,
            "latency_ms": result.latency_ms,
            "error": result.error,
            "service_running": result.service_running,
        }
        with open(self.log_path, "a", encoding="utf-8") as fh:
            fh.write(json.dumps(entry) + "\n")

    def recent_history(self, limit: int = 50) -> list[dict]:
        """Return the most recent health check results."""
        return [
            {
                "timestamp": r.timestamp,
                "healthy": r.healthy,
                "status_code": r.status_code,
                "latency_ms": r.latency_ms,
                "error": r.error,
                "service_running": r.service_running,
            }
            for r in self._history[-limit:]
        ]

    def uptime_percent(self, window_minutes: int = 60) -> float:
        """Estimate healthy percentage over the last window_minutes."""
        if not self._history:
            return 0.0
        cutoff = _dt.datetime.now(_dt.timezone.utc) - _dt.timedelta(
            minutes=window_minutes
        )
        window = [
            r for r in self._history
            if _dt.datetime.fromisoformat(r.timestamp) > cutoff
        ]
        if not window:
            return 0.0
        healthy = sum(1 for r in window if r.healthy)
        return round(100.0 * healthy / len(window), 1)
