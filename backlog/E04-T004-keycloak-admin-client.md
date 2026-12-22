---
id: E04-T004
title: Keycloak Admin API client
epic: E04
model: sonnet
commit: feat(keycloak)
depends_on: []
---
## Goal
Create the building block `Platform.Keycloak`: options, a cached service account token and an `HttpClient` registration for the Admin API. Tenants uses it now, Identity (E05) and Access (E06) later, so that token handling exists once.
## Context (read only these)
- docs/adr/0002-authentication-authorization.md
- docs/conventions.md (General, Logging, Testing)
- docs/architecture.md (Repository layout)
- src/BuildingBlocks/Platform.Auth/PlatformAuthOptions.cs
- src/BuildingBlocks/Platform.Auth/PlatformAuthOptionsValidator.cs
- src/BuildingBlocks/Platform.Auth/PlatformAuthExtensions.cs
- src/BuildingBlocks/Platform.Auth/Platform.Auth.csproj
- Platform.slnx
- Directory.Packages.props
## Allowed paths
- src/BuildingBlocks/Platform.Keycloak/**
- tests/Platform.Keycloak.Tests/**
- Platform.slnx
- Directory.Packages.props
## Notes
- Options `Platform:Keycloak`: `BaseUrl`, `Realm`, `ClientId`, `ClientSecret`. `BaseUrl` is separate from the authority of `Platform.Auth`, because the service reaches Keycloak on the internal network.
- Usage: `services.AddKeycloakAdminClient<TClient>()` registers a typed client whose base address is `<BaseUrl>/admin/realms/<Realm>/`.
- Grant: client credentials at `<BaseUrl>/realms/<Realm>/protocol/openid-connect/token`.
- BCL only: `IHttpClientFactory`, a `DelegatingHandler` and `System.Text.Json` source generation. No Keycloak SDK.
## Acceptance criteria
- [ ] Missing or invalid options stop the host at startup with a message that names the key and never the value
- [ ] Concurrent calls ask for one token; it is reused until 30 s before it expires (test with `FakeTimeProvider`)
- [ ] A 401 of the Admin API renews the token and repeats the request once, with its body; a second 401 is returned to the caller
- [ ] A failed token request throws `HttpRequestException` without credentials or the response body in the message
- [ ] Timeout of 10 s per attempt; no retry of requests that Keycloak may have executed
- [ ] No token, credential or body in the logs; a test checks it at `Trace` level, including the logs of `IHttpClientFactory`
- [ ] Tests use a stub `HttpMessageHandler`, without Docker; `CLAUDE.md` of at most 40 lines
## Verification
dotnet test tests/Platform.Keycloak.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Organization operations (E04-T006)
- Users (E05)
- Tokens between platform services (E09)
