---
id: C-037
title: Check package vulnerabilities and licenses in the gate
epic: changes
model: sonnet
commit: feat(orchestrator)
depends_on: [C-036]
---
## Goal
ADR-0014 asks for vulnerable packages and licenses as an explicit gate step. NuGet audit reports vulnerabilities only while restoring, and nothing checks the license rule of golden rule 7.
## Context (read only these)
- docs/adr/0014-verifiable-security.md
- docs/agent-workflow.md (Orchestrator, Operational concerns)
- orchestrator/gate.py
- orchestrator/coverage_check.py
- orchestrator/tests/test_gate.py
- Directory.Packages.props
## Allowed paths
- orchestrator/gate.py
- orchestrator/packages_check.py
- orchestrator/license_allowlist.txt
- orchestrator/tests/test_gate.py
- orchestrator/tests/test_packages_check.py
- docs/agent-workflow.md
## Notes
- Vulnerabilities: `dotnet list Platform.slnx package --vulnerable --include-transitive --format json --no-restore`. It took 19 s and needs the network. It exits 0 with findings too, so read the JSON.
- To keep local runs short, that command runs when `CI` is set, or when `Directory.Packages.props` or a `*.csproj` differs from `HEAD`. The license check needs no network and always runs.
- Licenses: read the resolved packages from `obj/project.assets.json` and the `.nuspec` of each one in the package folder that file names. Resolved today: MIT, Apache-2.0, PostgreSQL, and `Mediator.Abstractions` and `Mediator.SourceGenerator` 3.0.2 with a license file instead of an expression.
- New step `packages`, after `build`.
## Acceptance criteria
- [ ] A package with a known vulnerability of any severity fails the step; the output names package, version, severity and advisory URL
- [ ] A network or command failure fails the step when `CI` is set; elsewhere it prints one line that says the check did not run
- [ ] License expressions outside MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause and PostgreSQL fail; so does a package without an expression that is not in `license_allowlist.txt` (`package reason`)
- [ ] The allowlist has the two Mediator packages with a reason, after reading their license file
- [ ] Unit tests use fixtures and a fake runner: no network and no `dotnet`
- [ ] docs/agent-workflow.md lists the step in the loop and in the table
## Verification
python3 -m unittest discover -s orchestrator/tests && python3 orchestrator/gate.py
## Out of scope
- Updating packages
- Scan of container images (E11)
