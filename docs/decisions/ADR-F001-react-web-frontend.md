# ADR-F001: React web frontend in `frontend/`

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Web frontend / member 5 (team lead); every module owner adds their screens
- **Spec deviation:** None. The spec's screens (SCR-xx) need a client; it doesn't name a technology.

## Context

- The API is complete enough to demo (login with 2FA, accounts, investments, dashboard), but there is no UI.
- The team knows C#; a frontend should be small, typed and easy to add screens to in parallel.
- The API signs users in with a JWT bearer token (ADR-S002) and reports errors as problem details with a `code`.

## Decision

- **React + TypeScript + Vite** in `frontend/` at the repository root, separate from the .NET solution.
- **Talks only to the public API** (`/api/...`), like any other client. No shared code with the backend; the JSON
  shapes are mirrored by hand in `src/api/types.ts`, each pointing to its C# record.
- **Development:** Vite forwards `/api` to the local API (`http://localhost:5000`), so the browser sees one origin
  and no CORS is needed locally. The deployed setup (CORS, PR #46) is decided with deployment.
- **Login token:** kept in `sessionStorage` (survives a refresh, gone when the tab closes, never in a URL), dropped
  at its expiry time and on any 401.
- **No UI library or chart library** for now: plain CSS and a small SVG chart keep the bundle and the learning curve
  small. Can be revisited if screens need more.
- **Tests:** Vitest + Testing Library with a fake `fetch`; coverage gate 70% like the backend.
- One PR per screen or flow, each with its tests.

## Alternatives considered

| Option | Why not |
|---|---|
| Blazor | Same language as the backend, but much less help/examples for us and a heavier first load; React was the team's ask. |
| Next.js | Server-side rendering isn't needed for a signed-in banking app, and it adds a second server to deploy. |
| Token in `localStorage` | Stays around after the browser closes; sessionStorage is enough for a banking session. |
| Generate types from OpenAPI | Worth it later; for now hand-written types are simpler and reviewed with each screen. |

## Consequences

- Good: screens can be built and tested without running the API; adding a screen is a page + a route.
- Bad: types can drift from the API; each PR that changes an API response must update `types.ts`.
- Follow-ups: other modules' screens (accounts and transfers, cards, mortgages, leasing, vaults),
  deployment (API + frontend, real keys, CORS origins).
