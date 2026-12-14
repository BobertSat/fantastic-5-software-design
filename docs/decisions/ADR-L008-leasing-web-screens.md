# ADR-L008: Leasing web screens (SCR-11 to SCR-14)

- **Status:** Proposed
- **Date:** 2026-12-10
- **Area / owner:** Web frontend, leasing screens / member 4 (frontend conventions: ADR-F001, layout as ADR-M024)
- **Spec deviation:** Yes. SCR-12 shows the fee on the next step, SCR-13 shows the checks' results only after acceptance, and the catalog has no filters.

## Context

The spec draws SCR-11 (catalog), SCR-12 (builder wizard with a "real-time calculated" fee), SCR-13 (facade verification) and SCR-14 (active lease), Table 8.4. The API (ADR-L004) prices a configuration only when it creates the Draft contract, and has no endpoint for the allowed terms and kilometres.

## Decision

- **Routes:** `/leasing` lists the customer's leases and quotes (Drafts can be continued from there; ADR-L007 keeps them off the dashboard), and is the "Leasing" nav link. `/leasing/catalog` is SCR-11, `/leasing/new?vehicle={id}` is SCR-12. `/leasing/{id}` shows **the step the contract's state allows** (ADR-L001), as ADR-M024 does for mortgages: Draft is SCR-13, Rejected is the refusal, Active and Closed are SCR-14. A reload always lands on the right step.
- **Code layout** as ADR-M024: API calls and types in `src/api/leasing.ts`, screens in `src/pages/leasing/`; the shared files get one route block and one nav link each.
- **SCR-11:** price, dealer and stock per car. A car with no stock can't be configured (the dealer check would refuse it anyway). No make/fuel filters and no "From EUR …/mo": the catalog has four cars, and a price needs a full configuration.
- **SCR-12:**
  - term, kilometres, base insurance (required), the two add-ons, the down payment and the account to pay from;
  - the down payment starts at 10 % of the price, as on SCR-12; 0 is allowed (ADR-L002);
  - only the customer's own active EUR accounts are offered (no vault accounts, ADR-L004);
  - the terms (24, 36, 48 months) and kilometres (15,000, 20,000, 30,000) are the API's defaults, written in the page. If the configuration ever differs, the builder's field errors list the allowed values;
  - **the fee is shown on the next step**, after "Build and review the quote" creates the Draft. The builder's field errors (400 `LEASING_VALIDATION`) appear next to their fields.
- **SCR-13:** the quote (fee, terms, insurance and its share of the fee) and what is taken on acceptance: the down payment plus the first fee, from which account. The three checks are listed as "checked when you accept"; acceptance needs the authenticator code.
  - **Active:** all three checks shown as OK once, above SCR-14.
  - **Rejected:** the reason, and the checks from `failedCheck` (ADR-L004): the ones before it OK, it "Refused", the ones after it "Not checked", because the facade stops at the first refusal (ADR-L003). Without `failedCheck` (an API before it, or a reason the API doesn't know) only the reason is shown. The page says nothing was charged.
- **SCR-14:** state, monthly fee, next payment, payments made, the direct-debit IBAN, the car and VIN, the insurance with its add-ons, and the yearly km limit as text. No tracker, documents, claim button or plate (ADR-L006). The contract response has ids only, so the car comes from the catalog and the IBAN from `GET /api/accounts`.
- **Texts are for customers:** known error codes get their own message; anything else shows the API's message.

## Alternatives considered

| Option | Why not |
|---|---|
| A preview endpoint for a live fee | One more backend endpoint only for typing feedback; the quote is one click away and is stored anyway. |
| Compute the fee in the browser | It would duplicate the decimal fee formula (ADR-L002) and could drift by a cent. |
| `GET /api/leasing/options` for terms and km | A backend change for values that don't change; the builder already reports the allowed ones. |

## Consequences

- Good: every amount on screen is the API's.
- Bad / costs: the customer sees the fee only after building the quote; every quote is stored as a Draft.
