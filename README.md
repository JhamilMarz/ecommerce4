# Platform

Multi-tenant SaaS base platform (.NET 10, PostgreSQL, Keycloak, Docker) on which business products are built.

- Vision: [docs/vision.md](docs/vision.md)
- Architecture: [docs/architecture.md](docs/architecture.md)
- Decisions: [docs/adr](docs/adr/README.md)
- Roadmap: [docs/roadmap.md](docs/roadmap.md)
- How it is built (agents): [docs/agent-workflow.md](docs/agent-workflow.md)

## Getting started

Prerequisites: .NET SDK 10 (see `global.json`), Docker with Compose, Python 3.12+. The orchestrator also needs the `claude` CLI.

The gate needs a running Docker daemon: integration tests start their own PostgreSQL container (the dev stack does not have to be up).

1. Create the local settings, then replace every value in `deploy/.env`:
    ```bash
    cp deploy/.env.example deploy/.env
    ```
2. Start PostgreSQL (`localhost:5432`) and Keycloak (<http://localhost:8080>):
    ```bash
    docker compose -f deploy/docker-compose.yml up -d
    ```
3. Run the gate (build, format, tests, coverage):
    ```bash
    python3 orchestrator/gate.py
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

# Para la próxima sesión, después de limpiar:

Paso 1
Lee CLAUDE.md. Iniciemos la Fase 1: descompón la épica E01 en tareas según docs/agent-workflow.md.

Recomiendo descomponer épica por épica y no todas de golpe, para mantener el contexto pequeño.

Paso 2
/clear

❯ Ejecuta @backlog/E01-T001-solution-skeleton.md

Pendiente: no hice commit. backlog/index.json sigue en todo, porque está fuera de Allowed paths y el orquestador aún no existe.

¿Marco E01-T001 como done en backlog/index.json y hago commit en main con mensaje build(repo): solution skeleton [E01-T001]?

# Avance

Estás aquí: E01 cerrada → toca fase 1 de E02 (Web foundation: Result, Error, Money, Problem Details, error log, logging, health).

Cómo leer:

- docs/roadmap.md: lista de épicas (E01–E11 → v1.0)
- backlog/index.json: estado real de tareas
- docs/agent-workflow.md: qué significa cada fase

Ojo: "Current state" de docs/roadmap.md está desactualizado (dice que sigue Fase 1).

Cómo continuar:

1. Opcional, confirmar base sana: python3 orchestrator/gate.py
2. /clear, /model → Opus (recomendado para descomposición), pedir:
   ▎ Fase 1: descompón épica E02 en tareas usando skill new-task. Solo backlog, sin código. Muéstrame plan antes de escribir.
3. Revisar tareas y commit.
4. Fase 2: python3 orchestrator/run.py --dry-run, luego --once (una tarea; revisas resultado). Si va bien, python3 orchestrator/run.py para el resto.
5. Intervienes solo si una tarea queda blocked (ver backlog/<id>.failure.md).

Para qué sirven:

Script: gate.py
Qué hace: Control de calidad: build (sin warnings) → formato → tests
→ cobertura → tests del orchestrator. Para en el primer fallo
¿Cambia algo?: No toca tu código ni git (sí genera binarios y
TestResults/)
────────────────────────────────────────
Script: run.py
Qué hace: Toma la siguiente tarea todo → agente implementa → gate →
agente revisa → commit. Hasta 3 intentos, si no blocked
¿Cambia algo?: Sí: edita código y hace commits (sin push)

¿En terminal? Sí, terminal normal, desde la raíz del repo (tu directorio actual es orchestrator/, sube con cd ..):

python3 orchestrator/gate.py # revisar que todo pasa
python3 orchestrator/run.py --dry-run # ver siguiente tarea, no ejecuta agentes
python3 orchestrator/run.py --once # una sola tarea
python3 orchestrator/run.py # todas las listas

- run.py exige git limpio (sin cambios sin commit), salvo --dry-run.
- run.py lanza claude por su cuenta: consume tokens; no hace falta abrir Claude Code para usarlo.
- Hoy run.py dirá No task is ready: primero hay que crear las tareas de E02.
- gate.py lo puedes correr cuando quieras, también tras cambios a mano.

Estado nuevo approval: la tarea se detiene ahí. python3 orchestrator/run.py --approve <id> (ej. E02-T008) muestra el diff y pregunta. Si aceptas, aplica, corre el gate y hace commit.

Importante: con una tarea en blocked o approval, no hagas commit de los cambios a medias, como pasó con T007. El reviewer y --approve comparan contra el último commit.
