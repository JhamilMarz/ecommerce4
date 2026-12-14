# 0001 — Modular monolith per product

**Status:** Accepted (2026-12-14)

## Context
Small infrastructure (2–4 GB RAM VPS), one developer plus agents, need to add unrelated products (clinic, inventory, e-commerce) and to scale horizontally later.

## Decision
- The **platform** is one modular monolith (`platform-api`) hosting Tenants, Identity, Access, Currencies, Audit, Diagnostics.
- Each **product** is its own modular monolith and container (`products-api`, later `clinic-api`, …) reusing the platform building blocks.
- Modules: one project + `.Contracts` project, `internal` by default, own DB schema, communicate only through contracts and events. Enforced by architecture tests.
- Services are stateless so any of them can run multiple instances behind Caddy.

## Consequences
- + One process per product keeps RAM low (~80–150 MB each).
- + A module can be extracted to its own service later without rewriting callers.
- − Discipline required at boundaries (architecture tests make it mechanical).

## Revisit when
One module consistently dominates CPU/memory of its host (see roadmap).
