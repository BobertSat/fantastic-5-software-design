# ADR-L006: SCR-14's mileage tracker, documents, claim button and plate are out of scope

- **Status:** Proposed
- **Date:** 2026-12-10
- **Area / owner:** Leasing / member 4
- **Spec deviation:** Yes (parts of SCR-14 are not built)

## Context

SCR-14 ("Active Lease View") shows, besides the state, fee, next date and direct-debit account:
- "Reg: LTH-401", a registration plate;
- a mileage tracker, "[=====>-----] 2,420 / 20,000 km";
- "Docs: [ Contract PDF ] [ Insurance Card ]";
- "Actions: [ Report Incident / Claim ]". Table 8.4 binds it to `LeasingContract.id`, "Initiates accident claim handling flow", target "External / Modal".

None of these is in the MoSCoW list (§2.1) or in our commitments (`EuroGlobe Bank Implementation.pdf`, "Car leasing" and "Supplemental insurance packages").

## Decision

None of the four is built. SCR-14 shows the **yearly km limit as plain text** ("20,000 km a year") instead of the tracker.

| SCR-14 element | Why not |
|---|---|
| Mileage tracker | We store only the yearly limit the customer chose (ADR-L002). Nothing reports the km actually driven: there is no car telemetry and no odometer entry in the spec. |
| Contract PDF, Insurance Card | Documents are not in the MoSCoW list or in our implementation plan, and nothing in the spec says what they contain. |
| Report Incident / Claim | The spec itself marks it External / Modal, and the insurer is a mock (ADR-L003). There is no claim flow to start. |
| Registration plate | No data model in the spec has one. We store the VIN (`vehicles.vin`, shown on SCR-12), not a plate. |

## Alternatives considered

| Option | Why not |
|---|---|
| A tracker fed by a manual "enter odometer" form | Invents a feature the spec doesn't describe, only to fill a bar. |
| Buttons that open a "coming soon" dialog | They look like features that exist. |

## Consequences

- Good: SCR-14 shows only real data.
- Bad / costs: the screen is shorter than the wireframe.
- Follow-ups: if a telemetry or document service is ever added, the tracker and documents can be added to SCR-14 without changing the contract states.
