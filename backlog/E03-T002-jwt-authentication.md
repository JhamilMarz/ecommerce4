---
id: E03-T002
title: JWT authentication
epic: E03
model: opus
commit: feat(auth)
depends_on: [E03-T001]
---
## Goal
Create the `Platform.Auth` building block: every service validates Keycloak access tokens locally, every endpoint requires an authenticated user unless it opts out, and authentication and authorization failures are Problem Details with stable codes. Wire it into `Platform.Host`.
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/architecture.md (Repository layout, Request flow and authorization)
- docs/errors.md (Response format, Error types → HTTP status, Generic codes)
- docs/conventions.md (General, Naming, Logging, Testing)
- src/BuildingBlocks/Platform.Web/CLAUDE.md
- src/BuildingBlocks/Platform.Web/Problems/**
- src/BuildingBlocks/Platform.Web/PlatformWebExtensions.cs
- src/BuildingBlocks/Platform.Testing/** (fake JWT issuer)
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
- Platform.slnx
## Allowed paths
- src/BuildingBlocks/Platform.Auth/**
- tests/Platform.Auth.Tests/**
- src/Host/Platform.Host/**
- tests/Platform.Host.Tests/**
- Platform.slnx
- Directory.Packages.props
- README.md
## Notes
- `Platform.Auth` references `Platform.Web` and `Microsoft.AspNetCore.Authentication.JwtBearer`. The architecture tests select building blocks by namespace, so no rule change is expected; report it if one is.
- Options section `Platform:Auth`: `Authority` (realm URL), `Audience`. Metadata and keys come from the authority; HTTPS metadata is required outside `Development`.
- Turn off inbound claim mapping, so claims keep their JWT names (`sub`, `organization`, `roles`).
- Clock skew 30 seconds: the access token lives 5 minutes (ADR-0002).
- The JWT handler writes an empty 401 by default. Write Problem Details in the challenge event and keep the `WWW-Authenticate` header. For 403, use an authorization result handler, so later tasks get the same response.
## Acceptance criteria
- [ ] Project `Platform.Auth` (namespace `Platform.Auth`) and test project `Platform.Auth.Tests` exist and are in `Platform.slnx`
- [ ] One registration method for services and one for the middleware; `Platform.Host` calls them and `Program.cs` shows the order
- [ ] A valid token reaches the endpoint; a missing, expired, wrongly signed, wrong issuer or wrong audience token gives 401 `application/problem+json`, code `GENERAL.UNAUTHORIZED`, a `traceId`, and `WWW-Authenticate: Bearer`
- [ ] The fallback policy requires an authenticated user: an endpoint without authorization metadata gives 401 without token; `/health/live` and `/health/ready` answer without token
- [ ] A denied authorization gives 403 Problem Details with code `GENERAL.FORBIDDEN`
- [ ] Claims keep their JWT names in `HttpContext.User`
- [ ] A missing or invalid `Platform:Auth` option fails at startup with a message that names the key
- [ ] Tokens and claim values are never logged
- [ ] README explains the `Platform:Auth` settings for local development
## Verification
dotnet test tests/Platform.Auth.Tests && dotnet test tests/Platform.Host.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Current user and tenant from claims (E03-T003)
- Permissions and `RequirePermission` (E03-T005, E03-T006)
- Service-to-service tokens (E09)
- Keycloak realm, clients and mappers (E04)
