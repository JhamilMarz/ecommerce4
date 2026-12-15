---
id: E01-T008
title: CI workflow
epic: E01
model: haiku
commit: ci(repo)
depends_on: [E01-T007]
---
## Goal
Run the same gate on GitHub for every push to `main` and every pull request.
## Context (read only these)
- orchestrator/gate.py
- global.json
## Allowed paths
- .github/workflows/ci.yml
## Acceptance criteria
- [ ] Runs on `ubuntu-latest`, installs the SDK from `global.json`, and calls `python3 orchestrator/gate.py`; gate logic is not duplicated in YAML
- [ ] `permissions: contents: read`; no secrets used
- [ ] NuGet packages are cached with a key based on `Directory.Packages.props` and `**/*.csproj`
- [ ] A newer push cancels the running job of the same branch; the job has a 15 minute timeout
## Verification
python3 orchestrator/gate.py
After the owner pushes: the `ci` workflow is green on GitHub.
## Out of scope
- E2E tests, image builds and deployment (E11)
