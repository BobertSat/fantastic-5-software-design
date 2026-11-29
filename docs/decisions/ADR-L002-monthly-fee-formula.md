# ADR-L002: Monthly leasing fee formula and default pricing parameters

- **Status:** Proposed
- **Date:** 2026-11-29
- **Area / owner:** Leasing / member 4
- **Spec deviation:** Gap filled (the spec shows one example price but no formula)

## Context

The customer configures a lease and sees a monthly price before signing. The spec (`first-lab-assignment.pdf`):
- §6.4, Fig. 9: `LeasingContractBuilder` sets the car, duration, annual mileage, insurance and down payment, then builds the contract.
- §11.1: insurance is mandatory.
- The traceability table lists supplemental insurance add-ons as a Decorator.
- The worked example: a EUR 56,200 car with EUR 5,620 down, 36 months, 20,000 km a year and Full Kasko costs about **EUR 429 a month**.

The spec never says how that price is calculated, what terms and mileages are allowed, or what the insurance costs.

## Decision

**Formula** (`PaymentCalculator`, pure):

```
financed  = price - downPayment
residual  = round2(price * residualPercent(term, km) / 100)
monthly   = round2( (financed - residual) / term          -- depreciation
                  + (financed + residual) * moneyFactor   -- finance charge
                  + insurance.MonthlyPrice() )
residualPercent(term, km) = ResidualPercentByTerm[term]
                          - ceil(max(0, km - BaseAnnualKm) / MileageStepKm) * ResidualReductionPercentPerStep
```

- Rounding is to cents with `MidpointRounding.AwayFromZero`. The residual is rounded on its own first, because it is stored and shown as an amount of money.
- A started mileage step counts as a whole one (16,000 km a year is priced like 20,000).
- The down payment may be **0 up to price minus residual**. A larger one would make the depreciation part negative: the customer would pay less than the car loses in value. The contract constructor guards the same rule.

**Insurance (Decorator).** `BaseInsurance` (Full Kasko or Franchise) is the mandatory core. `ExtendedWarranty` and `TravelCoverage` extend `InsuranceDecorator` and each add their price to the wrapped package, so any combination works without a class per combination.

**Builder.** `LeasingContractBuilder.Build()` checks everything at once and throws one `LeasingValidationException` (code `LEASING_VALIDATION`) with every error, keyed by field (`vehicleId`, `termMonths`, `annualKm`, `downPayment`, `insurance`, `customer`). On success it returns a `Draft` contract with the time from `IClock`. The contract stores a snapshot of the price, residual, insurance choice and insurance price, so later catalog or option changes don't change a signed contract.

**Default parameters** (section `Leasing`, all overridable):

| Key | Default |
|---|---|
| `AllowedTermMonths` | 24, 36, 48 |
| `AllowedAnnualKm` | 15000, 20000, 30000 |
| `ResidualPercentByTerm` | 24: 78, 36: 72, 48: 66 |
| `BaseAnnualKm` / `MileageStepKm` | 15000 / 5000 |
| `ResidualReductionPercentPerStep` | 2 |
| `MoneyFactor` | 0.000625 (about 1.5 % APR, money factor x 2400) |
| `InsurancePrices` | FullKasko 60, Franchise 40, ExtendedWarranty 15, TravelCoverage 8 (EUR a month) |

A list or map set in configuration replaces the default instead of being merged. Invalid values (non-positive terms or prices, a term without a residual, a residual outside 0–100 % for an allowed term and mileage, a money factor outside 0–0.01) stop the app at startup with a message naming the key, like the jobs module does.

**The spec example with these defaults:**

| Step | Value |
|---|---|
| financed | 56,200 - 5,620 = 50,580.00 |
| residual % | 72 - 1 step x 2 = 70 % |
| residual | 56,200 x 0.70 = 39,340.00 |
| depreciation | (50,580 - 39,340) / 36 = 312.2222 |
| finance | (50,580 + 39,340) x 0.000625 = 56.2000 |
| insurance | Full Kasko 60.00 |
| **monthly fee** | 428.4222 → **EUR 428.42** (spec: about EUR 429) |

**An honest note.** Matching EUR 429 needs a high residual: 70 % of the price after three years. Typical market values for 36 months are closer to 50–60 %. With a 55 % residual the same car would cost about EUR 657 a month. We keep the high residual so the demo matches the spec's number, and the value is one setting away from being realistic.

## Alternatives considered

| Option | Why not |
|---|---|
| **Annuity (loan) formula** | It ignores the residual value, which is what makes leasing cheaper than a loan. It also can't reach EUR 429 on a EUR 50,580 balance over 36 months. |
| **Flat percentage of the price** | Ignores term, mileage and down payment, so the configurator options would not change the price. |
| **Down payment from 0 to the full price** | Allows a negative depreciation part (see above). |
| **One class per insurance combination** | Four combinations today, double with every new add-on. Decorators compose instead. |
| **Throw on the first validation error** | The customer would fix one field at a time. Collecting all errors gives one complete answer. |

## Consequences

- Good:
  - The spec example comes out at EUR 428.42, within one euro of the spec.
  - Every configurator choice visibly changes the price (more km or a shorter term costs more, a bigger down payment costs less).
  - New add-ons are one small decorator class plus a price.
- Bad / costs:
  - The default residuals are higher than the market's.
  - No credit scoring or per-customer rate: everyone gets the same money factor.
- Follow-ups:
  - The approval facade (ADR-L003) uses the stored fee for its balance check.
  - The API (ADR-L004) maps `LeasingValidationException` to HTTP 400.
