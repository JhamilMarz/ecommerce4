# 0008 — Language, time zones, currency and exchange rates

**Status:** Accepted (2026-12-14)

## Context
Tenants in different countries. Prices use a local currency (e.g. BOB, BRL) and a **reference currency** (usually USD) whose rate changes daily. UI languages `es` and `en`.

## Decision
### Time
- Store and transmit UTC (`timestamptz`, `DateTimeOffset`, ISO 8601). `DateOnly` for date-only values. `TimeProvider` injected everywhere.
- Tenant default IANA time zone (e.g. `America/La_Paz`); user override via OIDC `zoneinfo` claim. Conversion in the client; server converts only for jobs/reports.
### Language
- BCP 47 tags; supported `es`, `en`. Tenant default + user override via OIDC `locale` claim (Keycloak login localized).
- API returns codes and invariant data; Angular translates (Transloco). Server-side text (emails, reports) via `.resx` + `IStringLocalizer`.
- Base catalog labels (permissions, menu) are translation keys; tenant custom names stored as JSONB `{"es": "...", "en": "..."}`.
### Currency
- ISO 4217 codes. `Money(decimal Amount, string Currency)` value object; `numeric(19,4)`; never floating point; rounding `AwayFromZero`.
- Tenant settings: `local_currency` and `reference_currency` (default `USD`).
- Currencies module stores **daily exchange rates per tenant** (`date, base, quote, rate numeric(19,8), source`), entered by the tenant admin in MVP (tenants may use official or market rates). Missing rate for a date → latest previous rate, flagged as stale.
- Transactions store amount + currency + **rate snapshot** (and reference amount) at transaction time; history is never recalculated.
- Products read rates through the platform, cached in memory per tenant per day.
### Runtime
- Docker base image `aspnet:10.0-noble-chiseled-extra` (includes ICU and tzdata). Server code uses `CultureInfo.InvariantCulture` for parsing/serialization.

## Consequences
- + Correct historical values; no float errors; localization lives in the client.
- − Tenant admins must load daily rates until an automatic provider exists.

## Revisit when
Tenants ask for automatic rates → provider job per source.
