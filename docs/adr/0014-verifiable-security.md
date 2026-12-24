# 0014 — Verifiable security level

**Status:** Accepted (2026-12-22)

## Context
Agents write the code and nobody reads every line, so "secure" must be something a check proves. Products of the platform hold personal data, for some of them health data (clinic).

## Decision
- **Level:** OWASP ASVS 5.0, level 2, for the platform and its products. Requirements that do not apply are listed with the reason.
- **Evidence:** one table maps each requirement to its proof: a test, an analyzer rule, a gate step, a configuration or a decision of a person. A requirement without proof counts as not met.
- **Each epic closes its part:** the closure task updates the table for what the epic built. Version 1.0 needs every applicable requirement proven.

## Today and missing
| Control | State |
|---|---|
| Endpoints need a user by default; tasks ask for 401/403 tests and tests with two tenants | Exists |
| Secret scan, architecture tests, warnings as errors | Exists |
| Agents: limited commands and paths, no push, separate reviewer | Exists |
| Requirement table (ASVS) | Exists |
| All security analyzer rules of .NET as errors | Exists |
| Vulnerable packages and licenses as an explicit gate step (`packages`) | Exists |
| Check that every endpoint declares its access | Exists |
| Security review by a second agent, only for tasks that touch authentication, permissions, tenants or personal data | Exists |
| Scan of the container images and of the running application | Missing, with E11 |

## Consequences
- + Security is measured, and the same table and checks serve the next project.
- − More gate time, and tokens for the security review; both only where they apply.

## Revisit when
A product has a legal or contractual requirement above level 2.
