---
id: C-002
title: Sort recovered findings of E02
epic: changes
model: sonnet
commit: chore(backlog)
depends_on: [C-001]
---
## Goal
The findings of tasks E01-T010 to E02-T012 were printed and never stored, because the inbox did not exist yet. Their last implementer reports were extracted from the local agent transcripts into `backlog/inbox.jsonl` as one `unparsed` entry per task (`source` `recovered`). Replace those entries with one typed entry per finding that is still open, so that the E03 triage task gets short, checked items instead of whole reports.
## Context (read only these)
- backlog/inbox.jsonl
- docs/agent-workflow.md (inbox line format)
## Allowed paths
- backlog/inbox.jsonl
## Acceptance criteria
- [ ] Every defect, convention worth documenting, deferred item, doc mismatch and denied command or permission problem in the `recovered` entries was checked against the current repository with Read, Glob and Grep
- [ ] Each finding that is still open is one line in the documented format: `source` `recovered`, the original task id in `task`, a `type` from the documented list, a text of at most 3 sentences, and the file it concerns in `path` when there is one
- [ ] Findings already resolved are not kept; the result lists them with the file that shows they are resolved
- [ ] Findings repeated across tasks are one line (for example denied shell commands)
- [ ] No `unparsed` entry with `source` `recovered` remains; entries with another `source` are kept unchanged
## Verification
python3 orchestrator/backlog.py validate
## Out of scope
- Fixing any finding or deciding what to do with it (E03-T011 triage)
- Findings of E01-T001 to E01-T009: no transcripts exist
