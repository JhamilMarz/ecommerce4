import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

import efficiency

NO_TIME = ["-"] * 5


def timed(task, role, start, end, **values):
    """A line that ran from `start` to `end`, as minutes after 10:00."""
    started_at, ended_at = (f"2026-01-01T{10 + at // 60:02}:{at % 60:02}:00Z" for at in (start, end))
    return {**line(task, role, **values), "started_at": started_at, "ended_at": ended_at}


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
        self.assertEqual(self.row(output, "E01"), ["E01", "2", "2.00", "12%", "1", "1", "2", *NO_TIME])
        self.assertEqual(self.row(output, "C"), ["C", "1", "2.00", "0%", "1", "0", "0", *NO_TIME])

    def test_should_measure_time_of_each_group(self):
        self.write(
            [
                timed("E01-T001", "implementer", 0, 30),
                timed("E01-T001", "gate", 30, 40, cost=0, outcome="tests"),
                timed("E01-T001", "reviewer", 40, 60, outcome="approved"),
                timed("E01-T002", "implementer", 90, 110),
                timed("E01-T002", "gate", 110, 120, cost=0),
                # Not done: its time counts, but not for the median.
                timed("E01-T003", "implementer", 160, 180),
                {"task": "E01-T003", "role": "orchestrator", "outcome": "blocked"},
            ],
            done=("E01-T001", "E01-T002"),
            todo=("E01-T003",),
        )
        _, output, _ = self.run_main()
        row = self.row(output, "E01")
        self.assertEqual(row[-5:], ["3.0", "1.5", "0.3", "18%", "45"])
        # The gate lines are no cost, rework or run of their own.
        self.assertEqual(row[1:7], ["2", "2.00", "0%", "2", "1", "0"])
        self.assertNotIn("tests:", output)
        self.assertNotIn("Time: skipped", output)

    def test_should_skip_and_count_lines_without_times(self):
        self.write(
            [
                line("E01-T001"),
                timed("E01-T001", "reviewer", 0, 30, outcome="approved"),
                timed("E01-T002", "implementer", 30, 90),
                {**line("E01-T002", "reviewer"), "started_at": "broken", "ended_at": None},
                {"task": "E01-T002", "role": "orchestrator", "outcome": "blocked"},
            ],
            done=("E01-T001", "E01-T002"),
        )
        _, output, _ = self.run_main()
        # Neither task has all its times, so there is no median.
        self.assertEqual(self.row(output, "E01")[-5:], ["1.5", "1.5", "0.0", "0%", "-"])
        self.assertIn("Time: skipped 2 lines", output)
        self.assertIn("Time: skipped 2 lines", efficiency.summary(self.directory, {"E01"}))

    def test_should_count_only_later_runs_of_security_reviewer_as_rework(self):
        first = [line("E01-T001", cost=2.0), line("E01-T001", "reviewer", 1.0, "approved")]
        self.write([*first, line("E01-T001", "security-reviewer", 1.0, "approved")])
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "1", "4.00", "0%", "1", "0", "0", *NO_TIME])

        rejected = line("E01-T001", "security-reviewer", 1.0, "rejected")
        self.write([*first, rejected, line("E01-T001", "security-reviewer", 1.0, "approved")])
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "1", "5.00", "20%", "1", "0", "0", *NO_TIME])
        self.assertIn("rejected: 1 runs, 1.00 USD", output)

    def test_should_show_dash_when_outcomes_are_missing(self):
        self.write([line("E01-T001", outcome=None), line("E01-T001", "reviewer", 1.0, "approved")])
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "1", "2.00", "0%", "1", "-", "-", *NO_TIME])
        self.assertIn("not counted: 1 runs without outcome", output)

    def test_should_show_dash_when_no_task_is_done(self):
        self.write([line("E01-T001", cost=0)], done=(), todo=("E01-T001",))
        _, output, _ = self.run_main()
        self.assertEqual(self.row(output, "E01"), ["E01", "0", "-", "-", "0", "0", "0", *NO_TIME])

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

    def commit_line(self, task, changed_lines):
        return {"task": task, "role": "commit", "files": 1, "changed_lines": changed_lines}

    def test_should_measure_each_size_bucket(self):
        sizes = {"E01-T001": 99, "E01-T002": 100, "E01-T003": 299, "E01-T004": 300, "E01-T005": 599, "C-001": 600}
        lines = [timed(task, "implementer", 0, 10) for task in sizes]
        lines += [timed("E01-T002", "implementer", 10, 40, cost=3.0), timed("E01-T002", "gate", 40, 90, cost=0)]
        lines += [self.commit_line(task, size) for task, size in sizes.items()]
        self.write(lines, done=tuple(sizes))
        code, output, _ = self.run_main("--sizes")
        self.assertEqual(code, 0)
        self.assertEqual(self.row(output, "<100"), ["<100", "1", "0%", "10"])
        # Rework 3 of 5 USD; the median of 40 and 10 agent minutes, without the gate.
        self.assertEqual(self.row(output, "100-299"), ["100-299", "2", "60%", "25"])
        self.assertEqual(self.row(output, "300-599"), ["300-599", "2", "0%", "10"])
        self.assertEqual(self.row(output, "600+"), ["600+", "1", "0%", "10"])
        self.assertTrue(output.endswith("(all groups):\n  C-001: 600 lines\n  E01-T001: 99 lines\n"))

    def test_should_list_only_done_tasks_of_group_out_of_range(self):
        tasks = ("E01-T001", "E01-T002", "C-001")
        lines = [line(task) for task in tasks] + [self.commit_line(task, 5) for task in tasks]
        self.write(lines, done=("E01-T001", "C-001"), todo=("E01-T002",))
        _, output, _ = self.run_main("--sizes", "--group", "E01")
        # The table has all groups.
        self.assertEqual(self.row(output, "<100"), ["<100", "3", "0%", "-"])
        self.assertTrue(output.endswith("(E01):\n  E01-T001: 5 lines\n"))

    def test_should_leave_commit_lines_out_of_report(self):
        lines = [timed("E01-T001", "implementer", 0, 30)]
        self.write(lines)
        _, expected, _ = self.run_main()
        self.write([*lines, self.commit_line("E01-T001", 5)])
        _, output, _ = self.run_main()
        self.assertEqual(output, expected)

    def test_should_fail_when_commit_line_has_no_size(self):
        self.write([{"task": "E01-T001", "role": "commit"}])
        code, _, errors = self.run_main("--sizes")
        self.assertEqual(code, 1)
        self.assertIn("line 1 is not a valid metrics line", errors)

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
