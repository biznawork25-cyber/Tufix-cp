"""
Tufix CP Desk Automation Platform — Configuration

All configuration is centralized here. Values can be overridden by environment
variables (prefixed with TUFIXCP_) or by a config.yaml file placed next to the
platform entry point.

Safety boundary: this platform operates the Tufix CP Desk simulation app only,
via its local loopback API. It does not connect to real vehicle buses, OEM
servers, or external providers, and it cannot unlock, adapt, or code real
modules.
"""

from __future__ import annotations

import os
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

try:  # pragma: no cover - PyYAML is optional; config.yaml is a convenience
    import yaml  # type: ignore

    _HAS_YAML = True
except Exception:  # pragma: no cover
    yaml = None  # type: ignore
    _HAS_YAML = False


def _env(name: str, default: Any) -> Any:
    """Read an environment variable, falling back to default."""
    val = os.environ.get(name)
    if val is None or val == "":
        return default
    return val


@dataclass
class PlatformConfig:
    """Configuration for the Tufix CP Desk automation platform."""

    # --- Tufix CP Desk connection ---
    base_url: str = field(
        default_factory=lambda: _env("TUFIXCP_BASE_URL", "http://127.0.0.1:5080")
    )
    api_timeout: float = field(
        default_factory=lambda: float(_env("TUFIXCP_API_TIMEOUT", "10"))
    )

    # --- Bootstrap (first-run) ---
    admin_username: str = field(
        default_factory=lambda: _env("TUFIXCP_ADMIN_USER", "tufix-admin")
    )
    admin_password: str = field(
        default_factory=lambda: _env("TUFIXCP_ADMIN_PASS", "TufixAdmin-ChangeMe-2026!")
    )

    # --- Service management ---
    service_name: str = field(
        default_factory=lambda: _env("TUFIXCP_SERVICE", "tufixcp.service")
    )
    app_dir: str = field(
        default_factory=lambda: _env(
            "TUFIXCP_APP_DIR", "/opt/tufixcp"
        )
    )
    executable: str = field(
        default_factory=lambda: _env("TUFIXCP_EXECUTABLE", "/opt/tufixcp/TufixCp")
    )

    # --- Data locations ---
    data_dir: str = field(
        default_factory=lambda: _env(
            "TUFIXCP_DATA_DIR", os.path.expanduser("~/.local/share/TufixCP")
        )
    )
    backup_dir: str = field(
        default_factory=lambda: _env(
            "TUFIXCP_BACKUP_DIR", os.path.expanduser("~/.local/share/tufixcp/backups")
        )
    )

    # --- Monitoring ---
    health_check_interval: int = field(
        default_factory=lambda: int(_env("TUFIXCP_HEALTH_INTERVAL", "30"))
    )
    health_check_retries: int = field(
        default_factory=lambda: int(_env("TUFIXCP_HEALTH_RETRIES", "3"))
    )

    # --- Workflow automation defaults ---
    default_vehicle_make: str = field(
        default_factory=lambda: _env("TUFIXCP_VEHICLE_MAKE", "Volkswagen")
    )
    default_vehicle_model: str = field(
        default_factory=lambda: _env("TUFIXCP_VEHICLE_MODEL", "Golf")
    )
    default_vehicle_year: int = field(
        default_factory=lambda: int(_env("TUFIXCP_VEHICLE_YEAR", "2024"))
    )
    default_module_category: str = field(
        default_factory=lambda: _env("TUFIXCP_MODULE_CATEGORY", "Infotainment")
    )

    # --- Language (for UI-driven operations) ---
    default_language: str = field(
        default_factory=lambda: _env("TUFIXCP_LANGUAGE", "en")
    )

    # --- Derived paths ---
    journal_log: str = field(
        default_factory=lambda: os.path.expanduser(
            "~/.local/share/tufixcp/journal.log"
        )
    )

    @classmethod
    def from_file(cls, path: str | Path | None = None) -> "PlatformConfig":
        """Load configuration from a YAML file if present, else defaults."""
        cfg_path = Path(path) if path else Path(__file__).resolve().parent / "config.yaml"
        data: dict[str, Any] = {}
        if cfg_path.exists() and _HAS_YAML:
            with cfg_path.open("r", encoding="utf-8") as fh:
                loaded = yaml.safe_load(fh) or {}
                if isinstance(loaded, dict):
                    data = loaded
        elif cfg_path.exists() and not _HAS_YAML:
            print(
                "[config] config.yaml found but PyYAML not installed; "
                "using defaults/environment variables."
            )
        return cls(**{k: v for k, v in data.items() if k in cls.__dataclass_fields__})

    def save_to_file(self, path: str | Path | None = None) -> None:
        """Save current configuration to a YAML file (if PyYAML available)."""
        if not _HAS_YAML:
            print("[config] PyYAML not installed; cannot save config.yaml.")
            return
        cfg_path = Path(path) if path else Path(__file__).resolve().parent / "config.yaml"
        import dataclasses as _dc

        data = _dc.asdict(self)
        cfg_path.parent.mkdir(parents=True, exist_ok=True)
        with cfg_path.open("w", encoding="utf-8") as fh:
            yaml.safe_dump(data, fh, sort_keys=True)


DEFAULT_CONFIG = PlatformConfig()
