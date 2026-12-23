import json
import sys
import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import agents
from backlog import Task


class RunProcessTests(unittest.TestCase):
    def run_python(self, code, prompt="", timeout=30):
        return agents.run_process([sys.executable, "-c", code], prompt, timeout=timeout)

    def test_should_pass_prompt_as_stdin_when_process_succeeds(self):
        result = self.run_python("import sys; print(sys.stdin.read().upper())", "prompt ñ")
        self.assertEqual(result, (True, "PROMPT Ñ"))

    def test_should_set_agent_variables_when_environment_has_other_values(self):
        expected = {
            "CLAUDE_CODE_PROMPT_CACHE_TTL": "5m",
            "CLAUDE_CODE_DISABLE_BUNDLED_SKILLS": "1",
            "CLAUDE_CODE_DISABLE_GIT_INSTRUCTIONS": "1",
        }
        code = f"import json, os; print(json.dumps({{name: os.environ.get(name) for name in {list(expected)}}}))"
        with mock.patch.dict("os.environ", {name: "other" for name in expected}):
            result = self.run_python(code)
        self.assertEqual(json.loads(result.output), expected)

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


def answer(**fields):
    data = {"type": "result", "is_error": False, "result": "done", "num_turns": 4, "duration_ms": 1200}
    data |= {"total_cost_usd": 0.5, "usage": {"input_tokens": 1, "output_tokens": 2, "cache_read_input_tokens": 3}}
    return json.dumps(data | fields)


class ParseOutputTests(unittest.TestCase):
    def test_should_use_result_field_and_read_metrics_when_answer_is_json(self):
        result = agents.parse_output(None, answer())
        self.assertTrue(result.completed)
        self.assertEqual(result.output, "done")
        self.assertEqual(result.metrics["num_turns"], 4)
        self.assertEqual(result.metrics["total_cost_usd"], 0.5)
        self.assertEqual(result.metrics["cache_read_input_tokens"], 3)
        self.assertEqual(result.metrics["cache_creation_input_tokens"], 0)
        self.assertEqual(result.metrics["permission_denials"], 0)
        self.assertFalse(result.limit)
        self.assertEqual(result.metrics["cache_creation_1h_input_tokens"], 0)

    def test_should_read_one_hour_cache_tokens_when_answer_has_them(self):
        usage = {"cache_creation": {"ephemeral_1h_input_tokens": 7}}
        result = agents.parse_output(None, answer(usage=usage))
        self.assertEqual(result.metrics["cache_creation_1h_input_tokens"], 7)

    def test_should_fail_with_last_lines_when_output_is_not_json(self):
        text = "\n".join(f"line {n}" for n in range(100))
        result = agents.parse_output(None, text)
        self.assertFalse(result.completed)
        self.assertIsNone(result.metrics)
        self.assertIn("did not answer with valid JSON", result.output)
        self.assertIn("line 99", result.output)
        self.assertNotIn("line 50\n", result.output)

    def test_should_keep_process_problem_when_output_is_not_json(self):
        result = agents.parse_output("The agent exceeded its timeout of 5 seconds", "partial")
        self.assertFalse(result.completed)
        self.assertEqual(result.output, "The agent exceeded its timeout of 5 seconds\npartial")

    def test_should_fail_when_answer_is_error(self):
        result = agents.parse_output(None, answer(is_error=True, result="max turns"))
        self.assertFalse(result.completed)
        self.assertFalse(result.limit)
        self.assertIn("max turns", result.output)
        self.assertTrue(result.metrics["is_error"])

    def test_should_fail_when_exit_code_is_not_zero_but_answer_is_json(self):
        result = agents.parse_output("The agent process failed with exit code 1", answer())
        self.assertFalse(result.completed)
        self.assertEqual(result.metrics["num_turns"], 4)

    def test_should_detect_usage_limit_by_message_or_status(self):
        message = "You've hit your session limit · resets 3pm"
        for fields in ({"result": message}, {"result": "x", "api_error_status": 429}):
            result = agents.parse_output("exit code 1", answer(is_error=True, **fields))
            self.assertTrue(result.limit)
            self.assertFalse(result.completed)
        self.assertEqual(agents.parse_output(None, answer(is_error=True, result=message)).output, message)

    def test_should_not_detect_usage_limit_when_answer_is_not_an_error(self):
        self.assertFalse(agents.parse_output(None, answer(result="hit your limit")).limit)

    def test_should_return_distinct_denials_with_tool_and_target(self):
        denials = [
            {"tool_name": "Bash", "tool_input": {"command": "curl x"}},
            {"tool_name": "Bash", "tool_input": {"command": "curl x"}},
            {"tool_name": "Write", "tool_input": {"file_path": ".claude/a.md", "content": "c"}},
        ]
        result = agents.parse_output(None, answer(permission_denials=denials))
        self.assertEqual(result.metrics["permission_denials"], 3)
        self.assertEqual(
            result.denials,
            ({"tool": "Bash", "target": "curl x"}, {"tool": "Write", "target": ".claude/a.md"}),
        )


