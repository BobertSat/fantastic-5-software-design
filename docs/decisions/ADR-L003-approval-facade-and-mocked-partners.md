# ADR-L003: Approval facade with mocked insurer and dealer

- **Status:** Proposed
- **Date:** 2026-11-29
- **Area / owner:** Leasing / member 4
- **Spec deviation:** Gap filled (the spec names the checks but not their rules, order or outcomes)

## Context

Before a lease starts, three parties must agree. The spec (`first-lab-assignment.pdf`):
- §4.2, Fig. 2: approval checks the customer's balance, the insurance and the dealer. If any check fails, the contract is not activated.
- §6.5, Fig. 10: `LeasingFacade.ApproveLeasing` hides these three subsystems behind one call.

The spec doesn't say in which order the checks run, what each one accepts, or what the customer is told. There is no real insurer or dealer to call; our implementation plan (`EuroGlobe Bank Implementation.pdf`) says both are mocked.

## Decision

- `LeasingFacade.ApproveLeasingAsync(contract, vehicle)` returns `ApprovalDecision(Approved, Reason)`. The checks run in a fixed order and **stop at the first failure**:

  | # | Check | Rejects when | Reason |
  |---|---|---|---|
  | 1 | Balance (`IAccountService.GetAvailableBalanceAsync`) | available balance < down payment + monthly fee | `Insufficient balance for the down payment and first payment` |
  | 2 | Insurer (`IInsuranceService`) | the mock: vehicle price > `Leasing:Mocks:MaxInsurableVehiclePrice` (default 100,000) | `Insurer declined: vehicle value above insurable limit` |
  | 3 | Dealer (`IDealerService`) | the mock: stock is 0 | `Dealer: vehicle not available` |

- **Order:** our own, internal check first, then the outside parties. A customer who can't pay never causes a request to the insurer or the dealer, and the insurer is asked before the dealer is asked to hold a car.
- **The facade only decides.** It never changes the contract and never moves money. The leasing service applies the decision: `Reject(reason)`, or debit the down payment and first payment and `Activate` (ADR-L004). This keeps the facade free of side effects, so it is safe to call and easy to test.
- The insurer and dealer are interfaces in the leasing module with mock implementations, registered in `AddLeasingModule`. A real integration replaces only the registration.
- The dealer mock checks stock but doesn't reduce it, so the demo catalog never runs out. Reserving a car is the real dealer's job.
- The balance check is read-only. It can still pass and the debit fail a moment later (another payment in between); ADR-L004 handles that case.

## Alternatives considered

| Option | Why not |
|---|---|
| **Run all three checks and report every failure** | Calls outside parties for a customer who already failed, and the spec says one failure is enough to stop. |
| **Facade also activates the contract and takes the payment** | Mixes the decision with side effects, so a failed save could leave money taken with no record of why. |
| **Reserve the balance (`ReserveAsync`) during approval** | The debit follows immediately in the same request, so a reservation adds a release path without protecting anything. |
| **Call the services directly from the service, no facade** | The spec's design (Fig. 10) is a facade, and the service would grow three dependencies and their ordering rules. |

## Consequences

- Good:
  - One place defines what "approved" means, and each rejection carries a reason the customer can read.
  - The facade's tests need only simple fakes.
- Bad / costs:
  - The mocks are deliberately simple: a price limit and a stock count.
- Follow-ups:
  - The service (ADR-L004) stores the rejection reason on the contract and audits the decision.
