# 0004 — CQRS with Mediator (source-generated) and Result pattern

**Status:** Accepted (2026-12-14)

## Context
Owner wants CQRS with a MediatR-style API. MediatR requires a commercial license since v13 (2025). Resource efficiency is a priority.

## Decision
- Use **`Mediator`** (martinothamar, MIT): source-generated, no reflection, `ValueTask`-based, MediatR-like interfaces (`ICommand<T>`, `IQuery<T>`, handlers, `IPipelineBehavior`).
- Pipeline behaviors: validation (FluentValidation), logging of failures. Transaction handled by the DbContext `SaveChanges` in the handler.
- Handlers return `Result<T>` / `Result` (own type in SharedKernel, ~50 lines) carrying an `Error(code, description, type)`.
- Expected failures never throw; exceptions only for bugs/infrastructure.
- Mapping: manual or Mapperly (source-generated). No AutoMapper.

## Consequences
- + Lower allocations and startup cost; AOT-friendly.
- + Errors are explicit in signatures; mapping to HTTP is uniform (ADR-0006).
- − Slightly more code than exceptions-for-flow.
