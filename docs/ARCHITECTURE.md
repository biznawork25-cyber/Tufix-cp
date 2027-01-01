# Tufix CP — Component Protection & Recovery Architecture

Design philosophy: **strong anti-theft security + fail-safe, non-destructive serviceability.**
No destructive anti-theft wipes, no over-locking, no live OEM cloud dependency.

---

## 1. System Overview

```mermaid
graph TB
    subgraph Vehicle
        GW[Master Gateway ECU<br/>holds gateway ECDSA P-256 key ring<br/>signs certificates + service tokens]
        E1[Slave ECU<br/>Engine]
        E2[Slave ECU<br/>Infotainment]
        E3[Slave ECU<br/>ADAS Camera]
        E4[Slave ECU<br/>A/C Control]
        GW --- E1
        GW --- E2
        GW --- E3
        GW --- E4
    end

    subgraph Workshop
        DT[Diagnostic Tool<br/>UDS client over CAN]
        PUB[Gateway Public Key<br/>distributed to workshops<br/>offline token/cert verification]
        ECU_SIM[ECU Simulator<br/>FakeCanTransport — test-first]
    end

    DT -- "CAN / OBD-II<br/>0x27 SecurityAccess<br/>0x31 RoutineControl" --> GW
    DT -.-> ECU_SIM
    PUB -.-> DT

    subgraph StateMachine["Per-Component State Machine"]
        U((Unpaired)) -->|PairingSucceeded| V((Verified))
        U -->|PairingAttemptsExhausted| T((TamperLocked))
        U -->|TamperDetected| T
        V -->|EnterServiceRequested| S((ServiceMode))
        V -->|CrashSignalDetected| C((CrashLatched))
        V -->|TamperDetected| T
        S -->|ExitServiceCommitted| V
        S -->|CrashSignalDetected| C
        S -->|TamperDetected| T
        C -->|SafetyFlagsCleared<br/>SafetyVerificationReport| V
        T -->|TamperUnlockAuthorized<br/>Admin token + cooldown| V
    end
```

### Interaction flow

```
 Diagnostic Tool                 Master Gateway                 Slave ECU
      |                               |                            |
      |-- 0x10 DiagnosticSession ---->|                            |
      |<-- positive ------------------|                            |
      |-- 0x27 seed/request --------- >|                            |
      |<-- seed ----------------------|                            |
      |-- key (device-bound) -------->|                            |
      |<-- positive ------------------|                            |
      |-- 0x31 Pairing routine ------>| challenge (nonce) -------->|
      |                               |<-- signed response --------|
      |                               | verify + issue cert        |
      |<-- 0x71 routine result ------|                            |
      |                               |-- component == Verified -->|
```

---

## 2. Solution Structure

