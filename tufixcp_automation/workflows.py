"""
Tufix CP Desk Automation Platform — Workflow Automation

Drives Tufix CP Desk through complete, server-validated workflows:

  Create vehicle → Create module → Create work order →
  Start compatibility → Record compatibility → Submit ownership →
  Review ownership → Approve referral → Record referral → Close

Every step is exercised through the local API with the separation-of-duties
rules enforced by the backend (submitter cannot review their own evidence;
referral approval requires a distinct third party).

This is a simulation/workflow tool — no real vehicle or OEM interaction occurs.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any

from .client import TufixCpClient, TufixCpError
from .config import PlatformConfig


@dataclass
class WorkflowResult:
    """Outcome of an automated workflow run."""

    stage: str
    success: bool
    work_order_id: str | None = None
    vehicle_id: str | None = None
    module_id: str | None = None
    message: str = ""
    details: dict[str, Any] | None = None


class WorkflowAutomation:
    """Automates end-to-end component-replacement workflows in Tufix CP Desk."""

    def __init__(
        self,
        client: TufixCpClient,
        config: PlatformConfig | None = None,
    ) -> None:
        self.client = client
        self.cfg = config or PlatformConfig()

    # ------------------------------------------------------------------ #
    # Helpers
    # ------------------------------------------------------------------ #
    def _find_or_create_vehicle(self) -> str:
        """Return an existing vehicle id or create one."""
        vehicles = self.client.list_vehicles()
        if vehicles:
            return vehicles[0]["id"]

        created = self.client.create_vehicle(
            label=f"Shop-{self.cfg.default_vehicle_make}-{self.cfg.default_vehicle_year}",
            vin_suffix="A1B2",
            make=self.cfg.default_vehicle_make,
            model=self.cfg.default_vehicle_model,
            year=self.cfg.default_vehicle_year,
        )
        return created["id"]

    def _find_or_create_module(self, vehicle_id: str) -> str:
        """Return an existing module id or create one bound to the vehicle."""
        modules = self.client.list_modules()
        if modules:
            return modules[0]["id"]

        created = self.client.create_module(
            name="Demo Head Unit",
            category=self.cfg.default_module_category,
            inventory_suffix="X9Y8",
            bound_vehicle_id=vehicle_id,
            is_protected=True,
        )
        return created["id"]

    # ------------------------------------------------------------------ #
    # Multi-actor helpers (Separation of Duties)
    # ------------------------------------------------------------------ #
    def _ensure_user(self, username: str, role: str, password: str) -> None:
        """Create a user if it does not already exist."""
        users = self.client.list_users()
        if any(u.get("username") == username for u in users):
            return
        self.client.create_user(username, role, password)

    def _login_as(self, username: str, password: str) -> TufixCpClient:
        """Return a fresh, authenticated client for the given user."""
        client = TufixCpClient(base_url=self.client.base_url)
        client.login(username, password)
        return client

    # ------------------------------------------------------------------ #
    # Full lifecycle workflow
    # ------------------------------------------------------------------ #
    def run_full_lifecycle(
        self,
        vehicle_label: str | None = None,
        vin_suffix: str = "A1B2",
        vehicle_make: str | None = None,
        vehicle_model: str | None = None,
        vehicle_year: int | None = None,
        module_name: str = "Demo Head Unit",
        module_category: str | None = None,
        module_inventory_suffix: str = "X9Y8",
        compatible: bool = True,
        ownership_decision: str = "approve",
        referral_decision: str = "approve",
    ) -> WorkflowResult:
        """Run a complete work-order lifecycle end to end.

        Stages:
          1. Create (or reuse) a vehicle
          2. Create (or reuse) a module bound to the vehicle
          3. Create a work order
          4. Start compatibility review
          5. Record compatibility finding
          6. Submit ownership evidence
          7. Review ownership (independent reviewer)
          8. Approve referral (distinct third party)
          9. Record provider referral
          10. Close the work order

        Returns a WorkflowResult summarizing the outcome.
        """
        try:
            # Re-authenticate as admin on this client so _ensure_user (which uses
            # self.client) can list/create users. _login_as() below overwrites the
            # cookie file with non-admin sessions, so we must refresh here.
            self.client.login(self.cfg.admin_username, self.cfg.admin_password)

            # --- Separation of Duties: ensure distinct actors exist ---
            self._ensure_user("tufix-reviewer", "reviewer", "Reviewer-ChangeMe-2026!")
            self._ensure_user("tufix-tech", "technician", "Technician-ChangeMe-2026!")
            self._ensure_user("tufix-approver", "reviewer", "Approver-ChangeMe-2026!")
            reviewer = self._login_as("tufix-reviewer", "Reviewer-ChangeMe-2026!")
            technician = self._login_as("tufix-tech", "Technician-ChangeMe-2026!")
            approver = self._login_as("tufix-approver", "Approver-ChangeMe-2026!")

            # --- Stage 1: Vehicle ---
            vehicles = self.client.list_vehicles()
            vehicle_id: str | None = None
            if vehicles:
                vehicle_id = vehicles[0]["id"]
            else:
                created_v = self.client.create_vehicle(
                    label=vehicle_label or f"Shop-{vehicle_make or self.cfg.default_vehicle_make}-{vehicle_year or self.cfg.default_vehicle_year}",
                    vin_suffix=vin_suffix,
                    make=vehicle_make or self.cfg.default_vehicle_make,
                    model=vehicle_model or self.cfg.default_vehicle_model,
                    year=vehicle_year or self.cfg.default_vehicle_year,
                )
                vehicle_id = created_v["id"]

            # --- Stage 2: Module ---
            modules = self.client.list_modules()
            module_id: str | None = None
            if modules:
                module_id = modules[0]["id"]
            else:
                created_m = self.client.create_module(
                    name=module_name,
                    category=module_category or self.cfg.default_module_category,
                    inventory_suffix=module_inventory_suffix,
                    bound_vehicle_id=vehicle_id,
                    is_protected=True,
                )
                module_id = created_m["id"]

            # --- Stage 3: Create work order ---
            work_order_id: str | None = None
            wo = self.client.create_work_order(
                vehicle_id=vehicle_id,
                module_id=module_id,
                summary="Automated component-replacement workflow",
            )
            work_order_id = wo["id"]

            # --- Stage 4: Start compatibility ---
            self.client.start_compatibility(work_order_id)

            # --- Stage 5: Record compatibility ---
            self.client.record_compatibility(
                work_order_id=work_order_id,
                compatible=compatible,
                notes="Automated compatibility check passed"
                if compatible
                else "Automated compatibility check failed",
            )

            if not compatible:
                return WorkflowResult(
                    stage="compatibility",
                    success=False,
                    work_order_id=work_order_id,
                    vehicle_id=vehicle_id,
                    module_id=module_id,
                    message="Workflow blocked: component incompatible",
                    details={"status": "blocked-incompatible"},
                )

            # --- Stage 6: Submit ownership evidence ---
            self.client.submit_ownership(
                work_order_id=work_order_id,
                document_type="registration",
                reference_suffix="C3D4",
                notes="Automated ownership evidence submission",
                physical_inspection=True,
                authorization_form_signed=True,
                id_verified_in_person=True,
            )

            # --- Stage 7: Review ownership (independent reviewer) ---
            reviewer.review_ownership(
                work_order_id=work_order_id,
                decision=ownership_decision,
                notes="Automated independent ownership review",
            )

            if ownership_decision != "approve":
                return WorkflowResult(
                    stage="ownership-review",
                    success=False,
                    work_order_id=work_order_id,
                    vehicle_id=vehicle_id,
                    module_id=module_id,
                    message="Workflow blocked: ownership evidence rejected",
                    details={"status": "ownership-rejected"},
                )

            # --- Stage 8: Approve referral (distinct third party) ---
            approver.approve_referral(
                work_order_id=work_order_id,
                notes="Automated independent referral approval",
            )

            # --- Stage 9: Record provider referral (technician) ---
            technician.record_referral(
                work_order_id=work_order_id,
                provider_name="Authorized Provider Demo",
                reference_suffix="E5F6",
            )

            # --- Stage 10: Close the order ---
            self.client.close_order(
                work_order_id=work_order_id,
                notes="Automated workflow closure",
            )

            return WorkflowResult(
                stage="closed",
                success=True,
                work_order_id=work_order_id,
                vehicle_id=vehicle_id,
                module_id=module_id,
                message="Full lifecycle workflow completed successfully",
                details={"status": "closed"},
            )

        except TufixCpError as exc:
            return WorkflowResult(
                stage="error",
                success=False,
                message=str(exc),
                work_order_id=work_order_id,
                vehicle_id=vehicle_id,
                module_id=module_id,
                details={"error": type(exc).__name__},
            )

    # ------------------------------------------------------------------ #
    # Simulator workflow
    # ------------------------------------------------------------------ #
    def run_simulator_demo(self) -> dict[str, Any]:
        """Run the handshake simulator between an existing vehicle and module."""
        vehicles = self.client.list_vehicles()
        modules = self.client.list_modules()
        if not vehicles or not modules:
            return {
                "success": False,
                "message": "Need at least one vehicle and one module to simulate.",
            }
        return self.client.run_handshake_simulation(
            vehicle_id=vehicles[0]["id"],
            module_id=modules[0]["id"],
        )
