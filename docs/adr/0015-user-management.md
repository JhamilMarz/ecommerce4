# 0015 — Users live in Keycloak, least-privilege management, invitation by email

**Status:** Accepted (2026-12-23)

## Context
E05 lets tenants manage their users through the Keycloak Admin API. Checked on Keycloak 26.8.2 with the service account `platform-provisioner`:
- `manage-organizations`, also together with `view-users`, cannot create users or add them to an organization (403).
- `manage-users` can, but it can also reset the credential of `superadmin` and assign the realm role `platform-admin`: whoever gets the client secret owns the platform.
- With fine-grained admin permissions (`view` and `manage` on users, `superadmin` excluded) every operation E05 needs works, and those two give 403. The realm import accepts them.

## Decision
- **Permissions of the service account:** fine-grained admin permissions in the realm file, never the roles `manage-users` or `view-users`.
- **Exclusion of `superadmin`:** needs both the positive and the negative client policy, decided `UNANIMOUS`. The negative policy alone lets every other client, such as `admin-cli`, reset its credential.
- **First user of a tenant:** the platform admin invites it. The tenant comes from the route and is checked against Keycloak.
- **Source of truth:** Keycloak only. The Identity module has no table and no schema; nothing copies names or emails. This is an exception to "each module owns one schema" (architecture).
- **Tenant isolation:** every operation on one user first reads it as a member of the organization of the caller. A user of another tenant is "not found".
- **One tenant per user:** Keycloak allows several organizations, so the Identity module never adds an existing user of another tenant.
- **Invitation:** the user is created without a credential and Keycloak emails a link to set one and verify the address. The platform never sees or returns a credential. Development and tests use Mailpit; the real SMTP server comes with E11.
- **Disabling** a user also ends the sessions; otherwise an old refresh token works again after enabling.

## Consequences
- + No synchronization and no second copy of personal data.
- + A leaked client secret does not give platform administration.
- − It still gives access to tenant users: `manage` includes resetting their credentials. The secret stays as critical as a database password.
- − User lists have no total: the count of Keycloak ignores the search. They return `hasMore`, an exception to `Page<T>`.
- − The audit interceptor (E08) does not see changes of users; Keycloak admin events or explicit entries must cover them.
- − Further platform administrators and service accounts with admin roles need the same exclusion as `superadmin` in the realm.

## Revisit when
A requirement needs sorting, totals or joins over users → add a read copy in the module.
