import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

import efficiency


def line(task, role="implementer", cost=1.0, outcome="passed"):
    result = {"task": task, "role": role, "total_cost_usd": cost}
    return result if outcome is None else {**result, "outcome": outcome}


class EfficiencyTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = Path(directory.name)

    def write(self, lines, done=("E01-T001",), todo=()):
        entries = [{"id": i, "file": f"{i}.md", "status": "done", "depends_on": []} for i in done]
        entries += [{"id": i, "file": f"{i}.md", "status": "todo", "depends_on": []} for i in todo]
        (self.directory / "index.json").write_text(json.dumps({"tasks": entries}), encoding="utf-8")
        text = "".join(item if isinstance(item, str) else json.dumps(item) + "\n" for item in lines)
        (self.directory / "metrics.jsonl").write_text(text, encoding="utf-8")

    def run_main(self, *arguments):
        output, errors = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(errors):
            code = efficiency.main([*arguments, "--backlog", str(self.directory)])
        return code, output.getvalue(), errors.getvalue()

    def row(self, output, group):
        return next(text.split() for text in output.splitlines() if text.split()[:1] == [group])

    def test_should_measure_each_group(self):
        self.write(
            [
                line("E01-T001", cost=1.0, outcome="gate: tests"),
                line("E01-T001", cost=0.5),
                line("E01-T001", "reviewer", 0.5, "approved"),
                line("E01-T002"),
                line("E01-T002", "reviewer", 0.5, "approved"),
                # Not done: its cost counts, the task does not.
                line("E01-T003", cost=0.5, outcome="limit"),
                line("E01-T003", cost=0.0, outcome="interrupted"),
                {"task": "E01-T003", "role": "orchestrator", "outcome": "blocked", "step": "review"},
                line("C-001", cost=2.0),
            ],
            done=("E01-T001", "E01-T002", "C-001"),
            todo=("E01-T003",),
        )
        code, output, _ = self.run_main()
        self.assertEqual(code, 0)
        self.assertIn("not the plan quota", output)
        self.assertEqual(self.row(output, "E01"), ["E01", "2", "2.00", "12%", "1", "1", "2"])
        self.assertEqual(self.row(output, "C"), ["C", "1", "2.00", "0%", "1", "0", "0"])

    def test_should_count_only_later_runs_of_security_reviewer_as_rework(self):
        first = [line("E01-T001", cost=2.0), line("E01-T001", "reviewer", 1.0, "approved")]
        self.write([*first, line("E01-T001", "security-reviewer", 1.0, "approved")])
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "1", "4.00", "0%", "1", "0", "0"])

        rejected = line("E01-T001", "security-reviewer", 1.0, "rejected")
        self.write([*first, rejected, line("E01-T001", "security-reviewer", 1.0, "approved")])
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "1", "5.00", "20%", "1", "0", "0"])
        self.assertIn("rejected: 1 runs, 1.00 USD", output)

    def test_should_show_dash_when_outcomes_are_missing(self):
        self.write([line("E01-T001", outcome=None), line("E01-T001", "reviewer", 1.0, "approved")])
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "1", "2.00", "0%", "1", "-", "-"])
        self.assertIn("not counted: 1 runs without outcome", output)

    def test_should_show_dash_when_no_task_is_done(self):
        self.write([line("E01-T001", cost=0)], done=(), todo=("E01-T001",))
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "0", "-", "-", "0", "0", "0"])

    def test_should_list_failed_runs_by_cost(self):
        self.write(
            [
                line("E01-T001", cost=0.25, outcome="limit"),
                line("E01-T001", cost=0.25, outcome="limit"),
                line("E01-T001", cost=2.0, outcome="gate: tests"),
                line("E01-T001", "reviewer", 1.0, "rejected"),
                line("E01-T001"),
            ]
        )
        _, output, _ = self.run_main()
        failed = output[output.index("Failed runs per outcome:") :].splitlines()[1:]
        self.assertEqual(
            failed,
            ["  gate: tests: 1 runs, 2.00 USD", "  rejected: 1 runs, 1.00 USD", "  limit: 2 runs, 0.50 USD"],
        )

    def test_should_print_one_group(self):
        self.write([line("E01-T001"), line("C-001", outcome="limit")])
        code, output, _ = self.run_main("--group", "E01")
        self.assertEqual(code, 0)
        self.assertEqual(self.row(output, "E01")[0], "E01")
        self.assertNotIn("limit:", output)
        self.assertFalse(any(text.startswith("C ") for text in output.splitlines()))

    def test_should_fail_when_group_is_unknown(self):
        self.write([line("E01-T001")])
        code, _, errors = self.run_main("--group", "E09")
        self.assertEqual(code, 1)
        self.assertIn("unknown group 'E09'", errors)

    def test_should_fail_when_file_is_missing(self):
        code, _, errors = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("missing file metrics.jsonl", errors)

    def test_should_return_empty_summary_without_reading_when_there_are_no_groups(self):
        self.assertEqual(efficiency.summary(self.directory, set()), "")

    def test_should_fail_when_line_is_invalid(self):
        for invalid in ("not json\n", "[]\n", '{"task": "E01-T001"}\n'):
            with self.subTest(invalid):
                self.write([line("E01-T001"), invalid])
                code, _, errors = self.run_main()
                self.assertEqual(code, 1)
                self.assertIn("line 2 is not a valid metrics line", errors)


if __name__ == "__main__":
    unittest.main()
