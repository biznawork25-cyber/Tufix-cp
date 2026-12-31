"""
Tufix CP Desk Automation Platform — API Client

Thin HTTP client for the Tufix CP Desk local API. Handles cookie-based session
authentication (tufix-session cookie), JSON request/response, and retry logic.

All calls are made to the loopback address (127.0.0.1:5080) of the local
simulation app. No external vehicle or OEM communication is performed.
"""

from __future__ import annotations

import json
import os
import time
from pathlib import Path
from typing import Any
from urllib.parse import urljoin

import requests


class TufixCpError(Exception):
    """Base exception for Tufix CP Desk API client errors."""


class AuthenticationError(TufixCpError):
    """Raised when authentication fails (login/bootstrap)."""


class NotFoundError(TufixCpError):
    """Raised when a requested resource does not exist (404)."""


class AuthorizationError(TufixCpError):
    """Raised when the caller is not authorized for an action (403/401)."""


class TufixCpClient:
    """Client for the Tufix CP Desk REST API."""

    def __init__(
        self,
        base_url: str = "http://127.0.0.1:5080",
        timeout: float = 10.0,
        session: requests.Session | None = None,
        cookie_jar_path: str | None = None,
    ) -> None:
        self.base_url = base_url.rstrip("/")
        self.timeout = timeout
        self._session = session or requests.Session()
        # Cookie-based session (tufix-session) is managed automatically by the
        # requests.Session cookie jar across calls.
        self._authenticated = False
        # Persist the session cookie to disk so authentication survives across
        # separate CLI invocations (each `python3 -m ...` is a new process).
        self.cookie_jar_path = cookie_jar_path or os.path.expanduser(
            "~/.local/share/tufixcp/session.cookie"
        )
        self._load_cookies()

    # ------------------------------------------------------------------ #
    # Cookie persistence
    # ------------------------------------------------------------------ #
    def _load_cookies(self) -> None:
        """Load previously saved session cookies from disk."""
        try:
            path = Path(self.cookie_jar_path)
            if path.exists():
                # Clear any existing cookies to avoid duplicates with the same name
                self._session.cookies.clear()
                self._session.cookies.update(
                    requests.cookies.cookiejar_from_dict(
                        json.loads(path.read_text(encoding="utf-8"))
                    )
                )
                # Mark authenticated if we have the session cookie
                if self._session.cookies.get("tufix-session"):
                    self._authenticated = True
        except Exception:
            # Corrupt cookie file — start fresh
            self._session.cookies.clear()
            self._authenticated = False

    def _save_cookies(self) -> None:
        """Persist session cookies to disk."""
        try:
            path = Path(self.cookie_jar_path)
            path.parent.mkdir(parents=True, exist_ok=True)
            cookie_dict = {}
            for cookie in self._session.cookies:
                cookie_dict[cookie.name] = cookie.value
            if cookie_dict:
                path.write_text(
                    json.dumps(cookie_dict), encoding="utf-8"
                )
                # Restrict permissions: owner read/write only
                os.chmod(path, 0o600)
        except Exception:
            pass  # Best-effort persistence

    # ------------------------------------------------------------------ #
    # Low-level request
    # ------------------------------------------------------------------ #
    def _request(
        self,
        method: str,
        path: str,
        *,
        json_body: Any = None,
        params: dict[str, Any] | None = None,
        require_auth: bool = False,
        retries: int = 2,
    ) -> Any:
        url = urljoin(self.base_url + "/", path.lstrip("/"))
        last_error: Exception | None = None

        # CSRF protection: same-origin required for mutating requests.
        # The Tufix CP Desk middleware validates Origin == Scheme://Host.
        headers: dict[str, str] = {}
        if method.upper() not in ("GET", "HEAD", "OPTIONS"):
            headers["Origin"] = self.base_url

        for attempt in range(retries + 1):
            try:
                resp = self._session.request(
                    method,
                    url,
                    json=json_body,
                    params=params,
                    headers=headers or None,
                    timeout=self.timeout,
                )
            except requests.RequestException as exc:
                last_error = exc
                if attempt < retries:
                    time.sleep(0.5 * (attempt + 1))
                    continue
                raise TufixCpError(f"Request to {url} failed: {exc}") from exc

            # Success
            if 200 <= resp.status_code < 300:
                if resp.headers.get("content-type", "").startswith("application/json"):
                    return resp.json()
                return resp.text

            # Authentication/authorization problems
            if resp.status_code == 401:
                self._authenticated = False
                raise AuthorizationError("Unauthorized — sign in or bootstrap required.")
            if resp.status_code == 403:
                raise AuthorizationError("Forbidden — insufficient privileges.")

            # Not found
            if resp.status_code == 404:
                raise NotFoundError(f"Resource not found: {path}")

            # Client errors (4xx) — don't retry
            if 400 <= resp.status_code < 500:
                try:
                    detail = resp.json().get("error", resp.text)
                except Exception:
                    detail = resp.text
                raise TufixCpError(
                    f"{method} {path} returned {resp.status_code}: {detail}"
                )

            # Server errors (5xx) — retry
            last_error = TufixCpError(
                f"{method} {path} returned {resp.status_code}: {resp.text}"
            )
            if attempt < retries:
                time.sleep(0.5 * (attempt + 1))
                continue
            raise last_error

        raise last_error or TufixCpError(f"Request to {url} failed after retries")

    def get(self, path: str, **kwargs: Any) -> Any:
        return self._request("GET", path, **kwargs)

    def post(self, path: str, json_body: Any = None, **kwargs: Any) -> Any:
        return self._request("POST", path, json_body=json_body, **kwargs)

    def patch(self, path: str, json_body: Any = None, **kwargs: Any) -> Any:
        return self._request("PATCH", path, json_body=json_body, **kwargs)

    # ------------------------------------------------------------------ #
    # Auth / session
    # ------------------------------------------------------------------ #
    def health(self) -> dict[str, Any]:
        """Return the health status of the app."""
        return self.get("/api/health")

    def is_healthy(self) -> bool:
        try:
            self.health()
            return True
        except TufixCpError:
            return False

    def setup_status(self) -> dict[str, Any]:
        """Return whether first-run bootstrap is needed."""
        return self.get("/api/auth/setup-status")

    def bootstrap(
        self, setup_code: str, username: str, password: str
    ) -> dict[str, Any]:
        """Create the initial administrator account using the one-time setup code."""
        data = self.post(
            "/api/auth/bootstrap",
            json_body={
                "setupCode": setup_code,
                "username": username,
                "password": password,
            },
        )
        self._authenticated = True
        self._save_cookies()
        return data

    def login(self, username: str, password: str) -> dict[str, Any]:
        """Sign in with an existing account and store the session cookie."""
        # Clear any existing cookies so the new session cookie is the only one
        # sent (avoids stale sessions being matched first by the server).
        self._session.cookies.clear()
        data = self.post(
            "/api/auth/login",
            json_body={"username": username, "password": password},
        )
        self._authenticated = True
        self._save_cookies()
        return data

    def logout(self) -> None:
        """Sign out and clear the session."""
        try:
            self.post("/api/auth/logout")
        finally:
            self._authenticated = False
            self._session.cookies.clear()
            try:
                Path(self.cookie_jar_path).unlink(missing_ok=True)  # type: ignore[attr-defined]
            except Exception:
                pass

    # ------------------------------------------------------------------ #
    # State
    # ------------------------------------------------------------------ #
    def state(self) -> dict[str, Any]:
        """Return full application state (vehicles, modules, work orders, users, audit)."""
        return self.get("/api/state")

    # ------------------------------------------------------------------ #
    # Vehicles
    # ------------------------------------------------------------------ #
    def list_vehicles(self) -> list[dict[str, Any]]:
        return self.get("/api/vehicles")

    def create_vehicle(
        self,
        label: str,
        vin_suffix: str,
        make: str,
        model: str,
        year: int,
    ) -> dict[str, Any]:
        return self.post(
            "/api/vehicles",
            json_body={
                "shopLabel": label,
                "vinSuffix": vin_suffix,
                "make": make,
                "model": model,
                "year": year,
            },
        )

    # ------------------------------------------------------------------ #
    # Modules
    # ------------------------------------------------------------------ #
    def list_modules(self) -> list[dict[str, Any]]:
        return self.get("/api/modules")

    def create_module(
        self,
        name: str,
        category: str,
        inventory_suffix: str,
        bound_vehicle_id: str | None = None,
        is_protected: bool = True,
    ) -> dict[str, Any]:
        return self.post(
            "/api/modules",
            json_body={
                "name": name,
                "category": category,
                "inventorySuffix": inventory_suffix,
                "boundVehicleId": bound_vehicle_id,
                "isProtected": is_protected,
            },
        )

    # ------------------------------------------------------------------ #
    # Work orders
    # ------------------------------------------------------------------ #
    def list_work_orders(self) -> list[dict[str, Any]]:
        return self.get("/api/work-orders")

    def create_work_order(
        self,
        vehicle_id: str,
        module_id: str,
        summary: str,
    ) -> dict[str, Any]:
        return self.post(
            "/api/work-orders",
            json_body={
                "vehicleId": vehicle_id,
                "moduleId": module_id,
                "summary": summary,
            },
        )

    def start_compatibility(self, work_order_id: str) -> dict[str, Any]:
        return self.patch(f"/api/work-orders/{work_order_id}/start-compatibility")

    def record_compatibility(
        self,
        work_order_id: str,
        compatible: bool,
        notes: str = "",
    ) -> dict[str, Any]:
        return self.post(
            f"/api/work-orders/{work_order_id}/compatibility",
            json_body={"compatible": compatible, "notes": notes},
        )

    def submit_ownership(
        self,
        work_order_id: str,
        document_type: str,
        reference_suffix: str,
        notes: str,
        physical_inspection: bool = True,
        authorization_form_signed: bool = True,
        id_verified_in_person: bool = True,
    ) -> dict[str, Any]:
        return self.post(
            f"/api/work-orders/{work_order_id}/ownership",
            json_body={
                "documentType": document_type,
                "referenceSuffix": reference_suffix,
                "evidence": {
                    "physicalInspection": physical_inspection,
                    "authorizationFormSigned": authorization_form_signed,
                    "idVerifiedInPerson": id_verified_in_person,
                },
                "notes": notes,
            },
        )

    def review_ownership(
        self,
        work_order_id: str,
        decision: str,  # "approve" | "reject"
        notes: str,
    ) -> dict[str, Any]:
        return self.post(
            f"/api/work-orders/{work_order_id}/ownership-review",
            json_body={"decision": decision, "notes": notes},
        )

    def approve_referral(
        self,
        work_order_id: str,
        notes: str,
    ) -> dict[str, Any]:
        return self.post(
            f"/api/work-orders/{work_order_id}/approve-referral",
            json_body={"notes": notes},
        )

    def record_referral(
        self,
        work_order_id: str,
        provider_name: str,
        reference_suffix: str,
    ) -> dict[str, Any]:
        return self.post(
            f"/api/work-orders/{work_order_id}/refer",
            json_body={
                "providerName": provider_name,
                "referenceSuffix": reference_suffix,
            },
        )

    def close_order(
        self,
        work_order_id: str,
        notes: str,
    ) -> dict[str, Any]:
        return self.post(
            f"/api/work-orders/{work_order_id}/close",
            json_body={"notes": notes},
        )

    # ------------------------------------------------------------------ #
    # Users
    # ------------------------------------------------------------------ #
    def list_users(self) -> list[dict[str, Any]]:
        return self.get("/api/users")

    def create_user(
        self,
        username: str,
        role: str,  # "technician" | "reviewer" | "administrator"
        password: str,
    ) -> dict[str, Any]:
        return self.post(
            "/api/users",
            json_body={"username": username, "role": role, "password": password},
        )

    # ------------------------------------------------------------------ #
    # Simulator
    # ------------------------------------------------------------------ #
    def run_handshake_simulation(
        self,
        vehicle_id: str,
        module_id: str,
    ) -> dict[str, Any]:
        return self.post(
            "/api/simulator/handshake",
            json_body={"vehicleId": vehicle_id, "moduleId": module_id},
        )

    # ------------------------------------------------------------------ #
    # Audit
    # ------------------------------------------------------------------ #
    def list_audit(
        self,
        category: str | None = None,
        actor: str | None = None,
    ) -> list[dict[str, Any]]:
        params: dict[str, str] = {}
        if category:
            params["category"] = category
        if actor:
            params["actor"] = actor
        return self.get("/api/audit", params=params or None)
