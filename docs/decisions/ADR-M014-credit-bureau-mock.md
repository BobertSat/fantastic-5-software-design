# ADR-M014: Deterministic, configurable credit-bureau mock

- **Status:** Proposed
- **Date:** 2026-11-30
- **Area / owner:** Smart Mortgage scoring / member 3
- **Spec deviation:** Gap filled (the spec names a credit bureau check but defines no service)

## Context

Story 1 requires the applicant to "explicitly consent to automated credit agency background checks". SCR-07 shows "Credit Bureau Check: [ PASS ] (785/A)". The spec doesn't say which agency, what a score looks like, or what score passes. `Evaluation.pdf`, criterion 8: "External services are not specified: KYC, credit bureau, … The document neither defines them nor says to mock them." Our commitments (`EuroGlobe Bank Implementation.pdf`): "the credit bureau check will be mocked."

A mock still has to support two things:
- **Reproducible results**, for tests and for the demo: the same user must get the same score on every run, in every process.
- **A way to demo a rejection by credit score** without editing code.

## Decision

- `ICreditBureauService.GetScoreAsync(userId)` is implemented by `MockCreditBureauService`:
  - score = **620 + (first 8 bytes of SHA-256(userId bytes), read big-endian, mod 231)**, so 620–850, the usual consumer credit-score range.
  - It depends only on the user id. It **never** uses `string.GetHashCode()`, which is randomized per process (project rule).
  - Users in `Mortgages:CreditBureau:BlockedUserIds` get **450**, to demo a rejection.
- The scoring rule passes when score ≥ `Mortgages:CreditBureau:MinScore`, default **600**. Every non-blocked user therefore passes by default, and failing a user takes an explicit configuration change.
- The score is stored on the mortgage (`credit_score`) and in the SCR-07 report.
- Test oracles, computed independently with Python's `hashlib`:
  - `11111111-…-111111111111` → 624
  - `22222222-…-222222222222` → 780
- The real bureau would implement the same interface, and the mock is registered with `TryAdd`, so a real implementation wins.

## Alternatives considered

| Option | Why not |
|---|---|
| **Random score per request** | Results would be flaky: the same user could be approved, then rejected. Tests and the demo would be unreliable. |
| **Always pass** | Can't demonstrate the rejection branch that Fig. 1 and SCR-07B describe. |
| **Derive the score from income or debt** | It mixes the credit check with DTI, which is already its own rule. |
| **A real or sandbox bureau API** | No such service is available to us, and our commitment says to mock it. |
| **`string.GetHashCode()` of the id** | Randomized per process in .NET, so scores would change after every restart. |

## Consequences

- Good:
  - The same scores everywhere: in tests, on every developer machine, and in CI.
  - Rejections can be demoed by configuration only.
  - The interface is ready for a real agency.
- Bad / costs:
  - Scores are meaningless outside the demo.
  - The "/A" letter grade on SCR-07 isn't modelled; it's display only and could be derived from the number if the UI wants it.
