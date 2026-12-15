---
id: E01-T005
title: Development docker compose
epic: E01
model: sonnet
commit: build(deploy)
depends_on: [E01-T001]
---
## Goal
One command starts the local dependencies: PostgreSQL with the four databases, and Keycloak using its own database.
## Context (read only these)
- docs/architecture.md (Containers, Data)
- docs/adr/0002-authentication-authorization.md
## Allowed paths
- deploy/docker-compose.yml, deploy/.env.example, deploy/postgres/**
## Notes
- Images: `postgres:18-alpine`, `quay.io/keycloak/keycloak` pinned to an exact 26.x version (26.8.2 exists). Never `latest`.
- PostgreSQL 18 images expect the volume at `/var/lib/postgresql`, not `/var/lib/postgresql/data`.
- The Keycloak image has no `curl`; its health endpoint is on management port 9000 and needs `KC_HEALTH_ENABLED=true`.
## Acceptance criteria
- [ ] First start creates databases `keycloak`, `platform`, `ops`, `products`, each owned by its own login role that cannot connect to the other databases
- [ ] Keycloak runs in dev mode against database `keycloak`, memory limit 768 MB, and starts only after PostgreSQL is healthy
- [ ] Both services have health checks; PostgreSQL data survives `down` followed by `up`
- [ ] Ports are bound to `127.0.0.1` only
- [ ] Passwords come from `deploy/.env` (git-ignored); `.env.example` has placeholders only; compose fails with a clear message if a variable is missing
## Verification
cp -n deploy/.env.example deploy/.env; docker compose -f deploy/docker-compose.yml up -d --wait && docker compose -f deploy/docker-compose.yml exec postgres psql -U postgres -lqt; docker compose -f deploy/docker-compose.yml down
## Out of scope
- Keycloak realm, clients and organizations (E03)
- API containers, Caddy and production settings (E11)
