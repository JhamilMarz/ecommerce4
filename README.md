# Platform

Multi-tenant SaaS base platform (.NET 10, PostgreSQL, Keycloak, Docker) on which business products are built.

- Vision: [docs/vision.md](docs/vision.md)
- Architecture: [docs/architecture.md](docs/architecture.md)
- Decisions: [docs/adr](docs/adr/README.md)
- Roadmap: [docs/roadmap.md](docs/roadmap.md)
- How it is built (agents): [docs/agent-workflow.md](docs/agent-workflow.md)

## Getting started
Prerequisites: .NET SDK 10 (see `global.json`), Docker with Compose, Python 3.12+. The orchestrator also needs the `claude` CLI.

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

# Para la próxima sesión, después de limpiar:

Paso 1
Lee CLAUDE.md. Iniciemos la Fase 1: descompón la épica E01 en tareas según docs/agent-workflow.md.

Recomiendo descomponer épica por épica y no todas de golpe, para mantener el contexto pequeño.

Paso 2
/clear

❯ Ejecuta @backlog/E01-T001-solution-skeleton.md

Pendiente: no hice commit. backlog/index.json sigue en todo, porque está fuera de Allowed paths y el orquestador aún no existe.

¿Marco E01-T001 como done en backlog/index.json y hago commit en main con mensaje build(repo): solution skeleton [E01-T001]?
