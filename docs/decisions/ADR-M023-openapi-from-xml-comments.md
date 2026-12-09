# ADR-M023: OpenAPI descriptions and examples from XML comments; errors documented as problem JSON

- **Status:** Proposed
- **Date:** 2026-12-06
- **Area / owner:** API documentation (`EuroGlobe.Api` project setting, mortgage endpoints) / member 3
- **Spec deviation:** No (the spec has no API documentation requirement; our evaluation asked for clearer API contracts)

## Context

`/openapi/v1.json` (ASP.NET Core `AddOpenApi`) listed our endpoints with no descriptions or examples. Every error response appeared as untyped `application/json` or `text/plain`. But our errors are RFC 7807 problem details with a `code` (ADR-M018).

The React screens (Phase 13) and teammates calling our endpoints have to read the C# to know what a field means or what an error looks like. `Evaluation.pdf`, criterion 8, criticises the spec's API for undefined bodies and errors, and we shouldn't repeat that.

The Swagger UI / Scalar choice is still an open team question (CLAUDE.local.md §4). The document itself is useful without a UI: REST clients, code generators and IDEs read it.

## Decision

- **XML comments become the documentation.**
  - `GenerateDocumentationFile` is turned on in `EuroGlobe.Api` and `EuroGlobe.Mortgages`. In .NET 10, `Microsoft.AspNetCore.OpenApi` copies `<summary>`, `<param>` and `<example>` into the document automatically.
  - Warnings for members without comments (CS1591) and for partly documented parameters (CS1573) are turned off. Nobody has to document every member, and teammates' builds get no new warnings.
- **Every mortgage operation has a summary, and every parameter a description.** Every request body field has an `<example>`, taken from the SCR-06 example and our oracle values.
- **Errors:** `[ProblemResponse(status)]`, a small `ProducesResponseType` subclass, documents each error status as `application/problem+json` with the `ProblemDetails` schema, instead of `[ProducesResponseType(status)]`.
- **Tests** (`OpenApiDocumentTests`) guard this:
  - all 15 mortgage and admin operations are listed and summarised;
  - every parameter is described;
  - every 4xx is problem JSON;
  - every request field has an example.
- No UI is added here. That stays a team decision.

## Alternatives considered

| Option | Why not |
|---|---|
| **Swashbuckle with its own annotations** | It's a second OpenAPI stack beside the built-in one, and pulls in an extra package. The built-in generator already reads XML comments in .NET 10. |
| **`[EndpointDescription]` / `[Description]` attributes** | They repeat what the XML comments already say. Examples would need schema transformers. |
| **A schema/operation transformer in `Program.cs`** | It changes the shared startup file (member 2) for something attributes and comments do locally. |
| **Document a custom `MortgageProblem` schema with `code`** | ProblemDetails allows extension members. ADR-M018 documents `code`, and one schema stays reusable by every module. |

## Consequences

- Good:
  - The document explains itself.
  - Teammates get descriptions for their endpoints too, as soon as they write XML comments.
  - Error bodies are typed for client generators.
  - Tests stop the documentation from silently decaying.
- Bad / costs:
  - The doc comments are now user-facing, so they must stay accurate.
  - The `EuroGlobe.Api` project setting is shared. It only adds an XML file to the build output and suppresses two warnings.
