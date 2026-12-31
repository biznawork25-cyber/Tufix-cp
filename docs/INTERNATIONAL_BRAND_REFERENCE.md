# International Car Brand Reference — Simulated Data

**Scope:** Tufix CP Desk simulation reference data.  
**Status:** Educational / workflow simulation only — NOT real vehicle data.  
**Safety boundary:** These are example inventory entries used to illustrate the
workflow. They do **not** contain real VINs, real module serial numbers, OEM
credentials, anti-theft keys, or any live vehicle data. The application does
not connect to any vehicle bus, gateway, or OEM server.

---

## Purpose

This document lists example vehicle makes and module categories used as
simulated reference data when populating the Tufix CP Desk workspace. It
covers brands commonly found internationally so users outside a single
manufacturer's ecosystem can exercise the workflow with familiar names —
strictly as placeholders in a local simulation.

---

## Example vehicle makes (simulated placeholders)

| Region | Makes (examples) |
|--------|------------------|
| Europe / VW Group | Volkswagen, Audi, Škoda, SEAT, Porsche, Bentley, Lamborghini |
| Europe / Mercedes-Benz | Mercedes-Benz, Smart, Maybach |
| Europe / BMW Group | BMW, Mini, Rolls-Royce |
| Europe / Stellantis | Peugeot, Citroën, DS Automobiles, Opel, Vauxhall, Fiat, Alfa Romeo, Lancia, Jeep, Dodge, Chrysler, Maserati |
| Europe / Renault Group | Renault, Dacia, Alpine |
| Europe / Other | Volvo, Polestar, Saab (historic), Jaguar, Land Rover, MINI |
| Asia / Japan | Toyota, Lexus, Honda, Nissan, Infiniti, Mazda, Mitsubishi, Subaru, Suzuki, Daihatsu, Isuzu |
| Asia / South Korea | Hyundai, Kia, Genesis, SsangYong |
| Asia / China | BYD, Geely, MG, NIO, XPeng, Li Auto, Changan, Haval, Great Wall, Polestar (China), Lynk & Co |
| North America | Ford, Lincoln, Chevrolet, GMC, Cadillac, Buick, Tesla, Rivian, Lucid |
| South America | Various regional assemblers of the above |
| Oceania | Various regional assemblers / importers of the above |
| Middle East / Africa | Various regional assemblers / importers of the above |

> **Note:** This list is not exhaustive and is not an endorsement, affiliation,
> or certification by any manufacturer. Names are used only as illustrative
> simulation labels.

---

## Example module categories (simulated)

| Category | Typical modules (examples) |
|----------|----------------------------|
| Infotainment & sound | Head unit, display, amplifier, telematics control unit, connectivity module |
| Driver displays & controls | Instrument cluster, virtual cockpit, steering column electronics, head-up display |
| Body, lighting & climate | Body control module (BCM), gateway module, HVAC panel, matrix LED headlight controller, lighting control module |
| Safety & assistance | Airbag controller, parking camera, adaptive cruise radar, lane-keep assist module, blind-spot monitor |
| Powertrain & chassis | Engine control module, transmission control module, brake control module, electric power steering |
| Other | Any additional module category the user defines locally |

---

## How to use in Tufix CP Desk

1. Sign in to the local workspace at `http://localhost:5080`.
2. Use **Vehicles** → **New vehicle** to add a record. Enter only a shop label,
   make, model, year, and the **last four VIN characters only**. Full VINs are
   rejected by server-side validation.
3. Use **Modules** → **New module** to add a record. Select a category and enter
   an inventory suffix (4 characters). No full serial numbers.
4. Create a **Work order** and advance it through compatibility, ownership,
   referral, and closure stages — all local simulation steps.

No data is sent to any manufacturer, OEM server, or external provider.

---

## Disclaimer

Tufix CP Desk and this reference document are not associated with, endorsed by,
or affiliated with any vehicle manufacturer listed. Brand names are trademarks
of their respective owners. Use is limited to local workflow simulation and
education. For real component replacement, adaptation, or unlocking, use the
vehicle manufacturer's authorized procedures and provider.

---

*Tufix CP Desk v2.0.0 — simulation workspace, local only.*