def option(command, name):
    return command[command.index(name) + 1]


def task(model="sonnet", effort=None, triage=False):
    return Task("X-1", "Title", model, "feat(x)", [], [], "true", Path("X-1.md"), triage, effort)


class EffortTests(unittest.TestCase):
    def test_should_use_default_of_model_when_task_has_no_effort(self):
        for model, effort in (("opus", "high"), ("sonnet", "medium"), ("haiku", "medium")):
            with self.subTest(model):
                self.assertEqual(agents.implementer_effort(task(model)), effort)

    def test_should_use_high_when_task_is_triage(self):
        for model in ("opus", "sonnet", "haiku"):
            with self.subTest(model):
                self.assertEqual(agents.implementer_effort(task(model, triage=True)), "high")

    def test_should_prefer_effort_of_task_over_defaults(self):
        self.assertEqual(agents.implementer_effort(task("opus", "low")), "low")
        self.assertEqual(agents.implementer_effort(task("sonnet", "low", triage=True)), "low")

    def test_should_raise_one_level_per_retry_up_to_cap(self):
        cases = (
            (task("sonnet"), ["medium", "high", "high"]),
            (task("haiku", "low"), ["low", "medium", "high"]),
            (task("opus"), ["high", "xhigh", "xhigh"]),
            (task("sonnet", "xhigh"), ["xhigh", "xhigh", "xhigh"]),
        )
        for case, expected in cases:
            with self.subTest(model=case.model, effort=case.effort):
                self.assertEqual([agents.implementer_effort(case, retry) for retry in range(3)], expected)


class ImplementerTaskTests(unittest.TestCase):
    def runs(self, case, resumed=False):
        tasks = [agents.implementer_task(case, runs, resumed) for runs in range(3)]
        return [(item.model, item.effort) for item in tasks]

    def test_should_change_haiku_to_sonnet_after_first_run(self):
        cases = (
            (task("haiku"), "medium", ["medium", "high"]),
            (task("haiku", "low"), "low", ["medium", "high"]),
            (task("haiku", "high"), "high", ["high", "high"]),
            (task("haiku", "xhigh"), "xhigh", ["xhigh", "xhigh"]),
            (task("haiku", triage=True), "high", ["high", "high"]),
        )
        for case, first, later in cases:
            with self.subTest(effort=case.effort, triage=case.triage):
                expected = [("haiku", first), *(("sonnet", effort) for effort in later)]
                self.assertEqual(self.runs(case), expected)

    def test_should_use_sonnet_from_first_run_when_haiku_task_is_resumed(self):
        expected = [("sonnet", "medium"), ("sonnet", "high"), ("sonnet", "high")]
        self.assertEqual(self.runs(task("haiku"), resumed=True), expected)

    def test_should_keep_model_and_effort_steps_when_task_is_not_haiku(self):
        for model, efforts in (("sonnet", ["medium", "high", "high"]), ("opus", ["high", "xhigh", "xhigh"])):
            for resumed in (False, True):
                with self.subTest(model, resumed=resumed):
                    self.assertEqual(self.runs(task(model), resumed), [(model, effort) for effort in efforts])


