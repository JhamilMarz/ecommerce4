import contextlib
import io
import itertools
import json
import os
import signal
import subprocess
import sys
import tempfile
import time
import unittest
from datetime import UTC, datetime, timedelta
from pathlib import Path
from unittest import mock

ORCHESTRATOR = str(Path(__file__).resolve().parents[1])
sys.path.insert(0, ORCHESTRATOR)

import agents
import backlog
import gate
import run
from agents import AgentResult
from gate import GateResult

TASK = """---
id: {id}
title: Title of {id}
epic: changes
model: haiku
commit: feat(x)
depends_on: []
---
## Goal
Goal.
## Context
- a.md
## Allowed paths
- src/**
## Acceptance criteria
- [ ] Works
## Verification
true
## Out of scope
- Nothing
"""

GREEN = GateResult(True, None, "")
RED = GateResult(False, "tests", "Failed T.Should_Work")
APPROVED = '{"approved": true, "reasons": []}'
REJECTED = '{"approved": false, "reasons": ["src/new.txt: wrong text", "no test"]}'
NOTED = '{"approved": true, "reasons": [], "notes": ["stale comment"]}'
SECURITY_RULES = "Rules of the security reviewer."
NO_FINDINGS = "agent result\n```followups\n[]\n```"
FOUND = 'done\n```followups\n[{"type": "defect", "text": "broken", "path": "a.py"}]\n```'


# A real `run.py` process with a fake agent, gate and reviewer; the one named by `waits_in` runs `CHILD`.
DRIVER = r"""
import signal, sys
from pathlib import Path

orchestrator, root, scratch, waits_in, gate_result, hangup, child, *arguments = sys.argv[1:]
sys.path.insert(0, orchestrator)
import agents, gate, run

root = Path(root)
agents.SECURITY_REVIEWER_RULES = agents.REVIEWER_RULES
signal.signal(signal.SIGHUP, getattr(signal, hangup))
command = [sys.executable, "-c", child, scratch]


def agent(task, prompt):
    (root / "src/partial.txt").write_text("partial")
    if waits_in == "agent":
        agents.run_process(command, "", root)
    return agents.AgentResult(True, "done\n```followups\n[]\n```")


def run_gate():
    if waits_in == "gate":
        gate.run_in_own_session(command, root)
    if gate_result == "green":
        return gate.GateResult(True, None, "")
    return gate.GateResult(False, "tests", "Failed T.Should_Work")


def reviewer(task, prompt):
    if waits_in == "review":
        agents.run_process(command, "", root)
    return agents.AgentResult(True, '{"approved": true, "reasons": []}')


sys.exit(run.main(arguments, agent, reviewer, run_gate, root, release=lambda: print("released")))
"""

# Starts a grandchild that leaves `survived` behind after a while, says `ready` and waits for `go`.
CHILD = r"""
import pathlib, subprocess, sys, time

scratch = pathlib.Path(sys.argv[1])
later = "import pathlib, sys, time; time.sleep(2); pathlib.Path(sys.argv[1]).touch()"
subprocess.Popen([sys.executable, "-c", later, str(scratch / "survived")])
(scratch / "ready").touch()
while scratch.exists() and not (scratch / "go").exists():
    time.sleep(0.01)
"""


class RunTestCase(unittest.TestCase):
    """A temporary git repository with two tasks; it has no tests, so other test modules can import it."""

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.prompts = []
        self.review_prompts = []
        self.efforts = []
        self.models = []
        self.gate_runs = 0
        # Outside the repository of the test, whose working tree must be clean.
        rules = tempfile.TemporaryDirectory()
        self.addCleanup(rules.cleanup)
        self.security_rules = Path(rules.name) / "security-reviewer.md"
        self.security_rules.write_text(f"---\nname: security-reviewer\n---\n{SECURITY_RULES}\n", encoding="utf-8")
        patch = mock.patch.object(agents, "SECURITY_REVIEWER_RULES", self.security_rules)
        patch.start()
        self.addCleanup(patch.stop)
        self.write("src/old.txt", "old")
        self.write("other.txt", "other")
        self.write(".gitignore", f"{run.PENDING_METRICS}\n")
        for task_id in ("X-1", "X-2"):
            self.write(f"backlog/{task_id}.md", TASK.format(id=task_id))
        tasks = [{"id": i, "file": f"{i}.md", "status": "todo", "depends_on": []} for i in ("X-1", "X-2")]
        self.write("backlog/index.json", json.dumps({"tasks": tasks}))
        self.git("init", "-q")
        for name, value in (("user.name", "t"), ("user.email", "t@example.com"), ("commit.gpgsign", "false")):
            self.git("config", name, value)
        self.commit()

    def write(self, name, text):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def git(self, *arguments):
        process = subprocess.run(["git", *arguments], cwd=self.root, check=True, capture_output=True, text=True)
        return process.stdout

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", "commit")

    def run_main(self, actions=(), gates=(), reviews=(), arguments=("--once",), confirm=lambda _: False, **options):
        """Run with a fake agent that performs one action per attempt, a fake gate and a fake reviewer.

        A gate or a review that is callable is called first, to do something while it "runs".
        """
        actions, gates, reviews = iter(actions), iter(gates), iter(reviews)

        def agent(task, prompt):
            self.efforts.append(task.effort)
            self.models.append(task.model)
            self.prompts.append(prompt)
            return next(actions)() or AgentResult(True, NO_FINDINGS)

        def run_gate():
            self.gate_runs += 1
            result = next(gates)
            return result() if callable(result) else result

        def reviewer(_, prompt):
            self.review_prompts.append(prompt)
            answer = next(reviews)
            answer = answer() if callable(answer) else answer
            return answer if isinstance(answer, AgentResult) else AgentResult(True, answer)

        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = run.main(list(arguments), agent, reviewer, run_gate, self.root, confirm, **options)
        return code, output.getvalue()

    def edit(self, name="src/new.txt", text="new"):
        return lambda: self.write(name, text)

    def edits(self, name="src/new.txt"):
        """Three attempts with different content, so that none counts as a retry without changes."""
        return [self.edit(name, f"version {number}") for number in range(3)]

    def statuses(self):
        index = json.loads((self.root / "backlog/index.json").read_text(encoding="utf-8"))
        return [entry["status"] for entry in index["tasks"]]

    def report(self):
        return (self.root / "backlog/X-1.failure.md").read_text(encoding="utf-8")


