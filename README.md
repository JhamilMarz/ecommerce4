# Platform

Multi-tenant SaaS base platform (.NET 10, PostgreSQL, Keycloak, Docker) on which business products are built.

- Vision: [docs/vision.md](docs/vision.md)
- Architecture: [docs/architecture.md](docs/architecture.md)
- Decisions: [docs/adr](docs/adr/README.md)
- Roadmap: [docs/roadmap.md](docs/roadmap.md)
- How it is built (agents): [docs/agent-workflow.md](docs/agent-workflow.md)
- Building blocks, API and rules: `src/BuildingBlocks/*/CLAUDE.md`

## Getting started

Prerequisites: .NET SDK 10 (see `global.json`), Docker with Compose, Python 3.12+. The orchestrator also needs the `claude` CLI and Git 2.38 or later.

The gate needs a running Docker daemon: integration tests start their own PostgreSQL container (the dev stack does not have to be up).

1. Create the local settings, then replace every value in `deploy/.env`:
    ```bash
    cp deploy/.env.example deploy/.env
    ```
2. Start PostgreSQL (`localhost:5432`), Keycloak (<http://localhost:8080>) and Mailpit (<http://localhost:8025>, the mailbox with every email Keycloak sends; nothing leaves the machine):
    ```bash
    docker compose -f deploy/docker-compose.yml up -d
    ```
3. Run the gate (context and secret checks, build, format, tests, coverage):
    ```bash
    python3 orchestrator/gate.py
    ```
    The gate skips the end-to-end tests (`Category=E2E`): they start a real Keycloak and PostgreSQL (the dev stack does not have to be up). CI runs them in its own job; locally:
    ```bash
    dotnet test Platform.slnx --filter "Category=E2E"
    ```
4. To run the host locally, give it the `Ops` connection string (error log database) through user secrets, with the `OPS_DB_PASSWORD` of `deploy/.env`:
    ```bash
    dotnet user-secrets set ConnectionStrings:Ops "Host=localhost;Port=5432;Database=ops;Username=ops;Password=<OPS_DB_PASSWORD>" --project src/Host/Platform.Host
    ```
    Outside Development use the environment variable `ConnectionStrings__Ops`. Without it the host still runs, logs a warning and does not store unexpected errors.
5. Give it the `Platform` connection string too, with the `PLATFORM_DB_PASSWORD` of `deploy/.env`:
    ```bash
    dotnet user-secrets set ConnectionStrings:Platform "Host=localhost;Port=5432;Database=platform;Username=platform;Password=<PLATFORM_DB_PASSWORD>" --project src/Host/Platform.Host
    ```
    Outside Development use `ConnectionStrings__Platform`. `GET /health/live` answers while the process runs. `GET /health/ready` answers 503 `Unhealthy` without the `platform` database, and 200 `Degraded` when only `ops` is missing.
6. Authentication settings `Platform:Auth` (not secrets): `Authority` is the Keycloak realm URL the tokens come from, `Audience` the audience every access token must carry. `src/Host/Platform.Host/appsettings.Development.json` sets them for the local Keycloak (`http://localhost:8080/realms/platform`, `platform-api`); change them there or override them with user secrets:
    ```bash
    dotnet user-secrets set Platform:Auth:Authority "http://localhost:8080/realms/platform" --project src/Host/Platform.Host
    ```
    Outside Development use `Platform__Auth__Authority` and `Platform__Auth__Audience`; the authority must use `https` there (behind Caddy: `https://<host>/auth/realms/platform`). A missing or invalid value stops the host at startup with a message naming the key. Every endpoint except `/health/*` then needs `Authorization: Bearer <access token>`. Compose imports the realm `platform` from `deploy/keycloak/platform-realm.json` on the first start and never changes an existing realm.
    - After a change of `platform-realm.json`, import it again in an existing dev stack. This deletes **all** local data (Keycloak users and organizations, and the databases, so no tenant is left without its organization):
      ```bash
      docker compose -f deploy/docker-compose.yml down -v
      docker compose -f deploy/docker-compose.yml up -d
      ```
    - Add to `deploy/.env` (see `deploy/.env.example`): `KEYCLOAK_PROVISIONER_SECRET` (client secret of `platform-provisioner`) and `KEYCLOAK_SUPERADMIN_PASSWORD` (user `superadmin`, role `platform-admin`). Compose refuses to start without them.
    - Get an access token with the dev client `platform-dev` (password grant, local use only):
      ```bash
      curl -s http://localhost:8080/realms/platform/protocol/openid-connect/token -d grant_type=password -d client_id=platform-dev -d username=superadmin --data-urlencode "password=<KEYCLOAK_SUPERADMIN_PASSWORD>"
      ```
      Send the `access_token` of the answer as `Authorization: Bearer <access token>`. It lives 300 s.
    - Other clients: `platform-spa` (public, code + PKCE) and `platform-provisioner` (service account that manages organizations and tenant users, but not `superadmin` or roles).
    - Repeated failed logins lock a user for a minute or more, also with the right password.
7. Keycloak Admin API settings `Platform:Keycloak`, used to manage the organizations and users of tenants: `BaseUrl` (Keycloak as the host reaches it), `Realm`, `ClientId` and `ClientSecret`. `appsettings.Development.json` sets all but the last for the local Keycloak. The host does not start without it, so set it as a user secret, with the `KEYCLOAK_PROVISIONER_SECRET` of `deploy/.env`:
    ```bash
    dotnet user-secrets set Platform:Keycloak:ClientSecret "<KEYCLOAK_PROVISIONER_SECRET>" --project src/Host/Platform.Host
    ```
    Outside Development use the environment variables `Platform__Keycloak__BaseUrl`, `Platform__Keycloak__Realm`, `Platform__Keycloak__ClientId` and `Platform__Keycloak__ClientSecret`; `BaseUrl` must use `https` there (`http` is accepted only in Development, because it sends the client secret and the admin tokens unencrypted). A missing or invalid value stops the host at startup with a message naming the key.
8. Invitation settings `Platform:Identity` (not secrets): `InvitationClientId` (client of the realm the invited user continues to), `InvitationRedirectUri` (where the link of the email ends; the client must allow it, and it must use `https` outside Development) and `InvitationLifetime` (how long the link works, default `1.00:00:00` = 24 h, from 1 minute to 30 days). `appsettings.Development.json` sets the first two for the local Keycloak. Outside Development use the environment variables `Platform__Identity__InvitationClientId`, `Platform__Identity__InvitationRedirectUri` and `Platform__Identity__InvitationLifetime`. A missing or invalid value stops the host at startup with a message naming the key.
9. Hosts with tenant schemas (products) run a migration pass over known tenants at startup. Switch it off with `Platform:MultiTenancy:MigrateOnStartup` = `false` (environment variable `Platform__MultiTenancy__MigrateOnStartup`). Default `true`; `Platform.Host` has no tenant schemas, so it does nothing there.

## Orchestrator (agents)

```bash
python3 orchestrator/run.py --dry-run   # show the next task, run nothing
python3 orchestrator/run.py --once      # run one task
python3 orchestrator/run.py --max-tasks 3   # stop after 3 committed tasks
python3 orchestrator/run.py --max-cost 5    # start no task once the run spent an estimated 5 USD
python3 orchestrator/run.py             # run all ready tasks
python3 orchestrator/run.py --cpus 4    # use at most 4 CPU threads (default: half of them)
python3 orchestrator/run.py --stop      # from another terminal: stop after the current task
python3 orchestrator/run.py --stop --now    # stop at once and undo the current attempt
```

- Ctrl+C on a run works like `--stop`; a second Ctrl+C works like `--stop --now`. An immediate stop exits with code 130, the task is `todo` again and a plain `run.py` continues later. During `--resume` it keeps the changes and the task stays `blocked`; a commit in progress is finished first.
- `--approve` handles one task, so the first Ctrl+C stops it at once; the task still needs approval.
- Closing the terminal stops the run like `--stop --now`. To let it go on, start it with `nohup`.
- Only one run at a time per repository.
- A run, `--resume` and `--approve` limit their CPU (agents, their commands and the gate; not the containers), so you can keep working. The first output line says the limit and how it is applied. They first shut down the .NET build servers; a build you start by hand during a run can still leave a compiler server outside the limit, which the run then reuses.

- `run.py` needs a clean git tree (except with `--dry-run`). It runs `claude` itself, so it consumes tokens; no need to open Claude Code.
- It edits code and commits on `main`, never pushes.
- A task in `approval` state: `python3 orchestrator/run.py --approve <id>` shows the change, asks, applies it, runs the gate and commits.
- Do not commit by hand while a task is `blocked` or `approval`: the reviewer compares against the last commit.
- `gate.py` can run at any time, also after manual changes. Started by hand it has the same CPU limit as a run and shuts down the .NET build servers first; `--cpus N` changes the limit. Inside a run it keeps the limit of the run, and in CI it has none.
