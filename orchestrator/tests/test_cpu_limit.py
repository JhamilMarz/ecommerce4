import contextlib
import io
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import cpu_limit

ARGUMENTS = ["python3", "orchestrator/run.py", "--resume", "X-1", "--cpus", "3"]


class Restarted(BaseException):
    """Stands for `os.execvp`, which does not return."""


class CpuLimitTests(unittest.TestCase):
    def setUp(self):
        self.patch(os.environ, clear=False, values={})
        os.environ.pop(cpu_limit.MARKER, None)
        os.environ.pop(cpu_limit.LIMITED, None)  # Set when the gate that runs these tests is limited.
        self.affinity = self.mock(os, "sched_getaffinity", return_value=set(range(12)))
        self.set_affinity = self.mock(os, "sched_setaffinity")
        self.nice = self.mock(os, "nice")
        self.execvp = self.mock(os, "execvp", side_effect=Restarted)
        self.probe = self.mock(subprocess, "run", return_value=subprocess.CompletedProcess([], 0))
        self.mock(sys, "orig_argv", new=ARGUMENTS)
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        root = Path(folder.name)
        self.cgroup_of_process = root / "self-cgroup"
        self.cgroup_of_process.write_text("0::/user.slice/run-1.scope\n")
        scope = root / "user.slice" / "run-1.scope"
        scope.mkdir(parents=True)
        self.cpu_max = scope / "cpu.max"
        self.cpu_max.write_text("600000 100000\n")
        self.mock(cpu_limit, "CGROUP_OF_PROCESS", new=self.cgroup_of_process)
        self.mock(cpu_limit, "CGROUP_ROOT", new=root)

    def patch(self, target, values, clear):
        patcher = mock.patch.dict(target, values, clear=clear)
        patcher.start()
        self.addCleanup(patcher.stop)

    def mock(self, target, name, **options):
        patcher = mock.patch.object(target, name, create=True, **options)
        replacement = patcher.start()
        self.addCleanup(patcher.stop)
        return replacement

    def apply(self, requested=None):
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            cpu_limit.apply(requested)
        return output.getvalue()

    def restart(self, requested=None):
        """Apply the limit up to the restart and return the command of the second start."""
        os.environ.pop(cpu_limit.MARKER, None)  # Left by an earlier restart of the same test.
        with self.assertRaises(Restarted):
            self.apply(requested)
        program, command = self.execvp.call_args.args
        self.assertEqual(program, "systemd-run")
        return command

    def test_should_start_again_in_scope_with_same_arguments(self):
        command = self.restart()
        scope = ["systemd-run", "--user", "--scope", "--quiet", "--slice=background.slice", "-p", "CPUQuota=600%", "--"]
        self.assertEqual(command, [*scope, sys.executable, *ARGUMENTS[1:]])
        self.assertEqual(self.probe.call_args.args[0], [*scope, "true"])
        self.assertIn(cpu_limit.MARKER, os.environ)
        self.set_affinity.assert_not_called()

    def test_should_report_limit_without_another_start_when_already_in_scope(self):
        self.restart()
        self.execvp.reset_mock()
        output = self.apply()
        self.assertEqual(output, "CPU limit: 6 of 12 threads (systemd scope)\n")
        self.execvp.assert_not_called()
        self.set_affinity.assert_not_called()
        # Child processes do not inherit the marker.
        self.assertNotIn(cpu_limit.MARKER, os.environ)

    def test_should_use_affinity_when_scope_does_not_have_the_quota(self):
        cases = {
            "no quota": (self.cpu_max, "max 100000\n"),
            "other quota": (self.cpu_max, "1200000 100000\n"),
            "controller not delegated": (self.cpu_max, None),
            "no cgroup v2": (self.cgroup_of_process, "4:cpu:/user.slice\n"),
        }
        for name, (file, content) in cases.items():
            with self.subTest(name):
                self.restart()
                self.execvp.reset_mock()
                self.set_affinity.reset_mock()
                original = file.read_text()
                if content is None:
                    file.unlink()
                else:
                    file.write_text(content)
                output = self.apply()
                file.write_text(original)
                self.assertEqual(output, "CPU limit: 6 of 12 threads (CPU affinity and nice)\n")
                self.set_affinity.assert_called_once_with(0, list(range(6)))
                self.execvp.assert_not_called()
                self.assertTrue(cpu_limit.is_limited())

    def test_should_tell_child_processes_when_limit_is_applied(self):
        self.restart()
        self.assertFalse(cpu_limit.is_limited())
        self.apply()
        self.assertTrue(cpu_limit.is_limited())

    def test_should_tell_child_processes_when_affinity_is_used(self):
        self.probe.side_effect = FileNotFoundError("systemd-run")
        self.apply()
        self.assertTrue(cpu_limit.is_limited())

    def test_should_use_requested_threads_up_to_the_available_ones(self):
        for requested, quota in ((1, "100%"), (9, "900%"), (99, "1200%")):
            with self.subTest(requested=requested):
                self.assertIn(f"CPUQuota={quota}", self.restart(requested))

    def test_should_use_half_of_allowed_threads_and_at_least_one(self):
        for allowed, quota in (({0}, "100%"), ({2, 3, 5}, "100%"), (set(range(8)), "400%")):
            with self.subTest(allowed=allowed):
                self.affinity.return_value = allowed
                self.assertIn(f"CPUQuota={quota}", self.restart())

    def test_should_limit_affinity_when_systemd_cannot_be_used(self):
        failures = {
            "missing": FileNotFoundError("systemd-run"),
            "no user session": [subprocess.CompletedProcess([], 1)],
            "no answer": subprocess.TimeoutExpired("systemd-run", 1),
        }
        self.affinity.return_value = {2, 3, 4, 5}
        for name, failure in failures.items():
            with self.subTest(name):
                self.probe.side_effect = failure
                self.set_affinity.reset_mock()
                self.nice.reset_mock()
                output = self.apply()
                self.assertEqual(output, "CPU limit: 2 of 4 threads (CPU affinity and nice)\n")
                self.set_affinity.assert_called_once_with(0, [2, 3])
                self.nice.assert_called_once_with(10)
                self.execvp.assert_not_called()

    def test_should_limit_affinity_when_restart_fails(self):
        self.execvp.side_effect = PermissionError("denied")
        output = self.apply()
        self.assertIn("(CPU affinity and nice)", output)
        self.assertNotIn(cpu_limit.MARKER, os.environ)

    def test_should_keep_limit_when_priority_cannot_be_lowered(self):
        self.probe.side_effect = FileNotFoundError("systemd-run")
        self.nice.side_effect = PermissionError("denied")
        self.assertIn("CPU limit: 6 of 12 threads", self.apply())

    def test_should_warn_once_and_continue_when_no_method_works(self):
        self.probe.side_effect = FileNotFoundError("systemd-run")
        self.set_affinity.side_effect = PermissionError("denied")
        output = self.apply()
        self.assertEqual(output, "Warning: no CPU limit, the run may use all 12 threads: denied\n")
        self.assertFalse(cpu_limit.is_limited())


if __name__ == "__main__":
    unittest.main()
