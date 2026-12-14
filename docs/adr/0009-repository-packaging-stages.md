# 0009 — Repository and packaging stages (A → B)

**Status:** Accepted — **Stage A active** (2026-12-14)

## Context
Products should eventually live in their own repos so agents working on a product only see that product (smaller context, no accidental edits to the platform). Publishing to nuget.org is not wanted; local-first preferred. The platform API will change often until v1.0.

## Decision
### Stage A (now)
- Monorepo: building blocks + platform modules + `samples/Products`, linked with `ProjectReference`.
- Boundary enforced by architecture tests, `Allowed paths` in tasks, and the reviewer agent.
- `samples/Products` behaves as a separate product (own host, DB, container) to prove the pattern.
### Stage B (when triggered)
- Building blocks packed with `dotnet pack` and published to **GitHub Packages (private)** — not nuget.org.
- Local folder feed with `-dev` versions for working on platform and a product at the same time.
- Each product in its own repo, created from a `dotnet new` template containing: `NuGet.config`, `Directory.Packages.props`, L0 `CLAUDE.md`, and **`PLATFORM.md`** (short guide to the platform public API: permissions, current tenant/user, Result/errors, events, money/time).
- Agents in product repos never read platform source; packages are a hard context boundary.

### Microservices
Independent from this ADR: each product is already its own service; extracting a module follows ADR-0001.

## Consequences
- + Fast iteration now; small, safe contexts later.
- − Stage B adds versioning work (SemVer, changelog for building blocks).

## Revisit when (trigger for Stage B)
Platform `v1.0.0` tagged **and** the first real product (not the sample) starts. Then: update this ADR status, `docs/roadmap.md`, and `CLAUDE.md` "Current stage".
