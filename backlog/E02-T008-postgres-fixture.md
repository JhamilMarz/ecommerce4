---
id: E02-T008
title: PostgreSQL test fixture
epic: E02
model: sonnet
commit: test(testing)
depends_on: [E02-T001]
---
## Goal
Create the `Platform.Testing` building block with a PostgreSQL fixture, so that integration tests run against the real database engine with no manual setup.
## Context (read only these)
- docs/conventions.md (Testing)
- docs/architecture.md (Repository layout)
- deploy/docker-compose.yml (postgres image)
- Directory.Packages.props
- tests/Directory.Build.props
- tests/Platform.Architecture.Tests/Platform.Architecture.Tests.csproj
- README.md (Getting started)
## Allowed paths
- src/BuildingBlocks/Platform.Testing/**
- tests/Platform.Testing.Tests/**
- Platform.slnx, Directory.Packages.props
- README.md
## Notes
- `Platform.Testing` is a library, not a test project. It must not bring a test runner into `src/`; reference only the xUnit v3 extensibility package if an interface such as `IAsyncLifetime` is needed, and check that the architecture tests still load every assembly.
- Use `Npgsql` 10.x to match .NET 10.
- From this task on, the gate needs a running Docker. GitHub-hosted Ubuntu runners already have it.
## Acceptance criteria
- [ ] The fixture starts one container per test assembly with the same image as deploy/docker-compose.yml
- [ ] It creates an empty database with a unique name per request and returns its connection string, so that test classes can run in parallel
- [ ] The container is removed when the tests end
- [ ] Without Docker, the tests fail with a message that says Docker is required; they are not skipped
- [ ] Tests prove that a query works and that two databases are isolated from each other
- [ ] No production project references `Platform.Testing`
- [ ] README lists Docker as a prerequisite of the gate
## Verification
dotnet test tests/Platform.Testing.Tests && dotnet test tests/Platform.Architecture.Tests
## Out of scope
- Fake JWT issuer (E03)
- Keycloak container for `Category=E2E` tests (E03)
