import contextlib
import io
import itertools
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import cpu_limit
import gate

BUILD_ERRORS = """\
{root}/src/Host/Program.cs(6,31): error CS0029: Cannot implicitly convert type 'string' to 'int' [{root}/src/Host/Host.csproj]
{root}/src/Host/Program.cs(6,9): error RS0030: The symbol 'DateTime.Now' is banned [{root}/src/Host/Host.csproj]
"""
BUILD_OUTPUT = f"""\
  Determining projects to restore...
  All projects are up-to-date for restore.
  Platform.SharedKernel -> {{root}}/src/bin/Debug/net10.0/Platform.SharedKernel.dll
{BUILD_ERRORS}
Build FAILED.

{BUILD_ERRORS}    0 Warning(s)
    2 Error(s)

Time Elapsed 00:00:02.54
"""

FORMAT_OUTPUT = """\
{root}/tests/A.cs(6,12): error WHITESPACE: Fix whitespace formatting. Delete 1 characters. [{root}/tests/T.csproj]
"""

TEST_OUTPUT = """\
Test run for {root}/tests/bin/T.dll (.NETCoreApp,Version=v10.0)
A total of 1 test files matched the specified pattern.
[xUnit.net 00:00:01.25]     T.FailTests.Should_Equal [FAIL]
[xUnit.net 00:00:01.28]     T.FailTests.Should_Throw(value: "a b") [FAIL]
  Failed T.FailTests.Should_Equal [23 ms]
  Error Message:
   Assert.Equal() Failure: Strings differ
Expected: "expected text"
Actual:   "actual text"
  Stack Trace:
     at T.FailTests.Should_Equal() in {root}/tests/FailTests.cs:line 6
   at System.Reflection.MethodBaseInvoker.InvokeWithNoArgs(Object obj, BindingFlags invokeAttr)
  Failed T.FailTests.Should_Throw(value: "a b") [1 ms]
  Error Message:
   System.InvalidOperationException : boom

second line
  Stack Trace:
     at T.FailTests.Should_Throw(String value) in {root}/tests/FailTests.cs:line 10
     at T.FailTests.Caller() in {root}/tests/FailTests.cs:line 20
  Standard Output Messages:
 some output

Failed!  - Failed:     2, Passed:     1, Skipped:     0, Total:     3, Duration: 233 ms - T.dll (net10.0)
"""

CRASH_OUTPUT = """\
Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 460 ms - A.dll (net10.0)
[xUnit.net 00:01:02.23]     [FATAL ERROR] Xunit.Sdk.TestPipelineException
No test is available in {root}/tests/bin/T.dll. Make sure that test discoverer & executors are registered.
"""

UNITTEST_OUTPUT = f"""\
.F.
{"=" * 70}
FAIL: test_x (test_a.A.test_x)
{"-" * 70}
Traceback (most recent call last):
  File "{{root}}/orchestrator/tests/test_a.py", line 5, in test_x
AssertionError: 1 != 2

{"-" * 70}
Ran 3 tests in 0.001s

FAILED (failures=1)
"""

STEP_NAMES = ["context", "build", "packages", "format", "tests", "coverage", "orchestrator tests"]


class FakeRunner:
    """Answers with the configured failure; a successful test run writes a coverage report."""

    def __init__(self, failures: dict[str, str] | None = None, hits: int = 1):
        self.failures = failures or {}
        self.hits = hits
        self.commands: list[list[str]] = []
        self.rerun: tuple[int, str] | None = None  # The answer of the second `dotnet test`.

    @property
    def executed(self) -> list[str]:
        return [command[1] for command in self.commands]

    def __call__(self, command: list[str], directory: Path) -> tuple[int, str]:
        self.commands.append(command)
        name = command[1]
        if name == "test" and self.rerun and self.executed.count("test") > 1:
            return self.rerun
        if name in self.failures:
            return 1, self.failures[name].replace("{root}", str(directory))
        if name == "test":
            report = Path(command[command.index("--results-directory") + 1], "run", "coverage.cobertura.xml")
            report.parent.mkdir(parents=True)
            report.write_text(
                f'<coverage><class filename="{directory}/src/A.cs">'
                f'<line number="1" hits="{self.hits}" /></class></coverage>',
                encoding="utf-8",
            )
        # An empty `git status`: no package file changed, so the gate does not scan.
        return 0, "" if name == "status" else "noise"


class GateTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()
        (self.root / gate.SOLUTION).write_text("<Solution />", encoding="utf-8")
        environment = mock.patch.dict(os.environ)
        environment.start()
        self.addCleanup(environment.stop)
        os.environ.pop("CI", None)

    def run_gate(self, runner: FakeRunner) -> gate.GateResult:
        self.passed_steps: list[str] = []
        return gate.run_gate(runner, self.root, self.passed_steps.append)

    def test_should_run_every_step_in_order_when_all_pass(self):
        runner = FakeRunner()
        result = self.run_gate(runner)
        self.assertEqual(gate.GateResult(True, None, ""), result)
        self.assertEqual(STEP_NAMES, self.passed_steps)
        self.assertEqual(["build", "status", "format", "test", "-m"], runner.executed)

    def test_should_time_only_the_steps_that_ran(self):
        steps: list[tuple[str, int]] = []
        ticks = itertools.count()
        gate.run_gate(
            FakeRunner({"build": BUILD_OUTPUT}),
            self.root,
            on_timed=lambda step, milliseconds: steps.append((step, milliseconds)),
            timer=lambda: next(ticks) / 4,
        )
        self.assertEqual([("context", 250), ("build", 250)], steps)

    def test_should_fail_after_build_when_packages_check_fails(self):
        (self.root / gate.SOLUTION).unlink()
        runner = FakeRunner()
        result = self.run_gate(runner)
        self.assertEqual((False, "packages"), (result.passed, result.step))
        self.assertEqual(["build", "status"], runner.executed)

    def test_should_print_one_line_when_vulnerability_check_did_not_run(self):
        runner = FakeRunner()

        def run(command: list[str], directory: Path) -> tuple[int, str]:
            if command[1] == "status":
                return 0, " M Directory.Packages.props"
            if command[1] == "list":
                return 1, "no network\nmore"
            return runner(command, directory)

        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            result = gate.run_gate(run, self.root)
        self.assertTrue(result.passed)
        self.assertEqual(
            ["packages: the vulnerability check did not run: `dotnet list package` exited with 1: no network"],
            output.getvalue().splitlines(),
        )

    def test_should_stop_at_first_failure_when_a_command_fails(self):
        cases = {
            "build": ("build", ["build"]),
            "format": ("format", ["build", "status", "format"]),
            "test": ("tests", ["build", "status", "format", "test"]),
            "-m": ("orchestrator tests", ["build", "status", "format", "test", "-m"]),
        }
        for command, (step, executed) in cases.items():
            with self.subTest(step):
                runner = FakeRunner({command: "unrecognized failure"})
                result = self.run_gate(runner)
                self.assertEqual(gate.GateResult(False, step, "unrecognized failure"), result)
                self.assertEqual(executed, runner.executed)
                self.assertEqual(STEP_NAMES[: STEP_NAMES.index(step)], self.passed_steps)

    def test_should_fail_before_build_when_context_check_fails(self):
        (self.root / "CLAUDE.md").write_text("line\n" * 81, encoding="utf-8")
        runner = FakeRunner()
        result = self.run_gate(runner)
        self.assertEqual(gate.GateResult(False, "context", "CLAUDE.md: 81 lines, maximum 80"), result)
        self.assertEqual([], runner.commands)

    def test_should_fail_before_build_when_requirement_table_is_wrong(self):
        chapter = self.root / "docs/security/asvs/V01.md"
        chapter.parent.mkdir(parents=True)
        chapter.write_text("| V1.1.1 | 1 | text | done | |\n", encoding="utf-8")
        runner = FakeRunner()
        result = self.run_gate(runner)
        message = "docs/security/asvs/V01.md: V1.1.1: unknown state 'done'"
        self.assertEqual(gate.GateResult(False, "context", message), result)
        self.assertEqual([], runner.commands)

    def test_should_return_coverage_report_when_threshold_is_missed(self):
        runner = FakeRunner(hits=0)
        result = self.run_gate(runner)
        self.assertEqual((False, "coverage"), (result.passed, result.step))
        self.assertIn("src/: 0.0% (0/1 lines), required 80%: FAILED", result.output)
        self.assertIn("src/A.cs", result.output)
        self.assertNotIn("-m", runner.executed)

    def test_should_remove_old_results_and_exclude_e2e_when_running_tests(self):
        old = self.root / gate.RESULTS_DIRECTORY / "old" / "coverage.cobertura.xml"
        old.parent.mkdir(parents=True)
        old.write_text("invalid", encoding="utf-8")
        runner = FakeRunner()
        self.assertTrue(self.run_gate(runner).passed)
        self.assertFalse(old.exists())
        command = next(command for command in runner.commands if command[1] == "test")
        self.assertEqual("Category!=E2E", command[command.index("--filter") + 1])

    def test_should_return_each_error_once_when_build_fails(self):
        self.assertEqual(
            "src/Host/Program.cs(6,31): error CS0029: Cannot implicitly convert type 'string' to 'int'\n"
            "src/Host/Program.cs(6,9): error RS0030: The symbol 'DateTime.Now' is banned",
            self.run_gate(FakeRunner({"build": BUILD_OUTPUT})).output,
        )

    def test_should_return_diagnostics_when_format_fails(self):
        self.assertEqual(
            "tests/A.cs(6,12): error WHITESPACE: Fix whitespace formatting. Delete 1 characters.",
            self.run_gate(FakeRunner({"format": FORMAT_OUTPUT})).output,
        )

    def test_should_return_names_messages_and_locations_when_tests_fail(self):
        self.assertEqual(
            [
                "Failed T.FailTests.Should_Equal [23 ms]",
                "     Assert.Equal() Failure: Strings differ",
                '  Expected: "expected text"',
                '  Actual:   "actual text"',
                "    at T.FailTests.Should_Equal() in tests/FailTests.cs:line 6",
                'Failed T.FailTests.Should_Throw(value: "a b") [1 ms]',
                "     System.InvalidOperationException : boom",
                "  second line",
                "    at T.FailTests.Should_Throw(String value) in tests/FailTests.cs:line 10",
            ],
            self.run_gate(FakeRunner({"test": TEST_OUTPUT})).output.splitlines(),
        )

    def test_should_return_run_errors_when_test_process_crashes(self):
        lines = self.run_gate(FakeRunner({"test": CRASH_OUTPUT})).output.splitlines()
        self.assertEqual(2, len(lines))
        self.assertIn("[FATAL ERROR]", lines[0])
        self.assertTrue(lines[1].startswith("No test is available in tests/bin/T.dll"))

    def test_should_pass_and_name_flaky_tests_when_they_pass_again(self):
        runner = FakeRunner({"test": TEST_OUTPUT})
        runner.rerun = (0, "")
        write_report = FakeRunner()

        def run(command: list[str], directory: Path) -> tuple[int, str]:
            if "--results-directory" in command:
                write_report(command, directory)
            return runner(command, directory)

        result = gate.run_gate(run, self.root)
        methods = ("T.FailTests.Should_Equal", "T.FailTests.Should_Throw")
        self.assertEqual(gate.GateResult(True, None, "", methods), result)
        rerun = [command for command in runner.commands if command[1] == "test"][1]
        self.assertEqual("|".join(f"FullyQualifiedName={name}" for name in methods), rerun[rerun.index("--filter") + 1])
        self.assertNotIn("--collect", rerun)

    def test_should_return_first_failure_when_tests_fail_again(self):
        runner = FakeRunner({"test": TEST_OUTPUT})
        runner.rerun = (1, "other output")
        result = self.run_gate(runner)
        self.assertEqual((False, "tests", ()), (result.passed, result.step, result.flaky))
        self.assertIn("Failed T.FailTests.Should_Equal [23 ms]", result.output)

    def test_should_not_run_tests_again_when_a_rerun_makes_no_sense(self):
        many = "".join(f"  Failed T.A{number} [1 ms]\n" for number in range(gate.MAX_RERUN_TESTS + 1))
        cases = {
            "crash": "  Failed T.A [1 ms]\n" + CRASH_OUTPUT,
            "too many": many,
            "unknown name": "  Failed a display name [1 ms]\n",
            "nothing recognized": "unrecognized failure",
        }
        for name, output in cases.items():
            with self.subTest(name):
                runner = FakeRunner({"test": output})
                self.assertFalse(self.run_gate(runner).passed)
                self.assertEqual(1, runner.executed.count("test"))

    def test_should_keep_later_tests_visible_when_a_message_is_long(self):
        long_message = "\n".join(f"line {number}" for number in range(200))
        output = f"  Failed T.A [1 ms]\n  Error Message:\n{long_message}\n  Stack Trace:\n  Failed T.B [1 ms]\n"
        lines = gate.trim_tests(output)
        self.assertEqual(gate.MAX_LINES_PER_TEST + 1, len(lines))
        self.assertEqual("Failed T.B [1 ms]", lines[-1])

    def test_should_drop_separators_when_unittest_fails(self):
        self.assertEqual(
            [
                "FAIL: test_x (test_a.A.test_x)",
                "Traceback (most recent call last):",
                '  File "orchestrator/tests/test_a.py", line 5, in test_x',
                "AssertionError: 1 != 2",
                "Ran 3 tests in 0.001s",
                "FAILED (failures=1)",
            ],
            self.run_gate(FakeRunner({"-m": UNITTEST_OUTPUT})).output.splitlines(),
        )

    def run_main(self, runner: FakeRunner) -> tuple[int, list[str]]:
        output = io.StringIO()
        original = gate.run_gate
        with (
            mock.patch.object(gate, "run_gate", lambda on_passed: original(runner, self.root, on_passed)),
            contextlib.redirect_stdout(output),
        ):
            code = gate.main([])
        return code, output.getvalue().splitlines()

    def test_should_print_one_line_per_step_when_all_pass(self):
        self.assertEqual((0, [f"{step}: ok" for step in STEP_NAMES]), self.run_main(FakeRunner()))

    def test_should_print_at_most_60_lines_when_output_is_long(self):
        failure = "=" * 70 + "\n" + "\n".join(f"line {number}" for number in range(500))
        code, lines = self.run_main(FakeRunner({"-m": f"F\n{failure}"}))
        self.assertEqual(1, code)
        self.assertLessEqual(len(lines), 60)
        self.assertEqual("orchestrator tests: FAILED", lines[6])
        self.assertEqual("... 453 more lines", lines[-1])

    def test_should_report_failure_when_command_does_not_exist(self):
        code, output = gate.run_command(["command-that-does-not-exist"], self.root)
        self.assertNotEqual(0, code)
        self.assertIn("command-that-does-not-exist", output)

    def test_should_limit_cpu_before_any_step(self):
        output = io.StringIO()
        with (
            mock.patch.object(gate, "run_gate", lambda on_passed: gate.GateResult(True, None, print("steps") or "")),
            contextlib.redirect_stdout(output),
        ):
            gate.main(["--cpus", "3"], limit_cpu=lambda cpus: print(f"limit {cpus}"))
        self.assertEqual(["limit 3", "steps"], output.getvalue().splitlines())

    def test_should_refuse_cpus_below_one(self):
        for value in ("0", "-1"):
            with self.subTest(value), contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                gate.main(["--cpus", value], limit_cpu=self.fail)

    def limit_calls(self, requested: int | None, environment: dict[str, str]) -> list[str]:
        """Return what `limit_cpu` does, in order."""
        calls = []
        with (
            mock.patch.dict(os.environ, environment),
            mock.patch.object(cpu_limit, "apply", lambda cpus: calls.append(f"apply {cpus}")),
            mock.patch.object(gate, "stop_build_servers", lambda: calls.append("stop servers")),
        ):
            for name in {"CI", cpu_limit.LIMITED} - environment.keys():
                os.environ.pop(name, None)
            gate.limit_cpu(requested)
        return calls

    def test_should_limit_cpu_and_stop_build_servers_when_started_by_hand(self):
        self.assertEqual(["apply None", "stop servers"], self.limit_calls(None, {}))

    def test_should_keep_limit_of_the_run_when_started_by_an_agent(self):
        for requested in (None, 12):
            with self.subTest(requested=requested):
                self.assertEqual([], self.limit_calls(requested, {cpu_limit.LIMITED: "1"}))

    def test_should_limit_cpu_in_ci_only_when_requested(self):
        self.assertEqual([], self.limit_calls(None, {"CI": "true"}))
        self.assertEqual(["apply 2", "stop servers"], self.limit_calls(2, {"CI": "true"}))


if __name__ == "__main__":
    unittest.main()
