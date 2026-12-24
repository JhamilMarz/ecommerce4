---
name: new-task
description: Write a backlog task file and register it in backlog/index.json. Use when asked to add, split or plan a task, or to record a bug or small improvement as a change task.
---
# New task

Format, field meanings and task size: [agent-workflow.md](../../../docs/agent-workflow.md) ("Task file"). `orchestrator/backlog.py` is the parser.

If you are implementing a backlog task, do not use this skill, and report the new task in your `followups` block instead. Exception: a triage task (`triage: true`) may create change tasks and register them in `backlog/index.json`.

1. Read the epic in [roadmap.md](../../../docs/roadmap.md) and its entries in `backlog/index.json`. If the task changes an architecture decision, write or update the ADR first.
2. Choose the id and file:
   - Epic task: next free `E<nn>-T<nnn>`, in `backlog/<id>-<kebab-title>.md`.
   - Change: next free `C-<nnn>`, in `backlog/changes/<id>-<kebab-title>.md`, with `epic: changes`.
3. Estimate the changed lines and aim for 100 to 500. Above 600, split into vertical slices and repeat these steps for each one. Below 100, merge the work into a neighbouring task of the same module, unless it is a blocker fix or a rules task. The range comes from the rework measured on 73 tasks (below 100 lines 7 %, but each task still pays a whole cycle; 100 to 600 lines 5 to 13 %; above 600 lines 60 %); `python3 orchestrator/efficiency.py --sizes` shows the current data.
4. Write the front matter with every field of the format. `depends_on` is always a list on one line; use `[]` when empty. Use `model: haiku` only when the task already describes the solution and touches few files; never for authentication, permissions, tenant isolation, concurrency, migrations or the orchestrator.
5. Write all six sections; the validator rejects a missing or empty one.
   - **Goal**: one paragraph, what and why.
   - **Context**: the golden slice (the module `CLAUDE.md` names it) and the exact files to read, with the relevant headings in parentheses. `**` only for small folders, never a whole module: the validator limits each pattern to 30,000 characters. If the task follows a skill, name the skill in the Goal instead of explaining its steps.
   - **Allowed paths**: one `- <path>` per line. Only exact paths and `**` work; a single `*` is not a wildcard. Include every file the work must touch, also shared ones such as `Platform.slnx`. A task that adds or changes an endpoint also lists `tests/Platform.Host.Tests/**`, because endpoint tests live there. Only a rules task (`rules: true`, see "Rules task" in the doc) lists `tests/Platform.Architecture.Tests/`, and it lists nothing else. A finding there is not discarded: it becomes a rules task, which may add or correct a rule, never relax one.
   - **Acceptance criteria**: `- [ ]` items that a reviewer can check from the diff or a test, with exact status and error codes.
   - **Verification**: a command that runs from the repository root.
   - **Out of scope**: what a reader could expect here, with the id of the task that does it.
6. Add one line to `backlog/index.json`: `id`, `file` (relative to `backlog/`), `"status": "todo"` and the same `depends_on` as the file. Place it after its dependencies: the orchestrator takes the first task that is ready.
7. Run the validator and fix every problem it reports:
   ```
   python3 orchestrator/backlog.py validate
   ```

## Triage task of an epic
Every epic with `todo` tasks has one, usually its closure task. See "Inbox and triage" in the doc.
- Front matter: `triage: true`.
- Context: `backlog/inbox.jsonl`.
- Allowed paths: `backlog/inbox.jsonl`, `backlog/changes/**`, `backlog/index.json`.
- `depends_on`: every other task of the epic.
- Acceptance: the inbox is empty; each entry became a change task or was discarded, with the reason in the result.
