# Component Protection (CP) — Technical Reference

**Context:** Tufix CP Desk is an educational simulation and workflow tool for organizing legitimate component-replacement work. It simulates component-protection concepts locally — it does **not** connect to any real vehicle bus, gateway, OEM server, or diagnostic interface. This reference explains the real-world Component Protection system that Tufix CP Desk models at a conceptual level only.

---

## What Component Protection Is

Component Protection (CP) is a factory anti-theft security system that cryptographically locks major electronic control modules to a specific vehicle's Vehicle Identification Number (VIN) and central gateway. Pioneered by the Volkswagen Group (Audi, VW, Škoda, SEAT, Porsche, Bentley, Lamborghini) and also used by manufacturers such as Mercedes-Benz, CP prevents stolen parts from functioning in another car — even when the replacement module has the exact same part number.

> **Tufix CP Desk boundary:** The app simulates match/restricted-mode outcomes by comparing local record IDs only. It does not implement a production cryptographic protocol, does not store anti-theft keys or OEM credentials, and cannot unlock, adapt, code, or change a real module.

---

## How the Protocol Works

When the ignition is switched on, the central gateway polls connected control units over the vehicle's data network to verify their stored security identities. If a secondhand module from a donor car is installed, its signature fails to match the gateway, and the part immediately enters a restricted safe mode.

### Component Protection vs. Immobilizer

| Control | Scope |
|---|---|
| Component Protection (CP) | Comfort, safety, and infotainment electronics |
| Immobilizer (WFS) | Engine starting — links key, instrument cluster, and engine computer |

### Common Symptoms of Active CP

- Radios mute audio or play from one speaker
- Digital dashboards hide mileage or trip data
- Climate panels disable fans or heated seats
- Driver-assistance radars stop communicating

---

## Modules Typically Protected

Coverage expands with each newer platform generation (MQB, MLB, MEB, …) and typically spans:

| Category | Modules |
|---|---|
| Infotainment & Sound | Head units (MMI, MIB2, MIB3), displays, amplifiers, connectivity modules |
| Driver Displays & Controls | Instrument clusters, Virtual Cockpits, steering column electronics |
| Body, Lighting & Climate | Gateway modules, body control modules (BCM), HVAC panels, Matrix LED headlight controllers |
| Safety & Assistance | Airbag controllers (newer platforms), parking cameras, adaptive cruise radars |

---

## How CP Is Removed or Reset

Standard code readers cannot clear CP faults, and physically swapping memory chips risks damaging the circuit board. Legitimate removal requires an online server check to confirm the donor part is not reported stolen before pairing it to the VIN.

### Factory Diagnostic Software

Technicians use official tools such as ODIS together with a J2534 or VAS 6154 interface and active online credentials (e.g., VAG GeKo) to run an automated adaptation plan.

### Independent & Remote Services

Specialized auto electricians (e.g., CarTech UK, A1 Diagnostics Remote) offer dealer-linked unlocks, typically starting around £65–£75 per module, provided photo ID and proof of vehicle ownership are supplied.

---

## Relationship to Tufix CP Desk

Tufix CP Desk models the **workflow and record-keeping** side of legitimate component replacement — vehicle/module inventory, staged work orders, compatibility assessment, ownership review, independent referral approval, provider referral recording, closure, and an attributable audit trail. It is **not** a diagnostic, adaptation, or unlocking tool:

| Tufix CP Desk does | Tufix CP Desk does NOT |
|---|---|
| Track vehicles (last-4 VIN chars only) | Connect to CAN, LIN, FlexRay, J2534, ODIS, or OEM servers |
| Track modules (category, inventory suffix) | Send ECU commands or adaptation plans |
| Stage work orders through compatibility/ownership/referral/closure | Unlock, adapt, code, or change a real module |
| Role-based accounts with audit trail | Store anti-theft keys, OEM credentials, or full VINs |
| Simulate match/mismatch via local record IDs | Implement production cryptographic protocols |

Use Tufix CP Desk only with information you are authorized to handle. For real module replacement or adaptation, use the vehicle manufacturer's authorized procedures and provider.

---

*Reference material for Tufix CP Desk v2.0.0 — simulation workspace, local only.*