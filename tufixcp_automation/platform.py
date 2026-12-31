"""
Tufix CP Desk Automation Platform — Orchestrator

The top-level platform that ties together:
  * Service management (systemd user service lifecycle)
  * Bootstrap automation (first-run admin setup)
  * API client (all Tufix CP Desk endpoints)
  * Workflow automation (end-to-end component-replacement workflows)
  * Security controller (auth, rate limiting, audit logging)
  * Health monitor (auto-restart, observability)

Designed to run on your Linux PC (homelab) and operate the local Tufix CP Desk
simulation app at http://127.0.0.1:5080.

Safety: this platform operates the simulation app only. It does not connect to
real vehicles, CAN buses, OEM servers, or external providers. It cannot unlock,
adapt, or code real modules.
"""

from __future__ import annotations

import argparse
import json
import sys
from typing import Optional

from .bootstrap import bootstrap_if_needed
from .client import TufixCpClient, TufixCpError
from .config import DEFAULT_CONFIG, PlatformConfig
from .monitor import HealthMonitor
from .security import default_controller, make_security_controller
from .service import ServiceManager
from .workflows import WorkflowAutomation, WorkflowResult


class TufixCpPlatform:
    """Main platform orchestrator."""

    def __init__(self, config: PlatformConfig | None = None) -> None:
        self.cfg = config or DEFAULT_CONFIG
        self.client = TufixCpClient(
            base_url=self.cfg.base_url, timeout=self.cfg.api_timeout
        )
        self.service = ServiceManager(self.cfg)
        self.security = make_security_controller(self.cfg)
        self.workflows = WorkflowAutomation(self.client, self.cfg)
        self.monitor = HealthMonitor(self.client, self.service, self.cfg)

    # ------------------------------------------------------------------ #
    # Setup / bootstrap
    # ------------------------------------------------------------------ #
    def setup(self) -> dict:
        """Ensure the service is running and an admin account exists."""
        print("== Tufix CP Desk Platform Setup ==")

        # 1. Ensure service is running
        ok, msg = self.service.ensure_running(wait_seconds=30)
        if not ok:
            return {"success": False, "message": f"Service start failed: {msg}"}
        print(f"[platform] Service: {msg}")

        # 2. Bootstrap if needed
        try:
            result = bootstrap_if_needed(self.client, self.cfg)
        except TufixCpError as exc:
            return {"success": False, "message": str(exc)}

        print(f"[platform] {result['message']}")
        return {"success": True, "message": result["message"], "bootstrap": result}

    # ------------------------------------------------------------------ #
    # Health
    # ------------------------------------------------------------------ #
    def health(self) -> dict:
        """Return current health of the app and service."""
        client_healthy = self.client.is_healthy()
        svc_status = self.service.status()
        return {
            "app_reachable": client_healthy,
            "app_health": self.client.health() if client_healthy else None,
            "service": {
                "running": svc_status.running,
                "active_state": svc_status.active_state,
                "sub_state": svc_status.sub_state,
                "main_pid": svc_status.main_pid,
                "message": svc_status.message,
            },
        }

    # ------------------------------------------------------------------ #
    # Workflow
    # ------------------------------------------------------------------ #
    def run_workflow(
        self,
        actor: str,
        full_lifecycle: bool = True,
        **kwargs,
    ) -> dict:
        """Run an automated workflow under security control.

        The security controller authorizes the action and records an audit
        entry before the workflow executes.
        """
        # Security authorization
        if not self.security.authorize_action(actor, "run-workflow", "tufixcp"):
            return {
                "success": False,
                "message": f"Access denied for actor '{actor}'.",
            }

        if not self.security.check_rate_limit(actor):
            return {
                "success": False,
                "message": "Rate limit exceeded. Slow down.",
            }

        if full_lifecycle:
            result: WorkflowResult = self.workflows.run_full_lifecycle(**kwargs)
        else:
            result = WorkflowResult(
                stage="simulator",
                success=False,
                message="Use full_lifecycle=True",
            )

        self.security._record(
            actor,
            "run-workflow",
            result.work_order_id or "n/a",
            "success" if result.success else "failure",
            result.message,
        )

        return {
            "success": result.success,
            "stage": result.stage,
            "message": result.message,
            "work_order_id": result.work_order_id,
            "vehicle_id": result.vehicle_id,
            "module_id": result.module_id,
            "details": result.details,
        }

    # ------------------------------------------------------------------ #
    # State
    # ------------------------------------------------------------------ #
    def state(self) -> dict:
        """Return the full application state."""
        return self.client.state()

    # ------------------------------------------------------------------ #
    # Audit
    # ------------------------------------------------------------------ #
    def audit(self, actor: str) -> dict:
        """Return the platform's own audit log (security controller)."""
        if not self.security.authorize_action(actor, "read-audit", "platform"):
            return {"success": False, "message": "Access denied."}
        return {"success": True, "entries": self.security.audit_log()}

    # ------------------------------------------------------------------ #
    # CLI
    # ------------------------------------------------------------------ #
    def cli(self) -> int:
        parser = argparse.ArgumentParser(
            description="Tufix CP Desk Automation Platform"
        )
        sub = parser.add_subparsers(dest="command", required=True)

        sub.add_parser("setup", help="Ensure service running + bootstrap admin")
        sub.add_parser("health", help="Check app + service health")
        sub.add_parser("state", help="Print full application state (JSON)")

        p_wf = sub.add_parser("workflow", help="Run full lifecycle workflow")
        p_wf.add_argument("--actor", default="admin", help="Actor name for audit")
        p_wf.add_argument("--vin-suffix", default="A1B2")
        p_wf.add_argument("--make", default=None)
        p_wf.add_argument("--model", default=None)
        p_wf.add_argument("--year", type=int, default=None)

        sub.add_parser("audit", help="Show platform audit log").add_argument(
            "--actor", default="admin"
        )

        args = parser.parse_args()

        if args.command == "setup":
            result = self.setup()
            print(json.dumps(result, indent=2))
            return 0 if result["success"] else 1

        if args.command == "health":
            print(json.dumps(self.health(), indent=2))
            return 0

        if args.command == "state":
            print(json.dumps(self.state(), indent=2))
            return 0

        if args.command == "workflow":
            result = self.run_workflow(
                actor=args.actor,
                full_lifecycle=True,
                vin_suffix=args.vin_suffix,
                vehicle_make=args.make,
                vehicle_model=args.model,
                vehicle_year=args.year,
            )
            print(json.dumps(result, indent=2))
            return 0 if result["success"] else 1

        if args.command == "audit":
            print(json.dumps(self.audit(args.actor), indent=2))
            return 0

        return 1


def main() -> None:
    platform = TufixCpPlatform()
    sys.exit(platform.cli())


if __name__ == "__main__":
    main()
