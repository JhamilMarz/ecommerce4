import contextlib
import io
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import run
from agents import AgentResult
from gate import GateResult

TASK = """---
id: {id}
title: Title of {id}
epic: X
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


class RunTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.prompts = []
        self.gate_runs = 0
        self.write("src/old.txt", "old")
        self.write("other.txt", "other")
        for task_id in ("X-1", "X-2"):
            self.write(f"backlog/{task_id}.md", TASK.format(id=task_id))
        tasks = [{"id": i, "file": f"{i}.md", "status": "todo", "depends_on": []} for i in ("X-1", "X-2")]
        self.write("backlog/index.json", json.dumps({"tasks": tasks}))
        self.git("init", "-q")
        self.commit()

    def write(self, name, text):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def git(self, *arguments):
        subprocess.run(["git", *arguments], cwd=self.root, check=True, capture_output=True)

    def commit(self):
        self.git("add", "-A")
        identity = ("-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false")
        self.git(*identity, "commit", "-q", "-m", "commit")

    def run_main(self, actions=(), gates=(), arguments=()):
        """Run with a fake agent that performs one action per attempt and a fake gate."""
        actions, gates = iter(actions), iter(gates)

        def agent(_, prompt):
            self.prompts.append(prompt)
            return next(actions)() or AgentResult(True, "agent result")

        def run_gate():
            self.gate_runs += 1
            return next(gates)

        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            code = run.main(list(arguments), agent, run_gate, self.root)
        return code, output.getvalue()

    def edit(self, name="src/new.txt"):
        return lambda: self.write(name, "new")

    def statuses(self):
        index = json.loads((self.root / "backlog/index.json").read_text(encoding="utf-8"))
        return [entry["status"] for entry in index["tasks"]]

    def report(self):
        return (self.root / "backlog/X-1.failure.md").read_text(encoding="utf-8")

    def assert_blocked(self, step, attempts):
        self.assertEqual(self.statuses(), ["blocked", "todo"])
        self.assertEqual(len(self.prompts), attempts)
        self.assertIn(f"- Step: {step}\n- Attempts: {attempts}\n", self.report())

    def test_should_leave_task_doing_when_gate_passes(self):
        code, output = self.run_main([self.edit()], [GREEN], ["--once"])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["doing", "todo"])
        self.assertIn("gate is green", output)
        self.assertIn("Title of X-1", self.prompts[0])
        self.assertIn("Rules:", self.prompts[0])
        self.assertNotIn("name: implementer", self.prompts[0])
        self.assertFalse((self.root / "backlog/X-1.failure.md").exists())

    def test_should_send_gate_output_when_retrying(self):
        code, _ = self.run_main([self.edit(), self.edit()], [RED, GREEN])
        self.assertEqual(code, 0)
        self.assertNotIn("previous attempt failed", self.prompts[0].partition("# Task")[2])
        self.assertIn("# The previous attempt failed\n\nStep: gate: tests", self.prompts[1])
        self.assertIn("Failed T.Should_Work", self.prompts[1])

    def test_should_block_task_when_retries_are_exhausted(self):
        code, _ = self.run_main([self.edit()] * 3, [RED] * 3)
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

        code, _ = self.run_main([tracked, self.edit("folder/untracked.txt"), undo], [GREEN])
        self.assertEqual(code, 0)
        self.assertEqual(self.gate_runs, 1)
        self.assertIn("\nmoved.txt\nother.txt\n", self.prompts[1])
        self.assertNotIn("src/old.txt", self.prompts[1])
        self.assertIn("\nfolder/untracked.txt\n", self.prompts[2])

    def test_should_block_task_when_every_attempt_violates_paths(self):
        code, _ = self.run_main([self.edit("other.txt")] * 3)
        self.assertEqual(code, 1)
        self.assertEqual(self.gate_runs, 0)
        self.assert_blocked("allowed paths", 3)

    def test_should_restore_index_when_agent_changes_it(self):
        delete = (self.root / "backlog/index.json").unlink
        code, _ = self.run_main([self.edit("backlog/index.json"), delete, self.edit()], [GREEN])
        self.assertEqual(code, 0)
        self.assertEqual(self.statuses(), ["doing", "todo"])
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


if __name__ == "__main__":
    unittest.main()
