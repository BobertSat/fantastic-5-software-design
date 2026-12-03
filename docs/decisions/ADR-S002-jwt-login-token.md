# ADR-S002: The login token is a signed JWT

- **Status:** Proposed
- **Date:** 2026-12-03
- **Area / owner:** Identity & Security / member 1
- **Spec deviation:** Gap filled (the spec names a token but never defines it)

## Context

- Spec (`first-lab-assignment.pdf`) §9: "Authentication uses a simple session token returned by /auth/login." §9.3: `Response 200: { "token": "abc123", "user_id": "usr_1" }`. §11.4 lists "Simple token auth" as a decision.
- Our evaluation (`Evaluation.pdf`), criterion 8: "No token details (header name, expiry)".
- Every other module needs to know who is calling (ADR-S001), and three of them already read the `sub` claim in their placeholders (e.g. ADR-M017's `HttpCurrentUser`).

## Decision

- `POST /api/auth/login` returns a **JWT** (`{ token, expiresAt, userId, kycStatus }`). The client sends it as **`Authorization: Bearer <token>`**.
- Token content: `sub` = user id (UUID), `jti`, `iat`, `nbf`, `exp`, `iss` and `aud` = `EuroGlobe`. Nothing else: the KYC status is read from the database on every check, so it is never out of date.
- Signed with **HMAC-SHA256** using `Identity:Jwt:SigningKey` (at least 32 characters). **Lifetime 60 minutes** (`Identity:Jwt:LifetimeMinutes`, 1-1440). 30 seconds of clock skew are allowed.
- The JWT bearer handler is the API's default authentication scheme (`app.UseAuthentication()`). It runs on every request: a valid token sets the user, anything else leaves the request anonymous. Endpoints then return 401 `UNAUTHENTICATED` themselves (ADR-M018 format), as the mortgage module already does. Inbound claim mapping is off, so `sub` stays `sub`.
- **Signing key:** never committed.
  - In **Development**, an empty key means a random key per app start. Tokens stop working after a restart, which is fine locally.
  - **Outside Development**, an empty key does not stop the app from starting (teammates' tests start the API in Production without one). Only issuing or checking a token fails, with a message pointing here. A key shorter than 32 characters fails at startup.
- Token times come from the real system clock (`TimeProvider`), not `IClock`. Like the ids in ADR-M003, they are security times, not business times, so a simulated clock (ADR-J002) must not affect them.
- Passwords are hashed with ASP.NET Core's `PasswordHasher` (PBKDF2-HMAC-SHA512, 100,000 iterations, salted). An older hash format is upgraded on the next successful login. Wrong password and unknown email give the same 401 `INVALID_CREDENTIALS`, and an unknown email still runs one hash check so the response time doesn't reveal which emails are registered.

## Alternatives considered

| Option | Why not |
|---|---|
| **Random session id stored in a table** (the literal "session token") | Every request from every module would need a database lookup in the identity schema. Logout would be easy, but nothing in the spec needs it. |
| **ASP.NET Core Identity** (full framework with its own tables) | Brings many tables and features we don't use (roles, external logins, lockout UI) and its own schema conventions that clash with ADR-M001. |
| **Cookies** | The client is a separate React app (team decision), and a bearer header is simpler to use from React and from `.http` files. |
| **Put KYC status in the token** | It would be stale until the token expires: a user who finishes 2FA would still look Pending for up to an hour. |
| **Fail startup without a key everywhere** | Breaks teammates' API tests that start in Production without identity settings. |

## Consequences

- Good:
  - No database call to check a token, so every module can use `ICurrentUser` cheaply.
  - The mortgage, leasing and vault placeholders that read `sub` work with real tokens immediately.
  - Matches the spec's response shape (`token`, `user_id` → `userId`) with only additions.
- Bad / costs:
  - No logout or revocation: a token stays valid until it expires (max 60 minutes by default).
  - Production needs `Identity:Jwt:SigningKey` set (environment variable `Identity__Jwt__SigningKey`).
- Follow-ups:
  - 2FA (next PR): login will also need a TOTP code once 2FA is set up (spec §3.4, SCR-02).
