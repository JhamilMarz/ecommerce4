# 0013 — Platform module schemas are migrated by the host at startup

**Status:** Accepted (2026-12-22)

## Context
Each platform module owns one schema in the `platform` database (ADR-0001, ADR-0003). ADR-0003 covers the migrations of tenant schemas in product databases, but nothing says who applies those of the modules. Alternatives: a manual `dotnet ef database update` or a migration bundle as a deploy step. Both add a step that can be forgotten and need the SDK or an extra artifact on a single VPS.

## Decision
- The host applies the pending migrations of every module at startup, in the background, under a PostgreSQL advisory lock, so several instances can start together.
- `Platform.Persistence` does it; a module only registers its DbContext with `AddModuleDbContext`.
- The migration history table is in the schema of the module.
- The host starts even when the database is down, and tries again until it succeeds. `/health/ready` answers 503 until every module schema is up to date.
- Migrations are expand/contract compatible, as for tenant schemas.

## Consequences
- + A deploy is only a new image; development and tests need no extra step.
- − The database user of the service needs DDL rights on its own database.
- − A slow migration delays readiness.

## Revisit when
A migration takes longer than a deploy can wait, or the runtime user must lose its DDL rights → migration bundle as a deploy step.
