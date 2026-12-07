# ADR-M012: The Observer's subscription is a persisted flag on the mortgage

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Smart Mortgage, Euribor Observer / member 3
- **Spec deviation:** No. It implements Fig. 7's design with persistent storage.

## Context

Fig. 7 draws the classic in-memory Observer:
- `MortgageModule` implements `EuriborPublisher` and holds `observers: VariableMortgageObserver[]`;
- each `VariableMortgage` implements `update(rate)`;
- §6.2 says "A mortgage is unsubscribed when it is finalised."

An in-memory observer list doesn't survive in our system:
- the API restarts (the list would be empty);
- several app instances may run (ADR-J003/J005), each with its own list;
- mortgages are loaded per request and not kept in memory.

## Decision

- **The subscription is `mortgages.is_subscribed_to_euribor`.** `EuriborPublisher.Subscribe(mortgage)` sets it and `Unsubscribe(mortgage)` clears it.
  - It is set when a **variable** contract is signed (SCR-09).
  - It is cleared whenever a mortgage is **closed**, repaid or terminated, by the state machine's close step (`MarkClosed`), as §6.2 requires.
- **`EuriborPublisher.NotifyObserversAsync(rate)`** loads the subscribed mortgages that are **Active or Delinquent**, wraps each in a **`VariableMortgageObserver`** (Fig. 7's observer, adapting the aggregate) and calls `Update(rate)` (ADR-M011). It returns the changes without saving, so the caller stores them together with the new Euribor in one transaction.
- The class names follow Fig. 7 (`EuriborPublisher`, `VariableMortgageObserver`, `CentralBankAdapter`) so the evaluation can trace them.

## Alternatives considered

| Option | Why not |
|---|---|
| **An in-memory observer list (literal Fig. 7)** | Lost on restart and different in every app instance, so mortgages would silently stop following Euribor. |
| **No flag: query "Active/Delinquent and variable"** | It works, but the subscription concept, and Subscribe/Unsubscribe from the spec, would disappear from the design. The flag also lets a mortgage be explicitly excluded later (e.g. a rate freeze). |
| **An event bus (`EuriborUpdated` event, spec §9.4)** | Adds asynchronous delivery and retry concerns for something one module owns completely. The in-process call keeps the update atomic with the new rate. |

## Consequences

- Good:
  - The subscription survives restarts and is shared by all instances.
  - It is queryable and visible in the API (`isSubscribedToEuribor`).
  - Closing a mortgage reliably unsubscribes it.
- Bad / costs:
  - "Subscribing" is a database write, not a method call on a live object. The pattern's intent is kept, but the mechanics differ from the textbook diagram.
  - Notification loads all subscribed mortgages at once (fine for a demo, would be batched at scale, see ADR-M011).
