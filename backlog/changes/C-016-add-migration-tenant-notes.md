---
id: C-016
title: add-migration skill: tenant schema notes
epic: changes
model: haiku
commit: docs(skills)
depends_on: [E03-T011]
---
## Goal
Step 6 of the add-migration skill says tenant migrations land through `search_path`. Add what E03 built: a tenant DbContext must not set a schema for `__EFMigrationsHistory`, and `ITenantSchemaMigrator` records the applied version in `public.tenant_schema_versions`. The skill is under `.claude/`, which agents cannot write: write the full new version as a proposal.
## Context (read only these)
- .claude/skills/add-migration/SKILL.md
- src/BuildingBlocks/Platform.MultiTenancy/CLAUDE.md
## Allowed paths
- .claude/skills/add-migration/SKILL.md
- backlog/proposal/skills/add-migration/SKILL.md
## Acceptance criteria
- [ ] The proposal is the complete skill with step 6 extended by the two facts, and links to the Platform.MultiTenancy `CLAUDE.md` instead of repeating its rules
- [ ] No other step changes
## Verification
python3 orchestrator/backlog.py validate
## Out of scope
- Migrations of platform modules
