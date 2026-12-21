import sys
import tempfile
import time
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import agents


class RunProcessTests(unittest.TestCase):
    def run_python(self, code, prompt="", timeout=30):
        return agents.run_process([sys.executable, "-c", code], prompt, timeout=timeout)

    def test_should_pass_prompt_as_stdin_when_process_succeeds(self):
        result = self.run_python("import sys; print(sys.stdin.read().upper())", "prompt ñ")
        self.assertEqual(result, (True, "PROMPT Ñ"))

    def test_should_keep_last_lines_when_process_fails(self):
        result = self.run_python("import sys; [print(f'line {n}') for n in range(100)]; sys.exit(3)")
        self.assertFalse(result.completed)
        self.assertIn("exit code 3", result.output)
        self.assertIn("line 99", result.output)
        self.assertNotIn("line 50\n", result.output)

    def test_should_fail_when_program_is_missing(self):
        result = agents.run_process(["no-such-program"], "")
        self.assertFalse(result.completed)
        self.assertIn("Cannot run no-such-program", result.output)

    def test_should_stop_child_processes_when_timeout_is_exceeded(self):
        with tempfile.TemporaryDirectory() as directory:
            marker = Path(directory) / "marker"
            child = f"import time, pathlib; time.sleep(2); pathlib.Path({str(marker)!r}).touch()"
            code = (
                "import subprocess, sys, time; print('started', flush=True); "
                f"subprocess.Popen([sys.executable, '-c', {child!r}]); time.sleep(60)"
            )
            result = self.run_python(code, timeout=1)
            self.assertFalse(result.completed)
            self.assertIn("timeout of 1 seconds", result.output)
            self.assertIn("started", result.output)
            time.sleep(2)
            self.assertFalse(marker.exists())


class CommandTests(unittest.TestCase):
    def test_should_limit_permissions_when_building_command(self):
        command = agents.build_command("haiku")
        self.assertEqual(command[:4], ["claude", "-p", "--model", "haiku"])
        self.assertEqual(command[command.index("--permission-mode") + 1], "acceptEdits")
        self.assertFalse([item for item in command if "bypass" in item.lower() or "dangerously" in item])
        allowed = command[command.index("--allowedTools") + 1 : command.index("--disallowedTools")]
        self.assertNotIn("Bash", allowed)
        self.assertFalse([item for item in allowed if "commit" in item or "push" in item or item == "Bash(git *)"])
        denied = command[command.index("--disallowedTools") + 1 :]
        self.assertIn("Bash(git commit *)", denied)
        self.assertIn("Bash(git push *)", denied)

    def test_should_allow_only_reading_when_building_review_command(self):
        command = agents.build_review_command()
        self.assertEqual(command[command.index("--permission-mode") + 1], "dontAsk")
        self.assertEqual(command[command.index("--tools") + 1], "Read,Glob,Grep")
        self.assertEqual(command[command.index("--allowedTools") + 1 :], ["Read", "Glob", "Grep"])


class ParseReviewTests(unittest.TestCase):
    def test_should_read_review_when_answer_ends_with_json(self):
        answer = '{"approved": false, "reasons": ["use {} here"]}'
        for output in (answer, f"```json\n{answer}\n```", f"The set {{a}} is wrong.\n\n{answer}\n"):
            with self.subTest(output):
                self.assertEqual(agents.parse_review(output), (False, ["use {} here"], []))

    def test_should_read_notes_when_answer_has_them(self):
        answer = '{"approved": true, "reasons": [], "notes": ["docs are stale"]}'
        self.assertEqual(agents.parse_review(answer), (True, [], ["docs are stale"]))

    def test_should_return_none_when_answer_is_not_a_review(self):
        outputs = (
            "",
            "approved",
            '{"approved": true, "reasons": [}',
            '{"approved": true}',
            '{"approved": "true", "reasons": []}',
            '{"approved": true, "reasons": "none"}',
            '{"approved": true, "reasons": [1]}',
            '{"approved": true, "reasons": [], "notes": "none"}',
            '{"approved": true, "reasons": [], "notes": [1]}',
            '[{"approved": true, "reasons": []}]',
            '{"review": {"approved": true, "reasons": []}}',
            '{"approved": true, "reasons": []} but the tests are missing',
        )
        for output in outputs:
            with self.subTest(output):
                self.assertIsNone(agents.parse_review(output))


class ParseFollowupsTests(unittest.TestCase):
    def block(self, content):
        return f"```followups\n{content}\n```"

    def test_should_read_last_block_when_answer_has_several(self):
        entry = '[{"type": "defect", "text": "use ``` here", "path": "a.py"}, {"type": "process", "text": "denied"}]'
        answer = f"Done.\n\n{self.block('[]')}\n\n{self.block(entry)}\n"
        self.assertEqual(
            agents.parse_followups(answer),
            [
                {"type": "defect", "text": "use ``` here", "path": "a.py"},
                {"type": "process", "text": "denied", "path": ""},
            ],
        )

    def test_should_return_nothing_when_list_is_empty(self):
        self.assertEqual(agents.parse_followups(f"Done.\n{self.block('[]')}"), [])

    def test_should_keep_end_of_answer_when_block_is_missing_or_invalid(self):
        lines = "\n".join(f"line {number}" for number in range(100))
        blocks = ("", "[", "{}", '["text"]', '[{"type": "other", "text": "a"}]', '[{"type": "defect"}]')
        for content in blocks:
            answer = f"{lines}\n{self.block(content)}" if content else lines
            with self.subTest(content):
                [entry] = agents.parse_followups(answer)
                self.assertEqual((entry["type"], entry["path"]), ("unparsed", ""))
                self.assertEqual(entry["text"], "\n".join(answer.splitlines()[-40:]))


if __name__ == "__main__":
    unittest.main()
