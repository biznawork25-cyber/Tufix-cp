# Phase 3 Roadmap — Diagnostic Dashboard & Real Hardware Transports

> Status: **planned — not started.** Implementation waits for explicit go-ahead.

Phase 2 delivered the complete simulation stack: `FakeCanBus` transport, stateful
`SimulatedEcu`, the full TufixCp.Domain pipeline (ECDSA pairing, fail-safe state
machine, crash/tamper latch separation, transactional journals, ISO-TP/UDS), an
xUnit suite, and the fully-documented `/api/components/*` OpenAPI surface.

Phase 3 has two independent workstreams.

---

## Workstream A — Interactive Diagnostic & Recovery Dashboard (wwwroot)

An SPA-style dashboard served from `wwwroot` (static files are already wired via
`UseDefaultFiles`/`UseStaticFiles`), consuming only the existing REST surface —
no new domain code.

### A1. Layout

```
wwwroot/
├── index.html          # Dashboard shell
├── css/dashboard.css   # (workspace CSP: style-src 'self' — no inline styles)
├── js/
│   ├── dashboard.js    # Polling, rendering, event wiring
│   └── api.js          # Fetch wrapper: session cookie, ProblemDetails handling
```

CSP stays strict (`script-src 'self'`) — all dashboard JS in external files.

### A2. Panels

| Panel | Data source | Refresh |
|---|---|---|
| Component grid — state badge (Unpaired / Verified / CrashLatched / ServiceMode / TamperLocked), cert serial | `GET /api/components` | 2 s poll |
| Component detail — latch evidence feed (safety vs tamper events, timestamps, sources) | `GET /api/components/{id}/status` | 2 s poll |
| Rollback journal inspector — pending transaction flag, snapshot state, "Recover" button | `GET /api/components/{id}/journal`, `POST /api/components/{id}/recover` (add this endpoint — the service method `RecoverPendingOperation` already exists) | on demand |
| UDS session inspector — diagnostic session, security unlock state, failure counter | `GET /api/components/{id}/uds-session` | 2 s poll |
| DTC table — 0xB1xxxx safety / 0xC2xxxx tamper codes | `GET /api/components/{id}/dtcs` | on demand |
| DID reader — VIN (0xF190) and NVRAM values | `GET /api/components/{id}/data/0x{did}` | on demand |

### A3. Action controls (role-gated in UI *and* enforced server-side)

- **Pair** (`POST …/pair`) — Technician+
- **Enter/Exit service mode** (`POST …/service-mode`) — Technician+
- **Inject fault** (`POST …/simulate-fault`) — Technician+; dropdown of
  `SafetyEventKind` / `TamperEventKind` values
- **Clear crash** (`POST …/clear-crash`) — Admin; three-point verification
  checkboxes (HV isolation, no active crash signals, post-crash self-test)
- **Tamper unlock** (`POST …/tamper-unlock`) — Admin; shows live cooldown state
  (exponential 2^n s, capped 1 h) from consecutive-attempt count

State colors follow the fail-safe contract: CrashLatched and TamperLocked are
visually distinct and both block DTC clearing; evidence lists are append-only in
the UI to mirror the domain's "never wipe" behavior.

### A4. Deliverables

1. Dashboard files in `wwwroot/` (no framework dependency; vanilla JS keeps the
   64 KB request limit and strict CSP trivially satisfied).
2. New `POST /api/components/{componentId}/recover` endpoint + OpenAPI metadata.
3. Manual smoke checklist: create → pair → inject crash → verify DTCs → clear
   crash → inject tamper → failed unlock (cooldown grows) → correct unlock →
   NVRAM write interrupted by rollback inspection → recover → verify snapshot
   restored without configuration loss.

---

## Workstream B — Real Hardware Transports (behind `ICanTransport`)

Both adapters live in a new `TufixCp.Transport` project (or `Adapters/` folder)
referencing only `TufixCp.Domain` — proving the hardware-abstraction guarantee:
**zero domain changes** to go from simulation to a real vehicle bus.

### B1. `SocketCanTransport` (Linux)

```
TufixCp.Transport/
├── SocketCan/
│   ├── SocketCanTransport.cs   : ICanTransport — AF_CAN socket via P/Invoke
│   ├── SocketCanNative.cs      : socket(2), bind(sockaddr_can), read/write, can_frame struct
│   └── SocketCanTransportFactory.cs : config-driven (interface name "can0", bit-rate check)
```

- Maps each `CanFrame` to `struct can_frame { canid_t; __u8 data[8]; }` — 29-bit
  extended IDs map directly; CRC framing stays at the `CanFrame` layer (wire
  CRC is a Tufix convention layered above the 15-bit CAN CRC).
- `ReadAsync(timeout, ct)` → `poll(2)` with deadline; timeout returns `null`
  (the contract `FakeCanTransport` now guarantees and `UdsClient` relies on).
- Bus-off → `CAN_ERR_BUSOFF` error frames surface as the same "controller cannot
  transmit" failure `SendAsync` already models.
- Testable on Linux CI with `vcan0` (virtual CAN); document `ip link add dev
  vcan0 type vcan` setup.

### B2. USB-to-CAN adapters (Windows)

```
TufixCp.Transport/
└── UsbCan/
    ├── IUsbCanDevice.cs        : vendor-neutral adapter contract (open, send, poll, close, error states)
    ├── PeakPcanTransport.cs    : PEAK PCAN-Basic (pcan-basic.dll) wrapper
    ├── KvaserCanlibTransport.cs: Kvaser CANlib (canlib32.dll) wrapper
    └── LawicelCanUsbTransport.cs : Lawicel CANUSB (serial/SLCAN ASCII protocol)
```

- One adapter implemented first (PEAK is the common lab choice), the other two
  stubbed behind `IUsbCanDevice` so the pattern is proven once.
- A `CanTransportSelection` config section picks the active implementation:
  `Fake` (default) | `SocketCan` | `Pcan` | `Kvaser` | `Lawicel` — DI in
  `Program.cs` swaps the transport; nothing above `ICanTransport` changes.

### B3. Hardware integration test plan

- Loopback harness: adapter in listen-only mode vs. second channel transmitting
  — validates framing, IDs, and timeout behavior against real wire timing.
- Regression gate: the entire xUnit suite keeps running on `FakeCanTransport`;
  hardware adapters get a separate opt-in test category (`[Trait("Category",
  "Hardware")]`) that CI skips without a connected adapter.
- Safety note: read-only (`listen-only`) mode by default; any transmit path
  behind an explicit configuration flag.

---

## Suggested order

1. A2/A3 dashboard (pure web work, immediately demonstrable).
2. `POST …/recover` endpoint + journal wiring polish.
3. B1 `SocketCanTransport` with `vcan0` tests (no special hardware needed).
4. B2 PEAK adapter behind `IUsbCanDevice` (needs hardware on the bench).