```
TufixCp/
├── TufixCp.sln
├── TufixCp.csproj               # Web app (Tufix CP Desk — workflow UI, simulation only)
│   ├── Program.cs               #   Kestrel, Serilog, OpenTelemetry, HealthChecks, SignalR,
│   │                             #   CSP/CSRF/security-hardening middleware, endpoint mapping
│   ├── Endpoints/               #   Minimal API endpoints (auth, users, vehicles, modules,
│   │                             #   work orders, simulator, component, audit, state, health)
│   ├── Hubs/                    #   SignalR hubs (TufixHub — real-time work-order updates)
│   ├── Services/                #   App-level services (auth, store, session, rate limiting,
│   │                             #   security hardening, validation, simulation)
│   ├── Models/                  #   Users, work orders, audit events, domain models
│   └── wwwroot/                 #   Static UI (PWA: manifest, service worker, vanilla JS)
│
├── Dockerfile                   #   Multi-stage: build → test → publish → distroless runtime
├── docker-compose.yml           #   Single-node deployment with named data volume
├── .github/workflows/ci-cd.yml  #   Build (warnings-as-errors), test, publish, Docker to GHCR
├── install-ubuntu.sh            #   Ubuntu one-line installer (.NET 9 SDK, systemd user service)
├── SECURITY.md                  #   Honest security model, controls, out-of-scope, reporting
├── TufixCp.Domain/              #   Zero-dependency class library (net9.0)
│   ├── Components/
│   │   ├── ComponentState.cs        # Unpaired | Verified | CrashLatched | ServiceMode | TamperLocked
│   │   ├── ComponentStateMachine.cs # Explicit transition table — fail-safe by construction
│   │   ├── VehicleComponent.cs      # Immutable aggregate record (trivial snapshot/rollback)
│   │   └── ComponentTransaction.cs  # Begin(journal backup) → Stage → Commit/rollback + boot recovery
│   ├── Pairing/
│   │   ├── PairingModels.cs         # Challenge, Certificate, PairingResult, failure reasons
│   │   └── PairingService.cs        # Challenge-response, single-use nonces, attempt lockout
│   ├── Security/
│   │   └── GatewayKeyRing.cs        # ECDSA P-256; encrypted PKCS#8 export; public key for workshops
│   ├── Latches/
│   │   ├── LatchModels.cs           # SafetyEvents vs TamperEvents — never conflated
│   │   └── CrashLatchManager.cs     # Safety-verified crash-flag clearing; tamper cooldown (2^n)
│   ├── Tokens/
│   │   ├── ServiceTokenModels.cs    # Role ceilings, [Flags] operations, handoff depth ≤ 3
│   │   ├── ServiceTokenIssuer.cs    # Issue / CreateHandoff (offline-signed)
│   │   ├── ServiceTokenValidator.cs # Offline validation + revocation set
│   │   └── Base64UrlCodec.cs        # local codec
│   └── Diagnostics/
│       ├── ICanTransport.cs         # Hardware abstraction: SendAsync / ReadAsync(timeout)
│       ├── CanFrame.cs              # Wire format + CRC-32 validation
│       ├── Crc32.cs                 # IEEE CRC-32
│       ├── UdsModels.cs             # Service IDs, NRCs, DTC entries
│       ├── IUdsDiagnosticService.cs
│       └── UdsClient.cs             # Deadline loops, frame timeouts, NRC mapping
│
├── TufixCp.Domain.Tests/        #   xUnit unit tests for domain logic
└── docs/
    └── ARCHITECTURE.md          #   this file
```

**Standard .NET only** — `System.Security.Cryptography`, `System.Text.Json`, `System.IO`.
Zero NuGet packages in the domain library. The web app references NuGet packages for
OpenTelemetry, Serilog, SignalR, HealthChecks, and Swashbuckle (all declared in
`TufixCp.csproj`).

---

## 3. Fail-Safe Design Rules

| Rule | Implementation |
|---|---|
| No auto-wipe to Unpaired | No transition in the table goes **to** `Unpaired`. Nothing in the domain can unpair a component. |
| Crash latch is safety, not theft | `SafetyEvent`s and `TamperEvent`s live in separate collections; crash flags clear only after a complete `SafetyVerificationReport` (HV isolation + no active crash signals + post-crash self-test). |
| Tamper lock is escapable | Admin token + unlock code + exponential cooldown (`min(2^n s, 1 h)`) → back to Verified. Lockout never bricks hardware. |
| Transactional writes | Backup is journaled **before** mutation; commit is refused past the deadline and rolls back; `Recover()` restores the pending backup on boot after power loss. |
| Offline-first tokens | Gateway-signed envelopes verify with the public half alone; handoff chains are capped at depth 3 with subset operations and expiry ≤ parent. |
| Fail-closed authorization | Default unlock-code validator is `_ => false`; unknown roles get zero operations. |

---

## 4. Token Role Matrix

| Operation | Technician | MasterTech | Admin |
|---|:---:|:---:|:---:|
| ReadDiagnostics | ✓ | ✓ | ✓ |
| EnterServiceMode | | ✓ | ✓ |
| ExitServiceMode | | ✓ | ✓ |
| ClearCrashFlags | | | ✓ |
| WriteConfiguration | | | ✓ |
| UnlockTamper | | | ✓ |

Tokens are time-limited (default 72 h, max 30 d), VIN-scoped, single-role, and
handoff-transferable downward only.