class BuildPromptTests(unittest.TestCase):
    def build(self, failure=None, answer=""):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "X-1.md"
            path.write_text("task text", encoding="utf-8")
            prompt = agents.build_prompt(Task("X-1", "Title", "sonnet", "feat(x)", [], [], "true", path), failure, answer)
        return prompt.partition("task text")[2]

    def test_should_add_report_after_failure_when_retrying(self):
        answer = 'Cause found.\n\n```followups\n[{"type": "defect", "text": "x"}]\n```\n'
        expected = "\n\n# The previous attempt failed\n\ngate\n\n# Report of the previous attempt\n\nCause found.\n"
        self.assertEqual(self.build("gate", answer), expected)

    def test_should_keep_last_40_lines_of_report(self):
        answer = "\n".join(f"line {number}" for number in range(100)) + "\n```followups\n[]\n```"
        report = self.build("gate", answer).partition("# Report of the previous attempt\n\n")[2]
        self.assertEqual(report, "".join(f"line {number}\n" for number in range(60, 100)))

    def test_should_add_no_report_when_there_is_no_failure_or_text(self):
        self.assertEqual(self.build(None, "answer"), "\n")
        self.assertNotIn("# Report", self.build("gate", "```followups\n[]\n```"))


class RulesProblemsTests(unittest.TestCase):
    def problems(self, content):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "rules.md"
            if content is not None:
                path.write_bytes(content)
            names = ("IMPLEMENTER_RULES", "REVIEWER_RULES", "SECURITY_REVIEWER_RULES")
            with mock.patch.multiple(agents, **dict.fromkeys(names, path)):
                return agents.rules_problems()

    def test_should_return_nothing_when_files_have_rules(self):
        self.assertEqual(self.problems(b"---\nname: x\n---\nRules."), [])

    def test_should_name_each_file_that_cannot_be_used(self):
        cases = (
            (None, "the file is missing"),
            (b"---\nname: x\n---\n", "the file has no rules"),
            (b"---\nname: x\n", "the front matter has no end"),
            (b"\xff", "cannot read the file"),
        )
        for content, problem in cases:
            with self.subTest(problem):
                problems = self.problems(content)
                self.assertEqual(len(problems), 3)
                self.assertIn(f"rules.md: {problem}", problems[0])


class CommandTests(unittest.TestCase):
    def test_should_ask_for_json_output_when_building_commands(self):
        self.assertEqual(option(agents.build_command("sonnet", "high"), "--output-format"), "json")
        self.assertEqual(option(agents.build_review_command(), "--output-format"), "json")

    def test_should_pass_pinned_model_id_when_given_alias(self):
        for alias, model in (("opus", "claude-opus-5-6"), ("sonnet", "claude-sonnet-5-6"), ("haiku", "claude-haiku-5-5")):
            with self.subTest(alias):
                self.assertEqual(option(agents.build_command(alias, "low"), "--model"), model)
        self.assertEqual(option(agents.build_review_command(), "--model"), "claude-sonnet-5-6")

    def test_should_pass_effort_and_limits_when_building_commands(self):
        cases = (
            (agents.build_command("sonnet", "medium"), "medium", "80", "4"),
            (agents.build_review_command(), "high", "25", "1"),
        )
        for command, effort, turns, budget in cases:
            with self.subTest(effort):
                self.assertEqual(option(command, "--effort"), effort)
                self.assertEqual(option(command, "--max-turns"), turns)
                self.assertEqual(option(command, "--max-budget-usd"), budget)

    def test_should_pass_effort_of_task_when_running_implementer(self):
        with mock.patch("agents._execute", return_value=(None, answer())) as execute:
            result = agents.run_implementer(task(effort="low"), "prompt")
        self.assertEqual(option(execute.call_args.args[0], "--effort"), "low")
        self.assertEqual(result.output, "done")

    def test_should_limit_permissions_when_building_command(self):
        command = agents.build_command("haiku", "medium")
        self.assertEqual(command[:4], ["claude", "-p", "--model", "claude-haiku-5-5"])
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

    def test_should_read_blocker(self):
        entry = {"type": "blocker", "text": "cause and fix", "path": "a.py"}
        self.assertEqual(agents.parse_followups(self.block(json.dumps([entry]))), [entry])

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
