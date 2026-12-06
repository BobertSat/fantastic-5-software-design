# ADR-E002: CORS for browser frontends: any origin in Development, configured origins elsewhere

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** Environment & database setup (API host) / member 2, affects every frontend
- **Spec deviation:** Gap filled. The spec defines no client hosting; our commitment is "HTTPS for all client-server traffic".

## Context

- The spec's customer app is a web and mobile app (SCR screens); the frontend framework and its address are not decided yet.
- A browser frontend on another address (e.g. a Vite dev server on `localhost:5173`) could not call the API: the browser's
  CORS preflight was refused (405). #46 allowed any origin as a first step.
- Review of #46: "allow any" must not reach a live deployment by being forgotten.
- Login is a bearer token in the `Authorization` header (ADR-S002), not a cookie.

## Decision

- **Development:** any origin is allowed, so any frontend on any port works without setup.
- **Every other environment:** only the origins in `Cors:AllowedOrigins`: an array (`Cors__AllowedOrigins__0=https://app.example`)
  or one comma-separated value (`Cors__AllowedOrigins=https://a.example,https://b.example`). A trailing `/` is dropped,
  since browsers send origins without it. Not set means **no** origin is allowed.
- `*` outside Development stops the API at startup, so a typo can't open it to every site.
- At startup outside Development the API logs the allowed origins, or warns when there are none.
- Any header and any method. **Credentials (cookies) are never allowed**: the token goes in `Authorization`, so a page on
  another site can't call the API as a user without that user's token.
- `UseCors()` runs before authentication, so a 401 also carries the CORS header and the frontend can read it.

## Alternatives considered

| Option | Why not |
|---|---|
| Any origin everywhere (#46) | Easy to forget before going live; a live API should name its frontend. |
| A fixed list in `appsettings.json` | Ports differ per framework and developer; every new port would be a code change. |
| No CORS; serve the frontend from the API or proxy `/api` in the dev server | Ties the frontend's setup to one framework before the team chose one. |

## Consequences

- Good: frontends work locally with no setup; a deployment allows nothing until its frontend address is configured.
- Bad / costs: each deployment must set `Cors:AllowedOrigins`, or its frontend gets CORS errors.
- **Call the `https://` address.** `UseHttpsRedirection` runs before CORS, so a preflight to `http://` gets a redirect,
  which browsers refuse for preflights. (On the `http` launch profile there is no HTTPS port, so nothing is redirected.)
- Tests: `EuroGlobe.Api.Tests/CorsTests.cs` (Development: any origin, real request, no credentials; Production: only the configured origin,
  preflight and real request, nothing when not configured, comma-separated value with trailing `/`, `*` refused).
