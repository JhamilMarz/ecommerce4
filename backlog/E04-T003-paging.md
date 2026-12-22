---
id: E04-T003
title: Paged queries
epic: E04
model: sonnet
commit: feat(persistence)
depends_on: [E04-T002]
---
## Goal
Give every list endpoint the same paging: a page request with limits and one method that turns an ordered query into a page. The tenant list is its first user.
## Context (read only these)
- docs/conventions.md (Persistence, CQRS and results, Testing)
- src/BuildingBlocks/Platform.Persistence/**
- src/BuildingBlocks/Platform.SharedKernel/CLAUDE.md
- src/BuildingBlocks/Platform.Web/Messaging/ValidationFailureMapper.cs
- tests/Platform.Persistence.Tests/**
## Allowed paths
- src/BuildingBlocks/Platform.Persistence/**
- tests/Platform.Persistence.Tests/**
- docs/conventions.md
## Notes
- Query parameters `page` (from 1, default 1) and `pageSize` (1 to 100, default 20). Response: `items`, `page`, `pageSize`, `total`.
- Out of range is a validation failure, never a silent correction: offer a FluentValidation rule that modules include in their validators.
## Acceptance criteria
- [ ] `Page<T>` serializes to camelCase JSON with exactly the four fields
- [ ] The method takes an `IOrderedQueryable<T>`, so a query without order does not compile; it runs one count and one page query with LIMIT and OFFSET
- [ ] Tests with PostgreSQL: first, middle, last and past-the-end page (empty `items`, correct `total`)
- [ ] The rule gives `VALIDATION.OUT_OF_RANGE` for `page` 0, `pageSize` 0 and `pageSize` 101; the largest `page` does not overflow the offset
- [ ] docs/conventions.md has one line about paging; the building block `CLAUDE.md` shows an example and stays within 40 lines
## Verification
dotnet test tests/Platform.Persistence.Tests
## Out of scope
- Cursor paging
- Client-defined sorting
- List endpoints (E04-T008)