class RunTests(RunTestCase):
    def assert_blocked(self, step, attempts):
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertEqual(len(self.prompts), attempts)
        self.assertIn(f"- Step: {step}\n- Attempts: {attempts}\n", self.report())

    def test_should_commit_task_when_approved(self):
        def change():
            self.write("src/new.txt", "new line")
            (self.root / "src/old.txt").unlink()

        code, _ = self.run_main([change], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertEqual(self.git("log", "-1", "--format=%B").strip(), "feat(x): title of X-1 [X-1]")
        self.assertEqual(self.git("rev-list", "--count", "HEAD").strip(), "2")
        changes = self.git("show", "--format=", "--name-status", "--no-renames", "HEAD").splitlines()
        expected = ["M\tbacklog/index.json", "A\tbacklog/metrics.jsonl", "A\tsrc/new.txt", "D\tsrc/old.txt"]
        self.assertEqual(changes, expected)
        self.assertIn('"status": "done"', self.git("show", "HEAD:backlog/index.json"))
        self.assertEqual(self.git("status", "--porcelain"), "")

        self.assertIn("Title of X-1", self.prompts[0])
        self.assertNotIn("name: implementer", self.prompts[0])
        self.assertNotIn("name: reviewer", self.review_prompts[0])
        self.assertIn("## Acceptance criteria\n- [ ] Works", self.review_prompts[0])
        self.assertIn("+++ b/src/new.txt", self.review_prompts[0])
        self.assertIn("+new line", self.review_prompts[0])
        self.assertIn("-old", self.review_prompts[0])

    def test_should_send_reasons_when_rejected_then_approved(self):
        def fix():
            # The review must not stage anything, or the implementer could not undo changes.
            self.assertEqual(self.git("diff", "--cached", "--name-only"), "")
            self.write("src/new.txt", "fixed")

        code, _ = self.run_main([self.edit(), fix], [GREEN, GREEN], [REJECTED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.gate_runs, 2)
        self.assertIn("Step: review\n\n~~~\n- src/new.txt: wrong text\n- no test\n~~~", self.prompts[1])
        self.assertIn("+fixed", self.review_prompts[1])
        self.assertEqual(self.git("show", "HEAD:src/new.txt"), "fixed")

    def test_should_block_task_when_rejections_are_exhausted(self):
        code, _ = self.run_main(self.edits(), [GREEN] * 3, [REJECTED] * 3)
        self.assertEqual(code, 1)
        self.assert_blocked("review", 3)
        self.assertIn("- no test", self.report())
        self.assertEqual(self.git("rev-list", "--count", "HEAD").strip(), "1")
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_share_retry_budget_when_gate_and_review_fail(self):
        code, _ = self.run_main(self.edits(), [RED, GREEN, GREEN], [REJECTED] * 2)
        self.assertEqual(code, 1)
        self.assert_blocked("review", 3)

    def test_should_only_review_again_when_answer_is_invalid(self):
        code, _ = self.run_main([self.edit()], [GREEN], ["Looks good, approved", APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(len(self.prompts), 1)
        self.assertEqual(self.gate_runs, 1)
        self.assertEqual(self.statuses(), ["done", "todo"])

    def implementer_lines(self):
        return [(line["model"], line["effort"]) for line in self.metrics() if line["role"] == "implementer"]

    def test_should_retry_haiku_task_with_sonnet_when_gate_fails(self):
        _, output = self.run_main(self.edits(), [RED] * 3)
        self.assertEqual(self.models, ["haiku", "sonnet", "sonnet"])
        self.assertEqual(self.efforts, ["medium", "medium", "high"])
        self.assertIn("X-1: attempt 1 of 3 (claude-haiku-5-5, effort medium)", output)
        self.assertIn("X-1: attempt 2 of 3 (claude-sonnet-5-6, effort medium)", output)
        self.assertIn("X-1: attempt 3 of 3 (claude-sonnet-5-6, effort high)", output)

    def test_should_retry_haiku_task_with_sonnet_when_review_rejects(self):
        code, _ = self.run_main([self.metered(), self.metered("src/b.txt")], [GREEN] * 2, [REJECTED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.models, ["haiku", "sonnet"])
        expected = [("claude-haiku-5-5", "medium"), ("claude-sonnet-5-6", "medium")]
        self.assertEqual(self.implementer_lines(), expected)

    def test_should_keep_model_when_task_is_not_haiku(self):
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("model: haiku", "model: sonnet"))
        self.commit()
        self.run_main(self.edits(), [RED] * 3)
        self.assertEqual(self.models, ["sonnet"] * 3)
        self.assertEqual(self.efforts, ["medium", "high", "high"])

    def test_should_not_count_review_only_attempt_when_changing_model(self):
        code, output = self.run_main(self.edits()[:2], [GREEN] * 2, ["unreadable", REJECTED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.models, ["haiku", "sonnet"])
        self.assertEqual(self.efforts, ["medium", "medium"])
        self.assertIn("X-1: attempt 2 of 3 (claude-sonnet-5-6, effort high)", output)

    def test_should_block_task_when_every_answer_is_invalid(self):
        code, _ = self.run_main([self.edit()], [GREEN], ["approved"] * 3)
        self.assertEqual(code, 1)
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertIn("- Step: review\n- Attempts: 3\n", self.report())
        self.assertIn("did not answer with the expected JSON:\napproved", self.report())

    def test_should_block_without_retry_when_reviewer_process_fails(self):
        code, _ = self.run_main([self.edit()], [GREEN], [AgentResult(False, "exit code 1")])
        self.assertEqual(code, 1)
        self.assert_blocked("reviewer", 1)

    def security_reviews(self):
        """Say for each review whether it was the one of the security reviewer."""
        return [prompt.startswith(SECURITY_RULES) for prompt in self.review_prompts]

    def test_should_commit_after_both_reviews_when_listed_path_changes(self):
        paths = (
            "src/BuildingBlocks/Platform.Auth/a.cs",
            "src/BuildingBlocks/Platform.Keycloak/a.cs",
            "src/BuildingBlocks/Platform.MultiTenancy/a.cs",
            "src/BuildingBlocks/Platform.Persistence/a.cs",
            "src/BuildingBlocks/Platform.Web/a.cs",
            "src/Modules/New/a.cs",
            "src/Host/Platform.Host/a.cs",
            "deploy/a.yml",
        )
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("- src/**", "- src/**\n- deploy/**"))
        self.commit()
        start = self.git("rev-parse", "HEAD").strip()
        for path in paths:
            with self.subTest(path):
                self.git("reset", "-q", "--hard", start)
                self.review_prompts.clear()
                code, _ = self.run_main([self.edit(path)], [GREEN], [APPROVED, APPROVED])
                self.assertEqual(code, 0)
                self.assertEqual(self.security_reviews(), [False, True])
                self.assertIn(f"+++ b/{path}", self.review_prompts[1])
                self.assertIn("## Acceptance criteria\n- [ ] Works", self.review_prompts[1])
                self.assertEqual(self.statuses(), ["done", "todo"])

    def test_should_review_security_when_file_is_deleted_or_moved_from_listed_path(self):
        self.write("src/Host/a.cs", "a")
        self.commit()
        move = (self.root / "src/Host/a.cs").rename
        code, _ = self.run_main([lambda: move(self.root / "src/a.cs") and None], [GREEN], [APPROVED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.security_reviews(), [False, True])

    def test_should_review_once_when_no_listed_path_changes(self):
        code, _ = self.run_main([self.edit("src/BuildingBlocks/Platform.Money/deploy/a.cs")], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.security_reviews(), [False])

    def test_should_not_review_security_when_first_reviewer_rejects(self):
        reviews = [REJECTED, APPROVED, APPROVED]
        code, _ = self.run_main(self.edits("src/Host/a.cs")[:2], [GREEN] * 2, reviews)
        self.assertEqual(code, 0)
        self.assertEqual(self.security_reviews(), [False, False, True])

    def test_should_run_both_reviews_again_when_security_reviewer_rejects(self):
        reviews = [APPROVED, REJECTED, APPROVED, APPROVED]
        code, _ = self.run_main(self.edits("src/Host/a.cs")[:2], [GREEN] * 2, reviews)
        self.assertEqual(code, 0)
        self.assertEqual(self.security_reviews(), [False, True, False, True])
        self.assertIn("Step: security review\n\n~~~\n- src/new.txt: wrong text\n- no test\n~~~", self.prompts[1])

    def test_should_block_task_when_security_reviewer_always_rejects(self):
        code, _ = self.run_main(self.edits("src/Host/a.cs"), [GREEN] * 3, [APPROVED, REJECTED] * 3)
        self.assertEqual(code, 1)
        self.assert_blocked("security review", 3)
        self.assertEqual(self.git("rev-list", "--count", "HEAD").strip(), "1")

    def test_should_stop_early_when_retry_after_security_review_changes_nothing(self):
        code, _ = self.run_main([self.edit("src/Host/a.cs")] * 2, [GREEN], [APPROVED, REJECTED])
        self.assertEqual(code, 1)
        self.assert_blocked("security review", 2)

    def test_should_only_repeat_security_review_when_its_answer_is_invalid(self):
        reviews = [APPROVED, "unreadable", REJECTED, APPROVED, APPROVED]
        code, _ = self.run_main(self.edits("src/Host/a.cs")[:2], [GREEN] * 2, reviews)
        self.assertEqual(code, 0)
        # The rejection changes the files, so the earlier approval no longer counts.
        self.assertEqual(self.security_reviews(), [False, True, True, False, True])

    def test_should_run_security_review_when_first_answer_was_invalid(self):
        code, _ = self.run_main([self.edit("src/Host/a.cs")], [GREEN], ["unreadable", APPROVED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.security_reviews(), [False, False, True])

    def test_should_block_without_retry_when_security_reviewer_process_fails(self):
        code, _ = self.run_main([self.edit("src/Host/a.cs")], [GREEN], [APPROVED, AgentResult(False, "exit code 1")])
        self.assertEqual(code, 1)
        self.assert_blocked("security-reviewer", 1)

    def test_should_store_notes_and_metrics_of_security_reviewer_with_its_role(self):
        code, _ = self.run_main([self.metered("src/Host/a.cs")], [GREEN], [self.reply(APPROVED), self.reply(NOTED)])
        self.assertEqual(code, 0)
        self.assertEqual(self.inbox("HEAD"), [self.finding("security-reviewer", "review-note", "stale comment", "")])
        expected = [("implementer", "passed"), ("reviewer", "approved"), ("security-reviewer", "approved")]
        self.assertEqual(self.outcomes("HEAD"), expected)
        line = self.metrics("HEAD")[2]
        self.assertEqual((line["model"], line["effort"], line["attempt"]), ("claude-sonnet-5-6", "high", 1))

    def test_should_review_security_when_task_is_resumed(self):
        self.run_main([self.edit("src/Host/a.cs")] * 2, [RED] * 2)
        self.prompts.clear()
        code, _ = self.resume(gates=[GREEN], reviews=[APPROVED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.security_reviews(), [False, True])

    def test_should_stop_before_implementer_when_rules_file_is_missing(self):
        for name in ("IMPLEMENTER_RULES", "REVIEWER_RULES", "SECURITY_REVIEWER_RULES"):
            with self.subTest(name), mock.patch.object(agents, name, self.root / "missing.md"):
                code, output = self.run_main()
                self.assertEqual(code, 1)
                self.assertIn("the rules of an agent cannot be used:\n", output)
                self.assertIn("missing.md: the file is missing", output)
                self.assertEqual(self.prompts, [])
                self.assertEqual(self.statuses(), ["todo", "todo"])
                self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_refuse_to_resume_and_keep_changes_when_rules_file_is_missing(self):
        self.block()
        report = self.report()
        self.security_rules.unlink()
        code, output = self.resume()
        self.assertEqual(code, 1)
        self.assertIn("security-reviewer.md: the file is missing", output)
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertEqual(self.report(), report)
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_block_task_when_commit_fails(self):
        hook = self.root / ".git/hooks/pre-commit"
        hook.parent.mkdir(exist_ok=True)
        hook.write_text("#!/bin/sh\necho refused >&2\nexit 1\n", encoding="utf-8")
        hook.chmod(0o755)
        code, _ = self.run_main([self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 1)
        self.assert_blocked("commit", 1)
        self.assertIn("refused", self.report())
        self.assertEqual(self.git("diff", "--cached", "--name-only"), "")

    def test_should_run_tasks_until_none_is_ready(self):
        edits = [self.edit("src/a.txt"), self.edit("src/b.txt")]
        code, output = self.run_main(edits, [GREEN] * 2, [APPROVED] * 2, [])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "done"])
        subjects = self.git("log", "--format=%s").splitlines()
        self.assertEqual(subjects, ["feat(x): title of X-2 [X-2]", "feat(x): title of X-1 [X-1]", "commit"])
        self.assertIn("No task is ready\nDone (2): X-1, X-2\nNeeds approval (0): -\nBlocked (0): -\n", output)

    def test_should_stop_with_summary_when_task_is_blocked(self):
        code, output = self.run_main(self.edits(), [RED] * 3, [], [])
        self.assertEqual(code, 1)
        self.assert_blocked("gate: tests", 3)
        self.assertIn("Done (0): -\nNeeds approval (0): -\nBlocked (1): X-1\nIn progress (0): -\nWaiting (1): X-2\n", output)

    def test_should_keep_first_letter_when_title_starts_with_acronym(self):
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("Title of X-1", "CI workflow"))
        self.commit()
        self.run_main([self.edit()], [GREEN], [APPROVED])
        self.assertEqual(self.git("log", "-1", "--format=%s").strip(), "feat(x): CI workflow [X-1]")

    def test_should_send_gate_output_when_retrying(self):
        code, _ = self.run_main([self.edit(), self.edit()], [RED, GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertNotIn("previous attempt failed", self.prompts[0].partition("# Task")[2])
        self.assertIn("# The previous attempt failed\n\nStep: gate: tests", self.prompts[1])
        self.assertIn("Failed T.Should_Work", self.prompts[1])

    def test_should_block_task_when_retries_are_exhausted(self):
        code, _ = self.run_main(self.edits(), [RED] * 3)
        self.assertEqual(code, 1)
        self.assert_blocked("gate: tests", 3)
        self.assertIn("Failed T.Should_Work", self.report())
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_fail_attempt_without_gate_when_path_is_not_allowed(self):
        def tracked():
            self.write("other.txt", "changed")
            (self.root / "src/old.txt").rename(self.root / "moved.txt")

        def undo():
            self.git("restore", "other.txt", "src/old.txt")
            (self.root / "moved.txt").unlink()
            (self.root / "folder/untracked.txt").unlink()

        code, _ = self.run_main([tracked, self.edit("folder/untracked.txt"), undo], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.gate_runs, 1)
        self.assertIn("\nmoved.txt\nother.txt\n", self.prompts[1])
        self.assertNotIn("src/old.txt", self.prompts[1])
        self.assertIn("\nfolder/untracked.txt\n", self.prompts[2])

    def test_should_block_task_when_every_attempt_violates_paths(self):
        code, _ = self.run_main(self.edits("other.txt"))
        self.assertEqual(code, 1)
        self.assertEqual(self.gate_runs, 0)
        self.assert_blocked("allowed paths", 3)

    def test_should_restore_index_when_agent_changes_it(self):
        delete = (self.root / "backlog/index.json").unlink
        code, _ = self.run_main([self.edit("backlog/index.json"), delete, self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertIn("backlog/index.json (already restored)", self.prompts[1])
        self.assertIn("backlog/index.json (already restored)", self.prompts[2])

    def test_should_block_without_retry_when_agent_times_out(self):
        def time_out():
            self.write("src/partial.txt", "partial")
            return AgentResult(False, "The agent exceeded its timeout")

        code, _ = self.run_main([time_out])
        self.assertEqual(code, 1)
        self.assert_blocked("agent", 1)
        self.assertIn("exceeded its timeout", self.report())
        self.assertTrue((self.root / "src/partial.txt").exists())

    def test_should_block_without_retry_when_agent_commits(self):
        code, _ = self.run_main([lambda: (self.write("src/a.txt", "a"), self.commit()) and None])
        self.assertEqual(code, 1)
        self.assert_blocked("agent", 1)
        self.assertIn("changed HEAD", self.report())

    def test_should_refuse_to_start_when_tree_is_dirty(self):
        self.write("untracked.txt", "new")
        code, output = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("not clean:\nuntracked.txt", output)
        self.assertEqual(self.statuses(), ["todo", "todo"])

    def test_should_refuse_to_start_when_backlog_is_invalid(self):
        self.write("backlog/X-2.md", "nothing")
        self.commit()
        code, output = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("backlog is invalid:\nX-2: missing field 'id'", output)
        self.assertEqual(self.statuses(), ["todo", "todo"])

    def test_should_print_prompt_without_agent_when_dry_run(self):
        self.write("untracked.txt", "new")
        code, output = self.run_main(arguments=["--dry-run"])
        self.assertEqual(code, 0)
        self.assertIn("Next task: X-1 Title of X-1 (haiku)", output)
        self.assertIn("## Allowed paths\n- src/**", output)
        self.assertEqual(self.prompts, [])
        self.assertEqual(self.statuses(), ["todo", "todo"])

    def test_should_stop_early_when_retry_after_review_changes_nothing(self):
        answers = iter(["first answer", "replace A with B"])

        def act():
            self.write("src/new.txt", "same")
            return AgentResult(True, next(answers))

        code, _ = self.run_main([act, act], [GREEN], [REJECTED])
        self.assertEqual(code, 1)
        self.assert_blocked("review", 2)
        self.assertEqual(self.gate_runs, 1)
        self.assertIn("## Last answer of the implementer\n\nreplace A with B\n", self.report())

    def test_should_run_gate_again_when_retry_after_gate_changes_nothing(self):
        code, _ = self.run_main([self.edit()] * 2, [RED, GREEN], [APPROVED])
        self.assertEqual(code, 0)

    def test_should_stop_early_when_gate_fails_again_without_changes(self):
        code, _ = self.run_main([self.edit()] * 2, [RED] * 2)
        self.assertEqual(code, 1)
        self.assert_blocked("gate: tests", 2)

    def propose(self):
        """Run a task that changes a file and proposes a `.claude/` change, up to the approval."""
        self.write(".claude/skills/a.md", "old skill\n")
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("- src/**", "- src/**\n- .claude/skills/**"))
        self.commit()

        def act():
            self.write("src/new.txt", "new")
            self.write("backlog/proposal/skills/a.md", "new skill\n")

        return self.run_main([act], [GREEN], [APPROVED], [])

    def test_should_wait_for_approval_when_task_proposes_protected_change(self):
        code, output = self.propose()
        self.assertEqual(code, 1)
        self.assertEqual(self.statuses(), ["approval", "todo"])
        self.assertIn("--approve X-1", output)
        self.assertIn("+++ b/.claude/skills/a.md", self.review_prompts[0])
        self.assertIn("-old skill\n+new skill", self.review_prompts[0])
        self.assertNotIn("backlog/proposal", self.review_prompts[0].partition("# Diff")[2])
        self.assertEqual((self.root / ".claude/skills/a.md").read_text(), "old skill\n")

    def test_should_apply_and_commit_when_owner_approves(self):
        self.propose()
        code, output = self.run_main(gates=[GREEN], arguments=["--approve", "X-1"], confirm=lambda _: True)
        self.assertEqual(code, 0)
        self.assertIn("+new skill", output)
        self.assertEqual(self.statuses(), ["done", "todo"])
        changes = self.git("show", "--format=", "--name-only", "HEAD").splitlines()
        self.assertEqual(changes, [".claude/skills/a.md", "backlog/index.json", "backlog/metrics.jsonl", "src/new.txt"])
        gate_line = self.metrics("HEAD", gates=True)[-1]
        self.assertEqual((gate_line["role"], gate_line["outcome"]), ("gate", "passed"))
        self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_change_nothing_when_owner_declines(self):
        self.propose()
        before = self.git("status", "--porcelain")
        code, _ = self.run_main(arguments=["--approve", "X-1"])
        self.assertEqual(code, 1)
        self.assertEqual(self.git("status", "--porcelain"), before)
        self.assertEqual((self.root / ".claude/skills/a.md").read_text(), "old skill\n")

    def test_should_allow_another_approval_when_gate_fails(self):
        self.propose()
        arguments = ["--approve", "X-1"]
        code, output = self.run_main(gates=[RED], arguments=arguments, confirm=lambda _: True)
        self.assertEqual(code, 1)
        self.assertIn("Failed T.Should_Work", output)
        self.assertEqual(self.statuses(), ["approval", "todo"])
        code, _ = self.run_main(gates=[GREEN], arguments=arguments, confirm=lambda _: True)
        self.assertEqual(code, 0)

    def test_should_refuse_approval_when_task_does_not_wait_for_it(self):
        code, output = self.run_main(arguments=["--approve", "X-1"], confirm=lambda _: True)
        self.assertEqual(code, 1)
        self.assertIn("X-1 does not need approval", output)

    def test_should_fail_attempt_when_proposal_is_not_allowed(self):
        code, _ = self.run_main(self.edits("backlog/proposal/settings.json"))
        self.assertEqual(code, 1)
        self.assert_blocked("allowed paths", 3)

    def answer(self, text, name="src/new.txt"):
        def act():
            self.write(name, "new")
            return AgentResult(True, text)

        return act

    def inbox(self, revision=None):
        if revision:
            text = self.git("show", f"{revision}:backlog/inbox.jsonl")
        else:
            text = (self.root / "backlog/inbox.jsonl").read_text(encoding="utf-8")
        # Not `splitlines`: a JSON string can hold a line separator that it would split at.
        return [json.loads(line) for line in text.split("\n") if line]

    def finding(self, source="implementer", kind="defect", text="broken", path="a.py"):
        return {"task": "X-1", "source": source, "type": kind, "text": text, "path": path}

    def test_should_commit_findings_when_task_succeeds(self):
        code, _ = self.run_main([self.answer(FOUND)], [GREEN], [NOTED])
        self.assertEqual(code, 0)
        note = self.finding("reviewer", "review-note", "stale comment", "")
        self.assertEqual(self.inbox("HEAD"), [self.finding(), note])
        self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_keep_findings_of_every_attempt_once(self):
        rejected = '{"approved": false, "reasons": ["no"], "notes": ["stale comment"]}'
        actions = [self.answer(FOUND), self.answer(FOUND, "src/other.txt")]
        code, _ = self.run_main(actions, [GREEN] * 2, [rejected, NOTED])
        self.assertEqual(code, 0)
        self.assertEqual([entry["source"] for entry in self.inbox("HEAD")], ["implementer", "reviewer"])

    def test_should_store_unparsed_answer_when_block_is_missing(self):
        code, _ = self.run_main([self.answer("I could not run a command")], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.inbox("HEAD"), [self.finding(kind="unparsed", text="I could not run a command", path="")])

    def test_should_store_nothing_when_task_is_blocked(self):
        code, _ = self.run_main([self.answer(FOUND)] * 2, [RED] * 2)
        self.assertEqual(code, 1)
        self.assertFalse((self.root / "backlog/inbox.jsonl").exists())

    def test_should_store_nothing_when_commit_fails(self):
        hook = self.root / ".git/hooks/pre-commit"
        hook.parent.mkdir(exist_ok=True)
        hook.write_text("#!/bin/sh\nexit 1\n", encoding="utf-8")
        hook.chmod(0o755)
        code, _ = self.run_main([self.answer(FOUND)], [GREEN], [APPROVED])
        self.assertEqual(code, 1)
        self.assertFalse((self.root / "backlog/inbox.jsonl").exists())

    def test_should_commit_findings_when_owner_approves(self):
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("- src/**", "- .claude/**"))
        self.commit()
        act = self.answer(FOUND, "backlog/proposal/a.md")
        self.run_main([act], [GREEN], [APPROVED])
        self.assertEqual(self.statuses(), ["approval", "todo"])
        code, _ = self.run_main(gates=[GREEN], arguments=["--approve", "X-1"], confirm=lambda _: True)
        self.assertEqual(code, 0)
        self.assertEqual(self.inbox("HEAD"), [self.finding()])
        self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_restore_inbox_when_agent_changes_it(self):
        self.write("backlog/inbox.jsonl", '{"task": "old"}\n')
        self.commit()
        delete = (self.root / "backlog/inbox.jsonl").unlink
        code, _ = self.run_main([self.edit("backlog/inbox.jsonl"), delete, self.answer(FOUND)], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("backlog/inbox.jsonl (already restored)", self.prompts[1])
        self.assertIn("backlog/inbox.jsonl (already restored)", self.prompts[2])
        self.assertEqual(self.inbox("HEAD"), [{"task": "old"}, self.finding()])

    def test_should_remove_inbox_when_agent_creates_it(self):
        code, _ = self.run_main([self.edit("backlog/inbox.jsonl"), self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("backlog/inbox.jsonl (already restored)", self.prompts[1])
        self.assertFalse((self.root / "backlog/inbox.jsonl").exists())

    def add_triage_task(self):
        task = TASK.format(id="X-1").replace("depends_on: []", "triage: true\ndepends_on: []")
        self.write("backlog/X-1.md", task.replace("- src/**", "- src/**\n- backlog/inbox.jsonl"))
        self.write("backlog/inbox.jsonl", '{"task": "old"}\n')
        self.commit()

    def test_should_fail_triage_while_inbox_has_entries(self):
        self.add_triage_task()
        empty = self.edit("backlog/inbox.jsonl", "")
        code, _ = self.run_main([self.edit(), empty], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.gate_runs, 1)
        self.assertIn("Step: inbox", self.prompts[1])
        self.assertIn('{"task": "old"}', self.prompts[1])
        self.assertEqual(self.inbox("HEAD"), [])

    def test_should_count_one_inbox_entry_when_its_text_has_a_line_separator(self):
        self.add_triage_task()
        self.write("backlog/inbox.jsonl", '{"task": "old\u2028entry"}\n')
        self.commit()
        _, output = self.run_main([self.edit()] * 2)
        self.assertIn("backlog/inbox.jsonl still has 1 entries", output)

    def test_should_block_triage_when_inbox_is_not_emptied(self):
        self.add_triage_task()
        code, _ = self.run_main([self.edit()] * 2)
        self.assertEqual(code, 1)
        self.assert_blocked("inbox", 2)

    def metered(self, name="src/new.txt", turns=3, cost=0.5, denials=()):
        metrics = {
            "is_error": False,
            "num_turns": turns,
            "duration_ms": 10,
            "total_cost_usd": cost,
            "input_tokens": 1,
            "output_tokens": 2,
            "cache_read_input_tokens": 3,
            "cache_creation_input_tokens": 4,
            "permission_denials": len(denials),
        }

        def act():
            self.write(name, "new")
            return AgentResult(True, NO_FINDINGS, metrics, tuple(denials))

        return act

    def metrics(self, revision=None, gates=False, commits=False):
        """Return the metrics lines; those of the gate only with `gates`, of commits only with `commits`."""
        if revision:
            text = self.git("show", f"{revision}:backlog/metrics.jsonl")
        else:
            text = (self.root / "backlog/metrics.jsonl").read_text(encoding="utf-8")
        lines = [json.loads(line) for line in text.splitlines()]
        hidden = ([] if gates else ["gate"]) + ([] if commits else ["commit"])
        return [line for line in lines if line.get("role") not in hidden]

    def test_should_commit_size_of_task_without_backlog_logs(self):
        self.write("src/old.txt", "one\ntwo\nthree\n")
        self.write("backlog/metrics.jsonl", '{"task": "old"}\n')
        self.commit()

        def change():
            self.write("src/new.txt", "a\nb\n")
            self.write("src/old.txt", "one\n2\nthree\n")
            return AgentResult(True, '```followups\n[{"type": "defect", "text": "t", "path": ""}]\n```')

        code, _ = self.run_main([change], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("backlog/inbox.jsonl", self.git("show", "--format=", "--name-only", "HEAD"))
        # Two new lines, one replaced line and the replaced line of the status in the index.
        index = self.git("show", "--format=", "--numstat", "HEAD", "--", "backlog/index.json").split()
        expected = {"task": "X-1", "role": "commit", "files": 3, "changed_lines": 4 + int(index[0]) + int(index[1])}
        self.assertEqual(self.metrics("HEAD", commits=True)[-1], expected)
        self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_commit_one_metrics_line_per_agent_run(self):
        reviewed = AgentResult(True, APPROVED, {"is_error": False, "num_turns": 2, "total_cost_usd": 0.25})
        code, _ = self.run_main([self.metered()], [GREEN], [reviewed])
        self.assertEqual(code, 0)
        first, second = self.metrics("HEAD")
        self.assertEqual(first["task"], "X-1")
        self.assertEqual((first["role"], first["attempt"]), ("implementer", 1))
        self.assertEqual((first["model"], first["effort"]), ("claude-haiku-5-5", "medium"))
        self.assertEqual((first["num_turns"], first["cache_creation_input_tokens"]), (3, 4))
        self.assertEqual((second["role"], second["model"], second["effort"]), ("reviewer", "claude-sonnet-5-6", "high"))
        self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_not_count_metrics_file_when_checking_paths(self):
        self.write("backlog/metrics.jsonl", '{"task": "old"}\n')
        self.commit()
        code, _ = self.run_main([self.metered()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.metrics("HEAD")[0], {"task": "old"})

    def test_should_restore_metrics_when_agent_changes_it(self):
        code, _ = self.run_main([self.edit("backlog/metrics.jsonl"), self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("backlog/metrics.jsonl (already restored)", self.prompts[1])
        # Only what the orchestrator wrote is left.
        self.assertEqual([line["role"] for line in self.metrics(gates=True)], ["gate"])

    def clock(self):
        """Return a clock that is one minute later at each call."""
        minutes = itertools.count()
        return lambda: datetime(2026, 1, 1, 10, tzinfo=UTC) + timedelta(minutes=next(minutes))

    def times(self, line):
        return line["started_at"], line["ended_at"]

    def test_should_record_times_of_agent_and_gate_runs(self):
        passed = GateResult(True, None, "", steps={"context": 5, "tests": 70})
        code, _ = self.run_main([self.metered()], [passed], [self.reply(APPROVED)], clock=self.clock())
        self.assertEqual(code, 0)
        implementer, gate_line, reviewer = self.metrics("HEAD", gates=True)
        self.assertEqual(self.times(implementer), ("2026-01-01T10:00:00Z", "2026-01-01T10:01:00Z"))
        expected = {"task": "X-1", "role": "gate", "attempt": 1, "outcome": "passed"}
        expected |= {"started_at": "2026-01-01T10:02:00Z", "ended_at": "2026-01-01T10:03:00Z"}
        self.assertEqual(gate_line, expected | {"steps": {"context": 5, "tests": 70}})
        self.assertEqual(self.times(reviewer), ("2026-01-01T10:04:00Z", "2026-01-01T10:05:00Z"))

    def test_should_record_failed_step_on_gate_line(self):
        failed = GateResult(False, "tests", "Failed T.Should_Work", steps={"context": 5, "tests": 70})
        self.run_main(self.edits(), [failed, GREEN], [APPROVED])
        lines = [line for line in self.metrics(gates=True) if line["role"] == "gate"]
        self.assertEqual([(line["attempt"], line["outcome"]) for line in lines], [(1, "tests"), (2, "passed")])
        self.assertEqual(lines[0]["steps"], {"context": 5, "tests": 70})

    def test_should_store_gate_line_of_resume(self):
        self.run_main([lambda: AgentResult(False, "timeout")])
        code, _ = self.run_main([], [GREEN], [APPROVED], arguments=["--resume", "X-1"])
        self.assertEqual(code, 0)
        lines = [line for line in self.metrics("HEAD", gates=True) if line["role"] == "gate"]
        self.assertEqual([(line["task"], line["outcome"]) for line in lines], [("X-1", "passed")])

    USAGE = {"num_turns": 1, "total_cost_usd": 0.1}
    # Of a run that did not end with usage numbers.
    RUN_KEYS = {"task", "role", "attempt", "model", "effort", "started_at", "ended_at", "outcome"}

    def reply(self, text, completed=True, limit=False):
        return AgentResult(completed, text, dict(self.USAGE), (), limit)

    def outcomes(self, revision=None):
        return [(line["role"], line["outcome"]) for line in self.metrics(revision)]

    def pending(self, gates=False):
        text = (self.root / run.PENDING_METRICS).read_text(encoding="utf-8")
        lines = [json.loads(line) for line in text.splitlines()]
        return [line for line in lines if gates or line["role"] != "gate"]

    def test_should_record_failed_step_and_review_outcomes(self):
        def fix():
            self.git("restore", "other.txt")
            self.write("src/new.txt", "new")
            return self.reply(NO_FINDINGS)

        reviews = [self.reply("unreadable"), self.reply(APPROVED)]
        code, _ = self.run_main([self.metered("other.txt"), fix], [GREEN], reviews)
        self.assertEqual(code, 0)
        expected = [
            ("implementer", "allowed paths"),
            ("implementer", "passed"),
            ("reviewer", "invalid"),
            ("reviewer", "approved"),
        ]
        self.assertEqual(self.outcomes("HEAD"), expected)

    def test_should_record_gate_and_rejected_outcomes(self):
        actions = [self.metered(f"src/{number}.txt") for number in range(3)]
        reviews = [self.reply(REJECTED), self.reply(APPROVED)]
        code, _ = self.run_main(actions, [RED, GREEN, GREEN], reviews)
        self.assertEqual(code, 0)
        expected = [
            ("implementer", "gate: tests"),
            ("implementer", "passed"),
            ("reviewer", "rejected"),
            ("implementer", "passed"),
            ("reviewer", "approved"),
        ]
        self.assertEqual(self.outcomes("HEAD"), expected)

    def test_should_record_inbox_and_review_outcomes_of_unchanged_retry(self):
        self.add_triage_task()
        empty = self.edit("backlog/inbox.jsonl", "")
        actions = [self.metered(), lambda: empty() or self.reply(NO_FINDINGS)]
        code, _ = self.run_main(actions, [GREEN], [self.reply(APPROVED)])
        self.assertEqual(code, 0)
        self.assertEqual([outcome for _, outcome in self.outcomes("HEAD")], ["inbox", "passed", "approved"])

    def test_should_record_review_when_retry_after_review_changes_nothing(self):
        code, _ = self.run_main([self.metered()] * 2, [GREEN], [self.reply(REJECTED)])
        self.assertEqual(code, 1)
        expected = [("implementer", "passed"), ("reviewer", "rejected"), ("implementer", "review")]
        self.assertEqual(self.outcomes()[:3], expected)

    def test_should_add_blocked_line_when_task_is_blocked(self):
        code, output = self.run_main([lambda: AgentResult(False, "timeout")])
        self.assertEqual(code, 1)
        run_line, blocked = self.metrics()
        self.assertEqual(set(run_line), self.RUN_KEYS)
        self.assertEqual(run_line["outcome"], "agent")
        self.assertEqual(blocked, {"task": "X-1", "role": "orchestrator", "outcome": "blocked", "step": "agent"})
        self.assertIn("0 turns, 0.0000 USD", output)

    def test_should_record_agent_when_reviewer_fails(self):
        code, _ = self.run_main([self.metered()], [GREEN], [self.reply("exit code 1", completed=False)])
        self.assertEqual(code, 1)
        expected = [("implementer", "passed"), ("reviewer", "agent"), ("orchestrator", "blocked")]
        self.assertEqual(self.outcomes(), expected)

    def test_should_commit_pending_lines_once_with_next_task_after_limit(self):
        self.format_index()
        limit = self.reply("You've hit your limit", completed=False, limit=True)
        code, _ = self.run_main([self.metered()], [GREEN], [limit])
        self.assertEqual(code, 2)
        self.assertEqual(self.git("status", "--porcelain"), "")
        self.assertEqual([line["outcome"] for line in self.pending()], ["passed", "limit"])

        code, _ = self.run_main([lambda: limit])
        self.assertEqual(code, 2)
        self.assertEqual([line["outcome"] for line in self.pending()], ["passed", "limit", "limit"])

        code, _ = self.run_main([self.metered()], [GREEN], [self.reply(APPROVED)])
        self.assertEqual(code, 0)
        outcomes = [outcome for _, outcome in self.outcomes("HEAD")]
        self.assertEqual(outcomes, ["passed", "limit", "limit", "passed", "approved"])
        self.assertFalse((self.root / run.PENDING_METRICS).exists())
        self.assertEqual(self.git("status", "--porcelain"), "")

    def test_should_keep_lines_of_interrupted_attempt_in_pending_file(self):
        self.format_index()
        review = self.signalled(signal.SIGTERM, result=APPROVED)
        code, output = self.run_main([self.metered("src/partial.txt")], [GREEN], [review])
        self.assert_undone(code, output)
        implementer, reviewer = self.pending()
        self.assertEqual((implementer["outcome"], implementer["num_turns"]), ("passed", 3))
        self.assertEqual(set(reviewer), self.RUN_KEYS)
        self.assertEqual((reviewer["role"], reviewer["outcome"]), ("reviewer", "interrupted"))

    def test_should_record_interrupted_when_implementer_is_stopped_during_gate(self):
        self.format_index()
        gates = [self.signalled(signal.SIGTERM, result=GREEN)]
        code, output = self.run_main([self.metered("src/partial.txt")], gates)
        self.assert_undone(code, output)
        self.assertEqual(self.outcomes_of(self.pending()), [("implementer", "interrupted")])

    def outcomes_of(self, lines):
        return [(line["role"], line["outcome"]) for line in lines]

    def fail_unexpectedly(self):
        raise RuntimeError("boom")

    def test_should_record_error_when_agent_fails_unexpectedly(self):
        with self.assertRaises(RuntimeError):
            self.run_main([self.fail_unexpectedly])
        self.assertEqual(self.outcomes_of(self.pending()), [("implementer", "error")])

    def test_should_record_error_when_gate_fails_unexpectedly(self):
        with self.assertRaises(RuntimeError):
            self.run_main([self.metered()], [self.fail_unexpectedly])
        self.assertEqual(self.outcomes_of(self.pending()), [("implementer", "error")])

    def test_should_leave_closed_stream_unwrapped(self):
        with mock.patch.object(sys, "stdout", None), mock.patch.object(sys, "stderr", None):
            with run._output_may_close():
                self.assertIsNone(sys.stdout)
                self.assertIsNone(sys.stderr)
                print("dropped")

    def test_should_record_no_line_when_stopped_before_agent_starts(self):
        self.format_index()
        full_diff = run.full_diff

        def stop_first(*arguments):
            signal.raise_signal(signal.SIGTERM)
            return full_diff(*arguments)

        with mock.patch.object(run, "full_diff", stop_first):
            code, _ = self.run_main()
        self.assertEqual(code, 130)
        self.assertEqual(self.prompts, [])
        self.assertFalse((self.root / run.PENDING_METRICS).exists())

    def test_should_send_each_distinct_denial_to_inbox(self):
        denial = {"tool": "Bash", "target": "curl x"}
        other = {"tool": "Write", "target": ".claude/a.md"}
        actions = [self.metered(denials=[denial, other]), self.metered("src/b.txt", denials=[denial])]
        code, _ = self.run_main(actions, [RED, GREEN], [APPROVED])
        self.assertEqual(code, 0)
        entries = [entry for entry in self.inbox("HEAD") if entry["source"] == "orchestrator"]
        self.assertEqual([entry["type"] for entry in entries], ["process", "process"])
        self.assertEqual(entries[0]["text"], "The agent was denied the tool Bash: curl x")
        self.assertIn("Write: .claude/a.md", entries[1]["text"])

    def assert_only_index_differs(self):
        """The test index is not formatted like the one `set_status` writes, so only its formatting may differ."""
        self.assertIn(self.git("status", "--porcelain"), ("", " M backlog/index.json\n"))

    def hit_limit(self):
        self.write("src/partial.txt", "partial")
        self.write("backlog/proposal/a.md", "x")
        (self.root / "src/old.txt").write_text("changed")
        return AgentResult(False, "You've hit your limit · resets 3pm", {"num_turns": 1, "total_cost_usd": 0.1}, (), True)

    def test_should_undo_attempt_and_exit_with_2_when_usage_limit_is_hit(self):
        code, output = self.run_main([self.hit_limit], arguments=[])
        self.assertEqual(code, 2)
        self.assertEqual(self.statuses(), ["todo", "todo"])
        self.assert_only_index_differs()
        self.assertFalse((self.root / "src/partial.txt").exists())
        self.assertFalse((self.root / "backlog/proposal").exists())
        self.assertFalse((self.root / "backlog/X-1.failure.md").exists())
        self.assertIn("resets 3pm", output)
        self.assertEqual(len(self.prompts), 1)

    def test_should_pause_when_reviewer_hits_usage_limit(self):
        limit = AgentResult(False, "You've hit your limit · resets 3pm", None, (), True)
        code, _ = self.run_main([self.edit()], [GREEN], [limit])
        self.assertEqual(code, 2)
        self.assertEqual(self.statuses(), ["todo", "todo"])
        self.assert_only_index_differs()

    def block(self, text=FOUND):
        """Run a task until the gate blocks it; its changes stay in the working tree."""
        code, _ = self.run_main([self.answer(text)] * 2, [RED] * 2)
        self.assertEqual(code, 1)
        self.assert_blocked("gate: tests", 2)
        self.prompts.clear()

    def resume(self, *arguments, **options):
        return self.run_main(*arguments, **options, arguments=["--resume", "X-1"])

    def test_should_commit_existing_changes_without_implementer_when_resumed(self):
        self.block()
        code, output = self.resume(gates=[GREEN], reviews=[NOTED])
        self.assertEqual(code, 0)
        self.assertEqual(self.prompts, [])
        self.assertIn("X-1: attempt 1 of 3 (no implementer)", output)
        self.assertIn("+++ b/src/new.txt", self.review_prompts[0])
        self.assertNotIn("failure.md", self.review_prompts[0])
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertEqual(self.git("show", "HEAD:src/new.txt"), "new")
        self.assertEqual(self.git("status", "--porcelain"), "")
        self.assertFalse((self.root / "backlog/X-1.failure.md").exists())
        self.assertEqual(self.inbox("HEAD"), [self.finding(), self.finding("reviewer", "review-note", "stale comment", "")])

    def test_should_call_implementer_when_resumed_changes_are_rejected(self):
        self.block()
        code, _ = self.resume([self.edit(text="fixed")], [GREEN] * 2, [REJECTED, APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("Step: review\n\n~~~\n- src/new.txt: wrong text", self.prompts[0])
        self.assertEqual(self.git("show", "HEAD:src/new.txt"), "fixed")

    def test_should_use_sonnet_from_first_implementer_run_when_haiku_task_is_resumed(self):
        self.block()
        self.models.clear()
        self.efforts.clear()
        actions = [self.metered("src/a.txt"), self.metered("src/b.txt")]
        code, output = self.resume(actions, [RED, RED, GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.models, ["sonnet", "sonnet"])
        self.assertEqual(self.efforts, ["medium", "high"])
        self.assertIn("X-1: attempt 2 of 3 (claude-sonnet-5-6, effort medium)", output)
        resumed = [line for line in self.implementer_lines()][-2:]
        self.assertEqual(resumed, [("claude-sonnet-5-6", "medium"), ("claude-sonnet-5-6", "high")])

    def test_should_block_again_and_keep_answer_when_resumed_task_fails(self):
        self.block()
        code, _ = self.resume([lambda: AgentResult(False, "exit code 1")], [RED])
        self.assertEqual(code, 1)
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertIn("- Step: agent\n", self.report())
        self.assertIn(f"## Last answer of the implementer\n\n{FOUND}\n", self.report())
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_keep_changes_when_resumed_task_hits_usage_limit(self):
        self.block()
        report = self.report()
        limit = AgentResult(False, "You've hit your limit · resets 3pm", None, (), True)
        code, output = self.resume(gates=[GREEN], reviews=[limit])
        self.assertEqual(code, 2)
        self.assertIn("resets 3pm", output)
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertEqual(self.report(), report)
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_refuse_to_resume_when_other_files_changed(self):
        self.block()
        self.write("other.txt", "work of the owner")
        code, output = self.resume()
        self.assertEqual(code, 1)
        self.assertIn("outside `Allowed paths`:\nother.txt", output)
        self.assertEqual((self.root / "other.txt").read_text(), "work of the owner")
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertIn("gate: tests", self.report())

    def test_should_refuse_to_resume_when_task_is_not_blocked(self):
        code, output = self.resume()
        self.assertEqual(code, 1)
        self.assertIn("X-1 is not blocked", output)

    def blocking(self, path="other/cause.py", name="src/new.txt"):
        """An answer that reports a blocker in `path`."""
        entry = {"type": "blocker", "text": "flaky: seed the clock", "path": path}
        return self.answer(f"I cannot fix this\n```followups\n{json.dumps([entry])}\n```", name)

    def test_should_block_without_retry_when_blocker_is_outside_allowed_paths(self):
        code, output = self.run_main([self.blocking()], [RED])
        self.assertEqual(code, 1)
        self.assert_blocked("gate: tests", 1)
        self.assertIn("~~~\nFailed T.Should_Work\n~~~", self.report())
        self.assertIn("## Blocker\n\n- other/cause.py: flaky: seed the clock\n", self.report())
        self.assertIn("the cause is outside the task", output)

    def test_should_block_without_retry_when_blocker_is_in_architecture_tests(self):
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("- src/**", "- src/**\n- tests/**"))
        self.commit()
        self.run_main([self.blocking("tests/Platform.Architecture.Tests/Rules.cs")], [RED])
        self.assert_blocked("gate: tests", 1)

    def add_rules_task(self, committed=True):
        """Make X-1 a rules task; the folder is part of the last commit only when `committed`."""
        text = TASK.format(id="X-1").replace("epic: changes\n", "epic: changes\nrules: true\n")
        self.write("backlog/X-1.md", text.replace("- src/**", f"- {backlog.RULES_FOLDER}**"))
        if committed:
            self.write(f"{backlog.RULES_FOLDER}RulesTests.cs", "old test")
        self.format_index()

    def rules_edit(self, text="new"):
        return self.edit(f"{backlog.RULES_FOLDER}Rules.cs", text)

    def dotnet(self, *results):
        """A command runner with a real git and the given results of `dotnet test`."""
        results = iter(results)
        self.copies = []

        def run_command(command, directory):
            if command[0] == "git":
                return gate.run_in_own_session(command, directory)
            self.copies.append(directory)
            result = next(results)
            return result() if callable(result) else result

        return run_command

    PASSES = (0, "  Passed T.Should_Detect [1 ms]")
    FAILS = (1, "  Failed T.Should_Detect [1 ms]\n  Error Message:\n   not detected\n")

    def assert_no_copy(self):
        self.assertTrue(self.copies)
        for copy in self.copies:
            self.assertFalse(copy.parent.exists())

    def test_should_retry_rules_task_when_old_tests_fail_with_new_rules(self):
        self.add_rules_task()
        command = self.dotnet(self.PASSES, self.FAILS, self.PASSES, self.PASSES)
        actions = [self.rules_edit("relaxed"), self.rules_edit("valid")]
        code, output = self.run_main(actions, [GREEN] * 2, [APPROVED], run_command=command)
        self.assertEqual(code, 0, output)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertIn("Step: rules check\n", self.prompts[1])
        self.assertIn("Failed T.Should_Detect [1 ms]\n     not detected", self.prompts[1])
        self.assertIn("X-1: rules check: 1 tests of the last commit pass", output)
        self.assertEqual(len(self.review_prompts), 1)
        self.assertIn("it may not relax a rule", self.review_prompts[0])
        self.assertIn("+valid", self.review_prompts[0])
        self.assertIn("It may not relax a rule", self.prompts[0])
        self.assert_no_copy()

    def test_should_block_rules_task_when_every_attempt_relaxes_a_rule(self):
        self.add_rules_task()
        actions = [self.rules_edit(f"relaxed {number}") for number in range(3)]
        code, _ = self.run_main(actions, [GREEN] * 3, run_command=self.dotnet(*[self.PASSES, self.FAILS] * 3))
        self.assertEqual(code, 1)
        self.assert_blocked("rules check", 3)
        self.assertEqual(self.review_prompts, [])

    def test_should_say_so_when_rules_task_has_nothing_to_compare(self):
        self.add_rules_task(committed=False)
        code, output = self.run_main([self.rules_edit()], [GREEN], [APPROVED], run_command=self.dotnet())
        self.assertEqual(code, 0)
        self.assertIn("X-1: rules check: nothing to compare", output)

    def test_should_not_check_rules_when_gate_fails(self):
        self.add_rules_task()
        actions = [self.rules_edit(str(number)) for number in range(3)]
        self.run_main(actions, [RED] * 3, run_command=self.fail)
        self.assert_blocked("gate: tests", 3)

    def test_should_not_check_rules_when_task_is_not_a_rules_task(self):
        code, output = self.run_main([self.edit()], [GREEN], [APPROVED], run_command=self.fail)
        self.assertEqual(code, 0)
        self.assertNotIn("rules check", output)
        self.assertNotIn("relax a rule", self.prompts[0] + self.review_prompts[0])

    def test_should_fail_attempt_when_rules_task_changes_another_file(self):
        self.add_rules_task()
        self.run_main(self.edits(), run_command=self.fail)
        self.assert_blocked("allowed paths", 3)

    def test_should_fail_attempt_when_other_task_changes_a_rule(self):
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("- src/**", "- tests/**"))
        self.commit()
        self.run_main(self.edits(f"{backlog.RULES_FOLDER}Rules.cs"))
        self.assert_blocked("allowed paths", 3)

    def test_should_check_rules_when_rules_task_is_resumed(self):
        self.add_rules_task()
        self.run_main([lambda: self.rules_edit()() or AgentResult(False, "exit code 1")])
        command = self.dotnet(self.PASSES, self.PASSES)
        code, output = self.resume(gates=[GREEN], reviews=[APPROVED], run_command=command)
        self.assertEqual(code, 0, output)
        self.assertIn("X-1: rules check: 1 tests", output)

    def test_should_undo_attempt_and_remove_copy_when_stopped_at_once_during_rules_check(self):
        self.add_rules_task()
        command = self.dotnet(self.signalled(signal.SIGTERM, result=self.PASSES))
        code, output = self.run_main([self.rules_edit()], [GREEN], arguments=[], run_command=command)
        self.assert_undone(code, output)
        self.assert_no_copy()

    def assert_retried(self, path):
        self.run_main([self.blocking(path, f"src/{number}.txt") for number in range(3)], [RED] * 3)
        self.assert_blocked("gate: tests", 3)
        self.assertNotIn("## Blocker", self.report())

    def test_should_retry_when_blocker_has_no_path(self):
        self.assert_retried("")

    def test_should_retry_when_blocker_is_inside_allowed_paths(self):
        self.assert_retried("src/cause.py")

    def test_should_retry_when_blocker_inside_allowed_paths_is_absolute_with_line(self):
        self.assert_retried(f"{self.root}/src/cause.py:12")

    def test_should_retry_when_blocker_inside_allowed_paths_has_line_range_or_column(self):
        # Exact paths: `src/**` would also match the path with its suffix.
        allowed = "- src/cause.py\n- src/0.txt\n- src/1.txt\n- src/2.txt"
        task = TASK.format(id="X-1").replace("- src/**", allowed)
        self.write("backlog/X-1.md", task)
        self.commit()
        start = self.git("rev-parse", "HEAD").strip()
        for suffix in (":10-20", ":10:5", ":10:5-12:3"):
            with self.subTest(suffix):
                self.git("reset", "-q", "--hard", start)
                self.git("clean", "-q", "-d", "--force")
                self.prompts.clear()
                self.assert_retried(f"src/cause.py{suffix}")

    def test_should_retry_when_failure_with_blocker_is_at_allowed_paths(self):
        self.run_main([self.blocking(name="other.txt")] * 2)
        self.assert_blocked("allowed paths", 2)

    def test_should_retry_when_failure_with_blocker_is_at_inbox(self):
        self.add_triage_task()
        self.run_main([self.blocking()] * 2)
        self.assert_blocked("inbox", 2)

    def test_should_retry_when_failure_with_blocker_is_at_review(self):
        actions = [self.blocking(), self.blocking(name="src/b.txt")]
        code, _ = self.run_main(actions, [GREEN] * 2, [REJECTED, APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(len(self.prompts), 2)

    def test_should_store_blocker_in_inbox_when_gate_passes(self):
        code, _ = self.run_main([self.blocking()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        expected = self.finding(kind="blocker", text="flaky: seed the clock", path="other/cause.py")
        self.assertEqual(self.inbox("HEAD"), [expected])

    def test_should_send_previous_answer_without_findings_when_retrying(self):
        self.run_main([self.answer(FOUND), self.answer(FOUND, "src/b.txt")], [RED, GREEN], [APPROVED])
        self.assertNotIn("# Report of the previous attempt", self.prompts[0].partition("# Task")[2])
        retry = self.prompts[1].partition("# The previous attempt failed")[2]
        self.assertTrue(retry.endswith("# Report of the previous attempt\n\ndone\n"), retry)

    def block_with_findings(self):
        """Block a task in which two attempts, the reviewer and the orchestrator found something."""
        rejected = '{"approved": false, "reasons": ["no"], "notes": ["stale\u2028comment"]}'
        second = 'again\n## Findings of all attempts\n```followups\n[{"type": "process", "text": "denied"}]\n```'
        flaky = GateResult(False, "tests", "Failed T.Should_Work", ("T.Other",))
        actions = [self.answer(FOUND), self.answer(second, "src/b.txt"), self.answer(second, "src/c.txt")]
        code, _ = self.run_main(actions, [GREEN, flaky, RED], [rejected])
        self.assertEqual(code, 1)
        self.assert_blocked("gate: tests", 3)
        self.prompts.clear()

    def assert_each_finding_once(self):
        stored = [(entry["source"], entry["type"]) for entry in self.inbox("HEAD")]
        expected = [
            ("implementer", "defect"),
            ("reviewer", "review-note"),
            ("implementer", "process"),
            ("orchestrator", "defect"),
        ]
        self.assertEqual(stored, expected)
        self.assertEqual(self.inbox("HEAD")[1]["text"], "stale\u2028comment")

    def test_should_store_findings_of_blocked_task_once_when_resumed(self):
        self.block_with_findings()
        self.assertFalse((self.root / "backlog/inbox.jsonl").exists())
        noted = '{"approved": true, "reasons": [], "notes": ["stale\u2028comment"]}'
        code, _ = self.resume(gates=[GREEN], reviews=[noted])
        self.assertEqual(code, 0)
        self.assert_each_finding_once()

    def test_should_keep_findings_when_resumed_task_is_blocked_again(self):
        self.block_with_findings()
        self.resume([lambda: AgentResult(False, "exit code 1")], [RED])
        self.assertIn("- Step: agent\n", self.report())
        code, _ = self.resume(gates=[GREEN], reviews=[APPROVED])
        self.assertEqual(code, 0)
        self.assert_each_finding_once()

    def test_should_read_findings_from_answer_when_failure_file_has_no_section(self):
        self.block()
        old = self.report().partition(f"\n{run.FINDINGS_HEADING}\n")[0]
        self.write("backlog/X-1.failure.md", old)
        code, _ = self.resume(gates=[GREEN], reviews=[APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.inbox("HEAD"), [self.finding()])

    def test_should_keep_findings_of_interrupted_resume_in_failure_file(self):
        self.block()
        report = self.report()
        limit = AgentResult(False, "You've hit your limit · resets 3pm", None, (), True)
        # The reviewer finds something, then the implementer hits the limit.
        code, _ = self.resume([lambda: limit], [GREEN], [NOTED.replace("true", "false")])
        self.assertEqual(code, 2)
        self.assertTrue(self.report().startswith(report))
        self.assertEqual(self.report().count('"stale comment"'), 1)
        code, _ = self.resume(gates=[GREEN], reviews=[APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.inbox("HEAD"), [self.finding(), self.finding("reviewer", "review-note", "stale comment", "")])

    def test_should_call_implementer_when_resumed_task_with_blocker_fails_gate(self):
        self.run_main([self.blocking()], [RED])
        self.prompts.clear()
        code, _ = self.resume([self.edit(text="fixed")], [RED, GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("# Report of the previous attempt\n\nI cannot fix this\n", self.prompts[0])
        self.assertEqual([entry["type"] for entry in self.inbox("HEAD")], ["blocker"])

    def test_should_store_flaky_tests_when_gate_passes(self):
        gate_result = GateResult(True, None, "", ("T.Should_Work",))
        code, _ = self.run_main([self.edit()], [gate_result], [APPROVED])
        self.assertEqual(code, 0)
        text = "Flaky test: T.Should_Work failed in the gate and passed when it ran again. Make it deterministic."
        self.assertEqual(self.inbox("HEAD"), [self.finding("orchestrator", "defect", text, "")])

    def test_should_store_flaky_tests_when_owner_approves(self):
        self.propose()
        gate_result = GateResult(True, None, "", ("T.Should_Work",))
        code, _ = self.run_main(gates=[gate_result], arguments=["--approve", "X-1"], confirm=lambda _: True)
        self.assertEqual(code, 0)
        self.assertIn("Flaky test: T.Should_Work", self.inbox("HEAD")[0]["text"])

    def test_should_stop_after_max_tasks_and_print_totals(self):
        actions = [self.metered("src/a.txt", turns=3), self.metered("src/b.txt")]
        code, output = self.run_main(actions, [GREEN] * 2, [APPROVED] * 2, ["--max-tasks", "1"])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertIn("Run total: 1 tasks, 3 turns, 0.5000 USD estimated", output)

    def test_should_not_start_task_when_max_cost_is_reached(self):
        actions = [self.metered("src/a.txt", cost=0.75), self.metered("src/b.txt")]
        code, output = self.run_main(actions, [GREEN] * 2, [APPROVED] * 2, ["--max-cost", "0.5"])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertIn("0.7500 USD estimated, the limit is 0.5", output)
        self.assertIn("Run total: 1 tasks, 3 turns, 0.7500 USD estimated", output)

    def test_should_run_all_tasks_when_caps_are_not_reached(self):
        actions = [self.metered("src/a.txt"), self.metered("src/b.txt")]
        args = ["--max-tasks", "5", "--max-cost", "10"]
        code, output = self.run_main(actions, [GREEN] * 2, [APPROVED] * 2, args)
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "done"])
        self.assertIn("Run total: 2 tasks, 6 turns, 1.0000 USD estimated", output)

    def test_should_print_efficiency_of_worked_groups_after_total(self):
        code, output = self.run_main([self.metered("src/a.txt")], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        report = output[output.index("Run total:") :]
        self.assertIn("not the plan quota", report)
        self.assertRegex(report, r"(?m)^X +1 ")

    def test_should_keep_exit_code_when_efficiency_report_fails(self):
        with mock.patch.object(run.efficiency, "summary", side_effect=ValueError("broken")):
            code, output = self.run_main([self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertIn("No efficiency report: broken", output)

    def test_should_run_change_task_in_changes_folder(self):
        self.write("backlog/changes/C-001.md", TASK.format(id="C-001"))
        entry = {"id": "C-001", "file": "changes/C-001.md", "status": "todo", "depends_on": []}
        self.write("backlog/index.json", json.dumps({"tasks": [entry]}))
        self.commit()
        code, _ = self.run_main([self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done"])

    def format_index(self):
        """Commit the index as `set_status` writes it, so that an undone attempt leaves a clean tree."""
        backlog.set_status("X-1", "todo", self.root / "backlog")
        self.commit()

    def signalled(self, *signals, result=None, name="src/partial.txt"):
        """Write a file and receive the signals while an agent, a gate or a reviewer runs."""

        def act():
            self.write(name, "partial")
            for number in signals:
                signal.raise_signal(number)
            return result

        return act

    def assert_undone(self, code, output):
        self.assertEqual(code, 130)
        self.assertEqual(self.statuses(), ["todo", "todo"])
        self.assertEqual(self.git("status", "--porcelain"), "")
        self.assertFalse((self.root / "src/partial.txt").exists())
        self.assertFalse((self.root / "backlog/X-1.failure.md").exists())
        self.assertIn("X-1: stopped, the attempt was undone", output)

    def stop_command(self, *options):
        """What another terminal would run."""
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = run.main(["--stop", *options], root=self.root, release=self.fail)
        return code, output.getvalue()

    def test_should_finish_task_and_start_no_other_when_stop_is_requested(self):
        answers = []

        def act():
            self.write("src/new.txt", "new")
            answers.append(self.stop_command())

        code, output = self.run_main([act], [GREEN], [APPROVED], [])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertEqual(answers[0][0], 0)
        self.assertIn("to stop after the current task", answers[0][1])
        self.assertIn("Stopping: the owner asked for it", output)

    def test_should_keep_exit_code_when_stopped_task_is_blocked(self):
        actions = [self.signalled(signal.SIGUSR1, name="src/new.txt"), self.edit(text="partial")]
        code, _ = self.run_main(actions, [RED] * 2, [], [])
        self.assertEqual(code, 1)
        self.assertEqual(self.statuses(), ["blocked", "todo"])

    def test_should_finish_task_when_ctrl_c_is_pressed_once(self):
        actions = [self.signalled(signal.SIGINT, name="src/new.txt")]
        code, output = self.run_main(actions, [GREEN], [APPROVED], [])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertIn("press Ctrl+C again to stop at once", output)

    def test_should_undo_attempt_when_ctrl_c_is_pressed_twice_and_start_it_again(self):
        self.format_index()
        code, output = self.run_main([self.signalled(signal.SIGINT, signal.SIGINT)], arguments=[])
        self.assert_undone(code, output)
        code, _ = self.run_main([self.edit()], [GREEN], [APPROVED])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])

    def test_should_undo_attempt_when_stopped_at_once_during_gate(self):
        self.format_index()
        gates = [self.signalled(signal.SIGTERM, result=GREEN)]
        code, output = self.run_main([self.edit("src/partial.txt")], gates, arguments=[])
        self.assert_undone(code, output)

    def test_should_undo_attempt_when_stopped_at_once_during_review(self):
        self.write("backlog/X-1.md", TASK.format(id="X-1").replace("- src/**", "- src/**\n- .claude/**"))
        self.format_index()

        def act():
            self.write("src/partial.txt", "partial")
            self.write("backlog/proposal/a.md", "x")

        code, output = self.run_main([act], [GREEN], [self.signalled(signal.SIGTERM, result=APPROVED)], [])
        self.assert_undone(code, output)
        self.assertFalse((self.root / "backlog/proposal").exists())

    def test_should_keep_changes_when_resumed_task_is_stopped_at_once(self):
        self.block()
        report = self.report()
        code, output = self.resume(gates=[GREEN], reviews=[self.signalled(signal.SIGTERM, name="src/new.txt")])
        self.assertEqual(code, 130)
        self.assertIn("the changes are kept", output)
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertEqual(self.report(), report)
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_finish_commit_when_stopped_at_once_during_it(self):
        hook = self.root / ".git/hooks/pre-commit"
        hook.parent.mkdir(exist_ok=True)
        group = "import os; open('.git/group', 'w').write(str(os.getpgrp()))"
        hook.write_text(
            f'#!/bin/sh\nkill -TERM {os.getpid()}\nsleep 0.3\nexec "{sys.executable}" -c "{group}"\n', encoding="utf-8"
        )
        hook.chmod(0o755)
        code, output = self.run_main([self.edit()], [GREEN], [APPROVED], [])
        self.assertEqual(code, 130)
        self.assertIn("Stopping at once", output)
        self.assertEqual(self.statuses(), ["done", "todo"])
        self.assertEqual(self.git("log", "-1", "--format=%s").strip(), "feat(x): title of X-1 [X-1]")
        # Git is in another session, so the Ctrl+C of the terminal does not reach it.
        self.assertNotEqual((self.root / ".git/group").read_text(), str(os.getpgrp()))

    def test_should_keep_waiting_for_approval_when_approval_is_stopped(self):
        self.propose()
        arguments = ["--approve", "X-1"]
        gates = [self.signalled(signal.SIGINT, result=GREEN, name="src/new.txt")]
        code, output = self.run_main(gates=gates, arguments=arguments, confirm=lambda _: True)
        self.assertEqual(code, 130)
        self.assertIn("still needs approval", output)
        self.assertEqual(self.statuses(), ["approval", "todo"])
        code, _ = self.run_main(gates=[GREEN], arguments=arguments, confirm=lambda _: True)
        self.assertEqual(code, 0)

    def test_should_say_so_when_there_is_no_run_to_stop(self):
        # The file of a finished run, or of one that was killed, does not matter.
        self.write(".git/orchestrator.lock", "1")
        for options in ((), ("--now",)):
            code, output = self.stop_command(*options)
            self.assertEqual(code, 1)
            self.assertIn("No run is active", output)

    def test_should_refuse_now_without_stop(self):
        with self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
            run.main(["--now"], root=self.root)

    def test_should_refuse_second_run_in_same_repository(self):
        second = []
        released = []

        def act():
            self.write("src/new.txt", "new")
            second.append(self.run_main(release=lambda: self.fail("a refused run released")))

        code, _ = self.run_main([act], [GREEN], [APPROVED], release=lambda: released.append(True))
        self.assertEqual(code, 0)
        self.assertEqual(second[0][0], 1)
        self.assertIn("another run is active", second[0][1])
        self.assertEqual(released, [True])

    def test_should_end_child_processes_of_agent_when_another_process_stops_at_once(self):
        self.format_index()
        with tempfile.TemporaryDirectory() as directory:
            marker = Path(directory) / "marker"
            stop = (
                f"import sys, pathlib; sys.path.insert(0, {ORCHESTRATOR!r}); import run; "
                f"run.main(['--stop', '--now'], root=pathlib.Path({str(self.root)!r}))"
            )
            command = self.process_with_child(marker, f"subprocess.run([sys.executable, '-c', {stop!r}])")

            def act():
                agents.run_process(command, "", self.root)
                self.fail("the stop did not end the agent")

            code, output = self.run_main([act], arguments=[])
            self.assert_undone(code, output)
            time.sleep(2)
            self.assertFalse(marker.exists())

    def test_should_end_child_processes_of_gate_when_ctrl_c_is_pressed_twice(self):
        self.format_index()
        with tempfile.TemporaryDirectory() as directory:
            marker = Path(directory) / "marker"
            send = "os.kill(os.getppid(), signal.SIGINT); time.sleep(0.3); "
            command = self.process_with_child(marker, f"{send}{send}pass")

            def check():
                gate.run_in_own_session(command, self.root)
                self.fail("the stop did not end the gate")

            code, output = self.run_main([self.edit("src/partial.txt")], [check], arguments=[])
            self.assert_undone(code, output)
            time.sleep(2)
            self.assertFalse(marker.exists())

    def process_with_child(self, marker, then):
        """A command that starts a child, which writes `marker` after a while, then runs `then` and waits."""
        child = f"import time, pathlib; time.sleep(2); pathlib.Path({str(marker)!r}).touch()"
        code = (
            "import os, signal, subprocess, sys, time; "
            f"subprocess.Popen([sys.executable, '-c', {child!r}]); {then}; time.sleep(60)"
        )
        return [sys.executable, "-c", code]

    def test_should_limit_cpu_before_run_approval_and_resume(self):
        limits = []
        self.run_main([self.edit()], [GREEN], [APPROVED], limit_cpu=limits.append)
        self.run_main(arguments=["--approve", "X-1", "--cpus", "3"], limit_cpu=limits.append)
        self.run_main(arguments=["--resume", "X-1", "--cpus", "99"], limit_cpu=limits.append)
        self.assertEqual(limits, [None, 3, 99])

    def test_should_limit_cpu_before_anything_else_happens(self):
        def limit(_):
            print("CPU limit")
            self.assertEqual(self.statuses(), ["todo", "todo"])
            self.assertEqual(self.stop_command()[0], 1)  # No run holds the lock yet.

        _, output = self.run_main([self.edit()], [GREEN], [APPROVED], limit_cpu=limit)
        self.assertTrue(output.startswith("CPU limit\n"), output)

    def test_should_not_limit_cpu_when_dry_run_or_stop(self):
        self.run_main(arguments=["--dry-run"], limit_cpu=self.fail)
        with contextlib.redirect_stdout(io.StringIO()):
            run.main(["--stop"], root=self.root, limit_cpu=self.fail)

    def test_should_refuse_cpus_below_one(self):
        for value in ("0", "-2"):
            with self.subTest(value), self.assertRaises(SystemExit), contextlib.redirect_stderr(io.StringIO()):
                run.main(["--cpus", value], root=self.root, limit_cpu=self.fail)

    def start_run(self, waits_in, *arguments, gate_result="green", hangup="SIG_DFL", **streams):
        """Start `run.py` in a process of its own and return when it waits in the agent, the gate or the review."""
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        scratch = Path(directory.name)
        command = [sys.executable, "-c", DRIVER, ORCHESTRATOR, str(self.root), str(scratch)]
        command += [waits_in, gate_result, hangup, CHILD, *arguments]
        # Buffered output, as in a shell: what is not flushed is written when Python ends.
        environment = {name: value for name, value in os.environ.items() if name != "PYTHONUNBUFFERED"}
        process = subprocess.Popen(
            command, cwd=scratch, env=environment, stdin=subprocess.DEVNULL, start_new_session=True, **streams
        )

        def end():
            process.kill()
            process.wait()

        self.addCleanup(end)
        deadline = time.monotonic() + 30
        while not (scratch / "ready").exists():
            self.assertIsNone(process.poll(), "the run ended early")
            self.assertLess(time.monotonic(), deadline, "the run did not get there")
            time.sleep(0.01)
        return process, scratch

    def hang_up(self, waits_in, *arguments, **options):
        """Close the terminal of a run while it waits; return its exit code and scratch directory."""
        terminal, side = os.openpty()
        try:
            process, scratch = self.start_run(waits_in, *arguments, stdout=side, stderr=side, **options)
        finally:
            os.close(side)
            os.close(terminal)
        process.send_signal(signal.SIGHUP)
        if options.get("hangup") == "SIG_IGN":
            (scratch / "go").touch()
        return process.wait(30), scratch

    def test_should_undo_attempt_and_end_child_processes_when_terminal_closes(self):
        self.format_index()
        scratches = []
        for waits_in in ("agent", "gate", "review"):
            with self.subTest(waits_in):
                code, scratch = self.hang_up(waits_in)
                scratches.append(scratch)
                self.assertEqual(code, 130)
                self.assertEqual(self.statuses(), ["todo", "todo"])
                self.assertEqual(self.git("status", "--porcelain"), "")
                self.assertFalse((self.root / "src/partial.txt").exists())
        time.sleep(2.5)
        self.assertEqual([(scratch / "survived").exists() for scratch in scratches], [False] * 3)

    def test_should_keep_changes_when_terminal_closes_during_resume(self):
        self.block()
        report = self.report()
        code, _ = self.hang_up("gate", "--resume", "X-1")
        self.assertEqual(code, 130)
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertEqual(self.report(), report)
        self.assertTrue((self.root / "src/new.txt").exists())

    def test_should_go_on_when_terminal_closes_and_hangup_is_ignored(self):
        code, _ = self.hang_up("agent", "--once", hangup="SIG_IGN")
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])

    def test_should_end_task_as_usual_when_reader_of_output_is_gone(self):
        self.format_index()
        start = self.git("rev-parse", "HEAD").strip()
        for gate_result, expected, status in (("green", 0, "done"), ("red", 1, "blocked")):
            with self.subTest(gate_result):
                self.git("reset", "-q", "--hard", start)
                process, scratch = self.start_run(
                    "agent", gate_result=gate_result, stdout=subprocess.PIPE, stderr=subprocess.STDOUT
                )
                process.stdout.close()
                process.send_signal(signal.SIGINT)
                (scratch / "go").touch()
                self.assertEqual(process.wait(30), expected)
                self.assertEqual(self.statuses(), [status, "todo"])
        self.assertIn("- Step: gate: tests\n", self.report())

    def test_should_prepare_once_with_lock_before_first_agent_or_gate(self):
        events = []

        def prepare():
            with (self.root / ".git" / run.LOCK_NAME).open("a+", encoding="ascii") as file:
                self.assertFalse(run._try_lock(file), "prepare ran without the lock")
            events.append("prepare")

        def act(name):
            def action():
                events.append("agent")
                self.write(name, "new")

            return action

        def green():
            events.append("gate")
            return GREEN

        self.run_main([act("src/a.txt"), act("src/b.txt")], [green] * 2, [APPROVED] * 2, [], prepare=prepare)
        self.assertEqual(events, ["prepare", "agent", "gate", "agent", "gate"])

    def test_should_prepare_before_gate_of_resume_and_approval(self):
        events = []

        def green():
            events.append("gate")
            return GREEN

        def prepare():
            events.append("prepare")

        self.block()
        self.resume(gates=[green], reviews=[APPROVED], prepare=prepare)
        self.assertEqual(events, ["prepare", "gate"])

        events.clear()
        self.write("backlog/X-2.md", TASK.format(id="X-2").replace("- src/**", "- .claude/**"))
        self.commit()
        self.run_main([self.edit("backlog/proposal/a.md")], [GREEN], [APPROVED])
        self.run_main(gates=[green], arguments=["--approve", "X-2"], confirm=lambda _: True, prepare=prepare)
        self.assertEqual(events, ["prepare", "gate"])

    def test_should_not_prepare_when_dry_run_stop_or_refused_run(self):
        second = []

        def act():
            self.write("src/new.txt", "new")
            second.append(self.run_main(prepare=lambda: self.fail("a refused run prepared")))

        self.run_main(arguments=["--dry-run"], prepare=self.fail)
        with contextlib.redirect_stdout(io.StringIO()):
            run.main(["--stop"], root=self.root, prepare=self.fail)
        self.run_main([act], [GREEN], [APPROVED])
        self.assertEqual(second[0][0], 1)

    def test_should_run_task_when_shutdown_of_build_servers_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            dotnet = Path(directory) / "dotnet"
            dotnet.write_text(f"#!/bin/sh\ntouch '{directory}/called'\nexit 1\n", encoding="utf-8")
            dotnet.chmod(0o755)
            path = f"{directory}{os.pathsep}{os.environ['PATH']}"
            with mock.patch.dict(os.environ, {"PATH": path}):
                code, _ = self.run_main([self.edit()], [GREEN], [APPROVED], prepare=gate.stop_build_servers)
            self.assertTrue((Path(directory) / "called").exists())
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["done", "todo"])

    def test_should_ignore_shutdown_of_build_servers_that_cannot_run_or_hangs(self):
        for error in (OSError("missing"), subprocess.TimeoutExpired("dotnet", 60)):
            with self.subTest(error), mock.patch.object(gate.subprocess, "run", side_effect=error):
                gate.stop_build_servers()

    def test_should_leave_command_in_group_of_caller_only_when_gate_runs_by_hand(self):
        command = [sys.executable, "-c", "import os; print(os.getpgrp())"]
        own_group = f"{os.getpgrp()}\n"
        self.assertEqual(gate.run_command(command, self.root), (0, own_group))
        code, output = gate.run_in_own_session(command, self.root)
        self.assertEqual(code, 0)
        self.assertNotEqual(output, own_group)


if __name__ == "__main__":
    unittest.main()
