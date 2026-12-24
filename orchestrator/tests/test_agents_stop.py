import signal
import subprocess
import sys
import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import agents
import gate


class Stopped(BaseException):
    pass


def stop(*_):
    raise Stopped


class StopTests(unittest.TestCase):
    """A stop raised by a signal handler at a bad moment still ends the child processes."""

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.directory = Path(directory.name)
        self.marker = self.directory / "marker"
        for number in (signal.SIGINT, signal.SIGTERM):
            self.addCleanup(signal.signal, number, signal.signal(number, stop))

    def command(self, before=""):
        """A process that writes the marker after a while, unless it is ended first."""
        code = f"import os, pathlib, signal, time; {before}time.sleep(3); pathlib.Path({str(self.marker)!r}).touch()"
        return [sys.executable, "-c", code]

    def assert_ended(self):
        time.sleep(3.5)
        self.assertFalse(self.marker.exists())

    def stop_at_spawn(self, run):
        start = subprocess.Popen

        def start_and_stop(*arguments, **options):
            process = start(*arguments, **options)
            signal.raise_signal(signal.SIGTERM)
            return process

        with mock.patch.object(subprocess, "Popen", start_and_stop), self.assertRaises(Stopped):
            run()
        self.assert_ended()

    def test_should_end_agent_when_stopped_at_spawn(self):
        self.stop_at_spawn(lambda: agents.run_process(self.command(), "", self.directory))

    def test_should_end_gate_command_when_stopped_at_spawn(self):
        self.stop_at_spawn(lambda: gate.run_in_own_session(self.command(), self.directory))

    def test_should_kill_agent_when_stopped_while_it_is_ended_after_timeout(self):
        # It ignores SIGTERM and answers it with a stop of the caller.
        ignore = "signal.signal(signal.SIGTERM, lambda *_: os.kill(os.getppid(), signal.SIGINT)); "
        with mock.patch.object(gate, "STOP_SECONDS", 0.5), self.assertRaises(Stopped):
            agents.run_process(self.command(ignore), "", self.directory, timeout=1)
        self.assert_ended()


if __name__ == "__main__":
    unittest.main()
