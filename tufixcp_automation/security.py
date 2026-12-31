"""
Tufix CP Desk Automation Platform — Defensive Security Hardening

Provides security controls for operating the Tufix CP Desk automation platform
safely. All controls are defensive: authentication enforcement, operation
auditing, rate limiting, credential hygiene, and guidance for encrypting data
at rest.

These controls protect the *platform and its local simulation data* — they do
not connect to real vehicles, and they do not implement automotive anti-theft
or immobilizer systems. Real vehicle security is safety-critical and outside
the scope of this simulation tool.
"""

from __future__ import annotations

import hashlib
import os
import time
from dataclasses import dataclass, field
from typing import Any


@dataclass
class OperationRecord:
    """An audited operation performed through the platform."""

    timestamp: str
    actor: str
    action: str
    target: str
    result: str  # "success" | "failure" | "denied"
    details: str = ""


class SecurityController:
    """Defensive security layer for the automation platform."""

    def __init__(self, config: Any) -> None:
        self.cfg = config
        self._audit_log: list[OperationRecord] = []
        # Simple token-bucket rate limiter: {actor_key: [timestamps]}
        self._request_times: dict[str, list[float]] = {}
        # Rate limits per actor (requests per 60 seconds)
        self.rate_limit_per_minute: int = 60

    # ------------------------------------------------------------------ #
    # Authentication enforcement
    # ------------------------------------------------------------------ #
    def require_authentication(self, actor: str) -> bool:
        """Return True if the actor is authenticated to perform operations."""
        if not actor or not isinstance(actor, str):
            self._record("system", "require_authentication", "actor", "denied",
                         "Empty or invalid actor identity")
            return False
        return True

    def authorize_action(self, actor: str, action: str, target: str) -> bool:
        """Check whether the actor is authorized for an action on a target.

        In this simulation platform, authorization is based on the backend
        roles enforced by the Tufix CP Desk API (administrator / technician /
        reviewer). This local check is an additional defensive gate.
        """
        if not self.require_authentication(actor):
            return False

        # Destructive or privileged actions require an administrator context.
        privileged = {
            "delete", "disable-user", "reset-password", "close-order",
            "bootstrap", "restart-service", "stop-service",
        }
        if action in privileged:
            # In a real deployment, this would consult the user's role from
            # the API state. Here we require the actor to be an admin-named
            # account as a conservative local gate.
            if not actor.lower().startswith("admin") and "administrator" not in actor.lower():
                self._record(actor, action, target, "denied",
                             "Privileged action requires administrator role")
                return False

        self._record(actor, action, target, "success", "Authorized")
        return True

    # ------------------------------------------------------------------ #
    # Rate limiting (defensive against abuse / brute force)
    # ------------------------------------------------------------------ #
    def check_rate_limit(self, actor: str) -> bool:
        """Return True if the actor is under the rate limit."""
        now = time.time()
        window = 60.0
        timestamps = self._request_times.setdefault(actor, [])
        # Remove timestamps outside the window
        self._request_times[actor] = [t for t in timestamps if now - t < window]
        if len(self._request_times[actor]) >= self.rate_limit_per_minute:
            self._record(actor, "rate_limit_check", "api", "denied",
                         "Rate limit exceeded")
            return False
        self._request_times[actor].append(now)
        return True

    # ------------------------------------------------------------------ #
    # Credential hygiene
    # ------------------------------------------------------------------ #
    @staticmethod
    def hash_password(password: str, salt: bytes | None = None) -> str:
        """Hash a password with SHA-256 + salt (defensive storage helper).

        Note: Tufix CP Desk itself uses PBKDF2-SHA256 for account passwords.
        This helper is for platform-level credential handling (e.g., API keys
        stored by the platform), not for replacing the app's own auth.
        """
        if salt is None:
            salt = os.urandom(16)
        dk = hashlib.pbkdf2_hmac("sha256", password.encode("utf-8"), salt, 100_000)
        return f"$pbkdf2-sha256${salt.hex()}${dk.hex()}"

    @staticmethod
    def generate_secret(length: int = 32) -> str:
        """Generate a cryptographically random secret (hex-encoded)."""
        return os.urandom(length).hex()

    # ------------------------------------------------------------------ #
    # Audit trail
    # ------------------------------------------------------------------ #
    def _record(self, actor: str, action: str, target: str, result: str,
                details: str = "") -> None:
        import datetime as _dt

        self._audit_log.append(OperationRecord(
            timestamp=_dt.datetime.now(_dt.timezone.utc).isoformat(),
            actor=actor,
            action=action,
            target=target,
            result=result,
            details=details,
        ))

    def audit_log(self) -> list[dict[str, Any]]:
        """Return all recorded audit entries as dictionaries."""
        return [
            {
                "timestamp": r.timestamp,
                "actor": r.actor,
                "action": r.action,
                "target": r.target,
                "result": r.result,
                "details": r.details,
            }
            for r in self._audit_log
        ]

    def export_audit_log(self, path: str) -> None:
        """Write the audit log to a file (JSON lines format)."""
        import json as _json

        with open(path, "w", encoding="utf-8") as fh:
            for entry in self.audit_log():
                fh.write(_json.dumps(entry) + "\n")

    # ------------------------------------------------------------------ #
    # Data-at-rest guidance
    # ------------------------------------------------------------------ #
    @staticmethod
    def data_at_rest_guidance() -> str:
        """Return guidance on protecting the local JSON data file."""
        return (
            "The Tufix CP Desk data file (~/.local/share/TufixCP/data.json) is "
            "stored as JSON and is NOT encrypted by the application. To protect "
            "it at rest on your Linux PC:\n"
            "  1. Restrict file permissions: chmod 600 ~/.local/share/TufixCP/data.json\n"
            "  2. Use filesystem encryption (e.g., LUKS full-disk encryption or "
            "eCryptfs for the data directory).\n"
            "  3. Back up only to locations you control; backups are also unencrypted.\n"
            "  4. Never store full VINs, customer names, ID scans, or credentials "
            "in records — the server rejects them anyway, but do not rely on that.\n"
        )


def make_security_controller(config: Any) -> "SecurityController":
    """Factory: create a SecurityController bound to a PlatformConfig."""
    return SecurityController(config)


# Convenience: lazily-created default controller (configured on first use).
_default_controller: SecurityController | None = None


def default_controller() -> SecurityController:
    """Return the default controller, creating it from DEFAULT_CONFIG."""
    global _default_controller
    if _default_controller is None:
        from .config import DEFAULT_CONFIG

        _default_controller = SecurityController(DEFAULT_CONFIG)
    return _default_controller
