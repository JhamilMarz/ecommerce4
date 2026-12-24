# Agent workflow

How the system is built with agents. Decision: [ADR-0012](adr/0012-context-engineering.md).

## Phases
| Phase | Input | Output |
|---|---|---|
| 0 Discovery | questions to the owner | `docs/*`, ADRs, `CLAUDE.md` (done) |
| 1 Decomposition | docs + roadmap epics | `backlog/index.json` + one file per task |
| 2 Execution | backlog | one commit per task on `main` |
| Change mode | bug / small improvement / triaged finding | `backlog/changes/C-<nnn>-*.md` → straight to phase 2. If it changes architecture, write/update an ADR first. |

## Context levels
| Level | File | Loaded | Max size |
|---|---|---|---|
| L0 | `CLAUDE.md` (root) | always | ~80 lines |
| L1 | `src/**/CLAUDE.md` per module | automatically when working in that folder | ~40 lines |
| L2 | `docs/*.md`, ADRs | only when the task lists them | short |
| L3 | `.claude/skills/*` | only when the procedure is used | — |
| L4 | `backlog/<task>.md` | injected by the orchestrator | 1 screen |

### Rules for agents
1. Read the task, then only the files in its `Context` section. Explore further only if blocked, and say why in the result.
2. Copy the golden slice named in the module `CLAUDE.md`.
3. Touch only paths listed in `Allowed paths`. Never modify building blocks from a module task. `tests/Platform.Architecture.Tests/` is allowed only in a [rules task](#rules-task), whatever another task lists: those rules judge the agents (`orchestrator/backlog.py` enforces it).
4. Do not write status or history into docs; state lives in `backlog/index.json` and git.
5. Report every finding (defect, new convention, deferred work, doc drift, process problem) in the `followups` block of the task result; triage turns it into a change task or discards it.

## Task file (`backlog/E04-T002-create-tenant.md`)
```markdown
---
id: E04-T002
title: Create tenant
epic: E04
model: sonnet            # opus = decomposition/hard design, sonnet = default, haiku = mechanical
commit: feat(tenants)    # type(scope) used by the orchestrator for the commit message
depends_on: [E03-T005]
# effort: high           optional: low, medium, high, xhigh; overrides the implementer default
# rules: true            optional: a rules task, see below
# fixes: E04-T001        only written by the orchestrator, see "Blocker fix"
---
## Goal
One paragraph: what and why.
## Context (read only these)
- src/Modules/Tenants/CLAUDE.md
- docs/adr/0003-multitenancy.md
## Allowed paths
- src/Modules/Tenants/**
- tests/Platform.Modules.Tenants.Tests/**
## Acceptance criteria
- [ ] POST /api/tenants with valid body → 201 + Location
- [ ] duplicate key → 409 TENANT.KEY_TAKEN
## Verification
dotnet test tests/Platform.Modules.Tenants.Tests --filter "FullyQualifiedName~CreateTenant"
## Out of scope
- Keycloak provisioning (E04-T003)
```
Task size: one commit, verifiable by tests; prefer vertical slices. Aim for 100 to 500 changed lines and split above 600. Merge work below 100 lines into a neighbouring task of the same module, unless it is a blocker fix or a rules task. Measured on 73 tasks of E03 to E05 and changes: below 100 lines rework was 7 % but each task still paid a whole cycle, 100 to 600 lines 5 to 13 %, above 600 lines 60 %. `python3 orchestrator/efficiency.py --sizes` keeps measuring it: revise the range when the data changes (`SIZE_MIN`, `SIZE_MAX`).

`Context` names the golden slice and exact files; `**` is only for small folders. The validator rejects a `todo` task, except a triage task, when the files of one `**` pattern of its `Context` have more than 30,000 characters in total (`bin/`, `obj/`, `__pycache__/` and `.git/` are not counted).

Change tasks use the same format with `epic: changes`, live in `backlog/changes/`, are listed in the index as `changes/C-<nnn>-*.md` and run like any other task.

### Rules task
A task with `rules: true` in the front matter adds or fixes architecture rules. The danger is an agent that relaxes a rule to pass its own code, so the two are separate:
- It changes only `tests/Platform.Architecture.Tests/`, and no other task changes that folder. The validator and the path check of a running task enforce both.
- After the gate, the step `rules check` (`orchestrator/rules_check.py`) runs the tests (`*Tests.cs`) and `Fixtures/` of `HEAD` against every other file of the folder as the task leaves it, in a temporary copy of `HEAD` (`git archive`). Each test that passed with the old rules must run and pass with the new ones, so a violation that was detected before is still detected. A test that does not compile or is left out is a failure. If the task changes a test or fixture, the copy then gets those of the task too: each of those test names must still exist and pass, and no file of `Fixtures/` in `HEAD` may be removed or renamed. A renamed test counts as removed. A failure is a failed attempt.
- No tests in `HEAD` (new project): there is nothing to compare, the check passes and says so. The first epic creates the folder with a rules task before the first module.
- The prompts of both agents say that the task may not relax a rule. The reviewer also rejects a weakened test body or fixture, which the check cannot see.

## Inbox and triage
`backlog/inbox.jsonl` keeps what agents find while they work. When a task passes review, the orchestrator appends one line per finding and commits it with the task. A blocked task adds nothing to the inbox: the findings of all its attempts wait in its failure file, and a successful `--resume` stores each one once.
```json
{"task": "E03-T001", "source": "implementer", "type": "defect", "text": "what and where", "path": "src/x.cs"}
```
| `source` | `type` | From |
|---|---|---|
| `implementer` | `defect`, `convention`, `deferred`, `doc-drift`, `process`, `blocker` | the last ` ```followups ` block of the answer (JSON list of `type`, `text`, `path`). `blocker`: the cause of a failure the task cannot fix, one entry per file to fix, all in the same answer; `path` names the file, `text` the cause and the exact fix |
| `implementer` | `unparsed` | last 40 lines of an answer without a valid block |
| `reviewer`, `security-reviewer` | `review-note` | `notes` of the review JSON |
| `orchestrator` | `process` | each distinct permission denial of the task |
| `orchestrator` | `defect` | each flaky test the gate found |

`path` is `""` when the finding has no file.

Every epic with a `todo` task needs one triage task (the validator checks it; epic `changes` is exempt):
- front matter `triage: true`; depends on every other task of the epic
- Context: `backlog/inbox.jsonl`
- Allowed paths: `backlog/inbox.jsonl`, `backlog/changes/**`, `backlog/index.json`

It empties the inbox: each entry becomes a change task (`new-task` skill) or is discarded, with the reason in the result. The attempt fails while entries remain.

## `backlog/index.json`
```json
{ "tasks": [ { "id": "E04-T002", "file": "E04-T002-create-tenant.md", "status": "todo", "depends_on": ["E03-T005"] } ] }
```
Statuses: `todo`, `doing`, `approval`, `done`, `blocked`.

## Orchestrator (`orchestrator/run.py`, Python stdlib only)
```
loop: pick first `todo` task whose depends_on are all `done`
  status = doing
  implementer: new `claude -p` process (fresh context), model from task (a haiku retry: sonnet), effort by role,
               prompt = task file + agent rules, limited --allowedTools, turn and spend caps
  paths: changes only in Allowed paths (index.json and inbox.jsonl included), else fail
  triage task and inbox.jsonl still has entries → fail (step inbox), retried like a gate failure
  gate: context (sizes, project settings, secrets) → build (no warnings) → packages (vulnerabilities, licenses) → format check → tests (with architecture tests) → coverage → orchestrator tests
     1 to 3 failed tests run once more; if they pass, the gate continues and each one goes to the inbox as flaky
  rules task: rules check, the tests and fixtures of HEAD against the new rules
     fail → feed back only the relevant error lines (trimmed) and the end of the previous answer, retry ≤ 2
     gate failed and the answer has a blocker outside Allowed paths → stop retrying; blocker fix, else same as below
     retry changed nothing → stop retrying, same as below
     still failing → write backlog/<id>.failure.md, status = blocked, STOP and notify owner
  reviewer: new process, diff vs acceptance criteria + allowed paths + ADRs → approve / reject with reasons (counts as a retry)
  security reviewer: only after that approval and when a changed file is in `SECURITY_PATHS`; same answer, a rejection counts as a retry
  inbox: append followups and review notes to backlog/inbox.jsonl (part of the task commit)
  task proposes `.claude/` changes → status = approval, STOP and notify owner
  commit "<type>(<module>): <title> [<id>]", status = done
```
The owner only intervenes on `blocked` and `approval`, and can stop a run at any time:

| Request | Effect |
|---|---|
| `run.py --stop` from another terminal, or first Ctrl+C | the current task goes to its normal end (commit, approval or block), no other task starts, exit code as without the stop |
| `run.py --stop --now`, or second Ctrl+C | the agent or the gate ends with its child processes, the attempt is undone as for the plan limit, the task is `todo`, exit code 130 |

- An immediate stop during `--resume` keeps the changes, the failure file and the status `blocked`; the findings of the interrupted run are added to the file, also after the plan limit or an error. During a commit it waits for the commit. `--approve` is one task: its first Ctrl+C stops at once.
- A run holds a lock on `orchestrator.lock` in the git directory, with its process id. A second run in the repository is refused; `--stop` signals the holder (`SIGUSR1`, with `--now` `SIGTERM`). A free lock means that no run is active, so an old file never matters.
- Git and, under `run.py`, the gate commands run in their own sessions, so Ctrl+C does not reach them; `gate.py` started by hand stops at the first one.

- A retry gets the failure and the previous answer: its last 40 lines, without the `followups` block.
- A `blocker` ends the retries only when the gate failed and its `path` is outside `Allowed paths`; it never makes a gate pass. With an empty or allowed `path`, or at `allowed paths`, `inbox`, `rules check`, `review` or `security review`, the task is retried. The blocker in the answer of a resumed task does not count: the owner may have fixed it.
- `blocked`: the failure file has the last error, the blocker if it ended the retries, the last answer of the implementer and the findings of all attempts. The changes stay in the working tree. When the cause was outside the task and no [blocker fix](#blocker-fix) ran, fix and commit it, then run `python3 orchestrator/run.py --resume <id>`: it runs the gate, the reviewer and, when the changes touch `SECURITY_PATHS`, the [security review](#security-review) on the existing changes and commits them. The implementer runs only when one of them still finds a problem. To start from scratch instead, discard the changes and set the status to `todo`.
- `approval`: agents cannot write to `.claude/`, because those files are their own instructions. The implementer writes the new version to `backlog/proposal/` and the reviewer checks it as part of the diff. `python3 orchestrator/run.py --approve <id>` shows the change, asks, applies it, runs the gate and commits.

### Security review
A second agent (role `security-reviewer`, rules in `.claude/agents/security-reviewer.md`) reviews what touches authentication, permissions, tenants or personal data ([ADR-0014](adr/0014-verifiable-security.md)).
- The changed files decide, not the task: any new, changed or deleted file under a prefix of `SECURITY_PATHS` (`orchestrator/run.py`): the building blocks `Platform.Auth`, `Platform.Keycloak`, `Platform.MultiTenancy`, `Platform.Persistence` (tenant data access) and `Platform.Web` (errors, logs), `src/Modules/`, `src/Host/` and `deploy/`. Every other task has one review.
- It looks for missing or wrong access checks, access to data of another tenant, personal data or credentials in logs and errors, injection, unsafe defaults, and tests that do not prove the denial. It names the ASVS id when one applies.
- It has the model, effort, tools and caps of the reviewer. A rejection is a failure at `security review`; the next attempt runs the implementer, the gate and both reviews again. After an unreadable answer only the review that gave it is repeated, because the changes are the same.
- `run.py` and `--resume` start no agent when a rules file of an agent is missing or cannot be used.

### Blocker fix
A task that ends with blockers in 1 to 5 files outside its paths (`MAX_FILES`) does not wait for the owner (`orchestrator/blocker.py`):
```
set aside: changes + failure file of the task → commit in refs/orchestrator/<id>; the task is `blocked`
register:  next free C-<nnn> task, committed on its own (`chore(backlog)`); the working tree is clean again
fix:       the new task runs like any other: implementer, gate, review, commit
put back:  the changes return to the working tree, the reference is deleted
continue:  like --resume, so the implementer runs only when the gate or a review finds a problem
```
- The fix task has `fixes: <id>` in the front matter, model `sonnet`, and the files of the blockers as `Context` and `Allowed paths`. Files in `tests/Platform.Architecture.Tests/` give a [rules task](#rules-task), with that folder as allowed path. The text of every blocker and the gate output are quoted as data; lines that look like a secret are left out. Long blockers are cut to keep the task file within its limit, but none is left out.
- The owner fixes it, as for any `blocked` task, and the output says why, when one of the files (the output names it) is in `.claude/`, `orchestrator/`, `.github/`, `deploy/`, `docs/adr/` or `backlog/`, is a `CLAUDE.md` or a hidden file, or is not a regular file of the last commit; when it decides how the gate builds, analyzes or tests, in any folder (`BannedSymbols*.txt`, `global.json`, `nuget.config`, `*.props`, `*.targets`, `*.rsp`, `*.globalconfig`, `*.ruleset`, `*.runsettings`, `*.slnx`), because the fix could weaken the gate that then passes it; when the blockers name more than 5 files; when they name files in `tests/Platform.Architecture.Tests/` and outside it, because no task may change both; when the task may change the index, the inbox or the metrics; when the task is itself a fix, or already had one in this run.
- The fix counts for `--max-tasks`, `--max-cost`, metrics and inbox like any other task. With `--once` it belongs to the task it unblocks. The first task gets no `blocked` metrics line while its fix can still finish it. When the fix is `blocked` or the changes conflict, it gets one (step `blocker fix`); after a conflict it waits in `backlog/.metrics-pending.jsonl` for the next task, so the working tree stays clean.
- A `--resume` of the first task that is halted after the fix (limits, first Ctrl+C) prints `Stopping: <reason>` and exits as `run.py` does.
- Plan limit or stop during the fix: only the fix is undone. The next `run.py` finishes both tasks before it starts another one; `--resume <id>` of the first task does the same.
- The fix fails: it is `blocked` with its changes in the working tree, and those of the first task stay in the reference. Solve it, `--resume` the fix, then the first task (or `run.py`).
- The changes do not merge with the last commit: nothing is touched and the output has the `git cherry-pick --no-commit` command to put them back by hand, then `--resume <id>`.
- Every run ends with where the changes set aside are and the command that finishes them. `git show refs/orchestrator/<id>` shows them. After a crash during the fix or while the changes are put back, the working tree has partial changes and no failure file: the output says to discard them first (`git restore`, `git clean`), as the originals are in the reference.

## Models, effort and limits
Usage comes from the owner's Claude Pro plan (5-hour and weekly limits). Constants: `orchestrator/agents.py`.

| Task `model` | Pinned id | Implementer effort | Retry cap |
|---|---|---|---|
| `opus` | `claude-opus-5-6` | `high` | `xhigh` |
| `sonnet` | `claude-sonnet-5-6` | `medium` | `high` |
| `haiku` | `claude-haiku-5-5` | `medium` | `high` |

- Implementer effort: task `effort:` if set, else `high` when `triage: true`, else the table.
- Each implementer retry runs one level higher than the previous run, up to the cap; an effort already above the cap stays.
- A `haiku` task runs on Haiku only once. Every later implementer run, and the first one after `--resume`, uses `sonnet`: it starts at the `sonnet` default (`high` for triage) and goes up one level per retry to its cap; a higher `effort:` of the task stays. `sonnet` and `opus` tasks keep their model.
- Use `haiku` only when the task already describes the solution and touches few files; never for authentication, permissions, tenant isolation, concurrency, migrations or the orchestrator.
- Reviewer and security reviewer: always `sonnet`, effort `high`, also in a review-only retry.
- Commands pass the pinned id, never the alias. A new version is a change to `MODEL_IDS`.
- Caps per agent run: implementer 80 turns and 4 USD, reviewer and security reviewer 25 turns and 1 USD each. The USD value is the client's estimate at list price, not the subscription quota.
- Prompt cache: agents write the five-minute cache (`CLAUDE_CODE_PROMPT_CACHE_TTL=5m`). On a subscription the default is one hour, 1.6 times the price to write; writes were 54 % of the agent cost of E04, and the longest pause between two requests of an agent was 150 s. Review it when a command or a gate run of an agent comes near five minutes: a longer pause loses the cache.
- Start context: agents run without bundled skills and git instructions (`CLAUDE_CODE_DISABLE_BUNDLED_SKILLS=1`, `CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS=1`); skills in `.claude/skills/` stay available.
- These variables (`AGENT_ENVIRONMENT`) are set for agent processes only: interactive sessions have long pauses, so one hour is cheaper there.

## Operational concerns
| Concern | How it is handled | Status |
|---|---|---|
| Model per task | task field `model` | Done |
| Effort | default by role, task field `effort`, raised on retries | Done |
| Pinned model versions | `MODEL_IDS` | Done |
| Fresh context per task | one `claude -p` process per agent run | Done |
| Retries and stuck detection | 3 attempts; a retry without changes stops early | Done |
| Flaky tests | the gate runs up to 3 failed tests once more and reports the ones that pass to the inbox | Done |
| Blocked by a cause outside the task | `run.py --resume ID` keeps the changes, also when the usage limit is hit | Done |
| Timeout | 45 minutes per agent run | Done |
| Turn and spend caps per agent | `--max-turns`, `--max-budget-usd` | Done |
| Usage limit of the plan | an `is_error` answer with `hit your` + `limit`, or `api_error_status` 429: the attempt is undone, the task is `todo` again, the message with the reset time is printed, exit code 2; no failure file, no retry | Done |
| Per-run cap | `run.py --max-tasks N` stops after N committed tasks; `--max-cost USD` starts no task once the estimated spend reached it; the run total of tasks, turns and USD is printed | Done |
| Metrics | one line per agent run in `backlog/metrics.jsonl` (task, role, attempt, model, effort, is_error, turns, duration, cost, tokens with `cache_creation_1h_input_tokens`, denial count, `outcome`, `started_at` and `ended_at` in UTC, ISO 8601, seconds), part of the task commit; agents run with `--output-format json`. Implementer `outcome`: `passed` (gate passed) or the failed step; `reviewer` and `security-reviewer`: `approved`, `rejected`, `invalid`, `agent`; all: `limit`, `interrupted` (stopped by the owner), `error` (the orchestrator failed unexpectedly during the attempt). A run without a readable answer has no usage numbers. Each gate run of `run.py`, also of `--resume` and `--approve`, adds a line with `role` `gate`, `task`, `attempt` (1 for an approval), `started_at`, `ended_at`, `outcome` (`passed`, the failed step, `interrupted` or `error`) and `steps` (step name to duration in ms, only the steps that ran; empty when the gate did not end). Runs of `gate.py` by hand or by an agent add none; the latter are part of the agent time. A blocked task adds a line with `role` `orchestrator`, `outcome` `blocked` and `step`. A committed task adds, in its commit, a line with `role` `commit`, `task`, `files` and `changed_lines` (insertions plus deletions of the commit, without `metrics.jsonl` and `inbox.jsonl`). After the plan limit, an immediate stop or an unexpected error, the lines wait in `backlog/.metrics-pending.jsonl` (ignored by git) and move to `metrics.jsonl` with the next lines stored | Done |
| Efficiency report | `python3 orchestrator/efficiency.py [--group E04]`: per epic, from `metrics.jsonl` and `index.json`, no tokens; measures in ADR-0012. The first run of each role in a task is normal cost, also of the security reviewer, and later ones are rework. Time columns: `hours` wall-clock (first `started_at` to last `ended_at`, waits included), `agent-h`, `gate-h`, `gate-share` (gate of agent plus gate time), `min/task` (median agent plus gate minutes of the done tasks whose lines all have times). `gate` lines count as time only, never as cost, rework or stops; lines without times are left out of the time columns and counted below the table. `run.py` prints the rows of the groups it worked on after the run total (lines still pending are not in them). `commit` lines never count as cost, rework or time. `--sizes` prints instead, over all tasks with a `commit` line, the count, rework share and median agent minutes per size bucket (`<100`, `100-299`, `300-599`, `600+`), and lists the done tasks of the group (`--group`, else all) below 100 or from 600 changed lines | Done |
| Permission denials | each distinct denial of a task becomes an inbox entry (`source` `orchestrator`, `type` `process`) naming tool and command or path | Done |
| Findings inbox and triage | `backlog/inbox.jsonl`, triage task per epic | Done |
| Context size checks | gate step `context` (`orchestrator/checks.py`): root `CLAUDE.md` ≤ 80 lines, other `CLAUDE.md` under `src/` and `samples/` ≤ 40, task files of `todo` tasks ≤ 60; an unclosed code fence also fails | Done |
| Project settings that turn checks off | same gate step: any `*.csproj` with `NoWarn` or `NuGetAuditSuppress`, `TreatWarningsAsErrors` other than `true`, or `AllowUnsafeBlocks` other than `false`, fails; needed uses in `orchestrator/project_allowlist.txt` (`path setting reason`) | Done |
| Secret scan | same gate step: private key header, AWS key id, JWT, literal `Password=`/`password:`/`secret` value in tracked or new files; accepted findings in `orchestrator/secret_allowlist.txt` (`path reason`) | Done |
| Security review | a [second reviewer](#security-review) when the changes touch `SECURITY_PATHS` | Done |
| ASVS requirement table | same gate step (`orchestrator/asvs.py`), over `docs/security/asvs/V*.md`. Fails on an id of `HEAD` that is gone, a repeated id, a changed level or requirement text, an unknown state, or a wrong number of columns. `proven` and `decision` need a path, and every listed path is a file of the repository, tracked or new and not ignored; `planned` needs an epic or task id of `docs/roadmap.md` or `backlog/index.json`; `not-applicable` needs a reason. `open` rows pass until version 1.0 (E11). In CI `HEAD` already holds the changes, so a step runs `orchestrator/asvs.py <base>` (base of the pull request, or commit before the push): it also fails when any commit since the base removes or edits a row, even if a later one restores it, or when the base is missing (forced push). `python3 orchestrator/asvs.py` prints the count of each state per chapter | Done |
| Vulnerable packages and licenses | gate step `packages` (`orchestrator/packages_check.py`), after `build`. Licenses, always: every resolved package of the solution has an expression of MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause or PostgreSQL, else it is in `orchestrator/license_allowlist.txt` (`package version reason`). Vulnerabilities of any severity, direct or transitive: when `CI` is set, or `Directory.Packages.props` or a `*.csproj` differs from `HEAD` (needs the network). When that command cannot run, the step fails in CI and prints one line elsewhere | Done |
| Whole modules in `Context` | the validator limits each `**` pattern ([Task file](#task-file-backloge04-t002-create-tenantmd)); the `new-task` skill asks for the golden slice and exact files | Done |
| Parallel agents | serial for now; trigger in `docs/roadmap.md` | Deferred |
| Notifications | the owner reads the output of `run.py` | Not handled |
| Known blocker reported by an earlier task | the finding waits in the inbox for the triage at the end of the epic, so a later task hits it again (E04-T003 reported what blocked E04-T007) | After E04 |
| Failure with a cause outside `Allowed paths` | a `blocker` of the implementer with a `path` outside them ends the retries of a failed gate; a [blocker fix](#blocker-fix) runs, or the failure file has the fix for the owner | Done |
| Context of a retry | the failure and the last 40 lines of the previous answer | Done |
| Findings of a blocked task | the failure file keeps those of all attempts and roles; `--resume` stores each once | Done |
| Stopping a run | Ctrl+C or `run.py --stop`: after the current task; a second Ctrl+C or `--stop --now`: at once, the attempt is undone. Closing the terminal (SIGHUP) works like `--stop --now`; under `nohup` the run goes on. Output whose reader is gone (closed terminal, `\| tee` ended by Ctrl+C) is dropped: the run does not fail on it | Done |
| CPU of a run | agents, their commands and the gate get half of the threads (`--cpus N` changes it): `run.py` starts again in a systemd user scope with `CPUQuota` in `background.slice`; when there is no scope, or its cgroup lacks the quota in `cpu.max` (cpu controller not delegated to the user manager, which ignores `CPUQuota` without an error), `nice` and CPU affinity; the first output line says which. Full rebuild and gate on 12 threads: 98 s without a limit (20 s of them at 95 % CPU or more), 102 s with 6 threads (none), 129 s with 4, 115 s with affinity. Containers are not included (about 0.4 threads on average). A run, `--resume` and `--approve` first shut down the .NET build servers, so that none started outside the limit is reused; a build started by hand during a run can still leave a compiler server outside the limit. `gate.py` started by hand limits itself the same way; under an agent it keeps the limit of the run (`ORCHESTRATOR_CPU_LIMITED`), and in CI (`CI` is set) it has none without `--cpus`. A run and a gate started by hand at the same time have one limit each | Done |
| Scheduled retry after the plan limit | the owner starts `run.py` again after the reset time | After E04 |
| Change of the architecture tests | a [rules task](#rules-task), checked against the tests and fixtures of the last commit | Done |
| Task blocked by a bug in a rule | the implementer reports a `blocker` with the fix, and the [blocker fix](#blocker-fix) is a rules task | Done |
| Reuse in another project | paths, stack and commands of this project are in the Python code (`RULES_FOLDER`, gate steps, allowed commands). Design: see "Reusable flow" below | After E04 |
| `/caveman full` in the root `CLAUDE.md` | agent sessions do not have that skill, so it is asked for in interactive sessions only | Done |

### Designs for after E04
**Reusable flow.** Separate the engine from the project:
- One configuration file with rule paths, gate steps, allowed commands and size limits; the Python code names no path or tool of this project.
- The configuration also maps a kind of change to the paths it needs (endpoint: host tests), and the validator checks it. Today only the `new-task` skill says so.
- A template repository with the engine, prompts, skills, an empty backlog and the first epic (skeleton, gate, rules task).
- Proof: the template builds a small system from zero without a stop.

## Skills (`.claude/skills/`, created in E01)
- `new-slice` — scaffold a feature folder from the golden slice.
- `new-module` — module project, `.Contracts`, `CLAUDE.md`, manifest, schema, test project, architecture test registration.
- `add-migration` — EF Core migration for a module or tenant schema.
- `new-task` — write a task file in the format above.

## Frontend (later, separate repo)
The backend publishes `openapi.json`; the Angular repo generates its TypeScript client from it. Frontend agents never read C# code. The frontend repo has its own L0 `CLAUDE.md` (Angular, PrimeNG, Tailwind via `tailwindcss-primeui`, Transloco) and a golden page (list + form).
