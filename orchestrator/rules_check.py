"""Check that new architecture rules still detect what the rules of the last commit detected.

It also checks that no test or fixture file of the last commit was removed.

Used by run.py for tasks with `rules: true`. Design: docs/agent-workflow.md, "Rules task".
"""

import os
import re
import shutil
import tarfile
import tempfile
from pathlib import Path

import gate
from backlog import RULES_FOLDER
from gate import Runner

# The names of the passed tests are needed, and the default verbosity prints only the failed ones.
TEST_COMMAND = ["dotnet", "test", RULES_FOLDER.rstrip("/"), "--nologo", "--logger", "console;verbosity=normal"]
PASSED_TEST = re.compile(r"^\s+Passed (\S.*) \[[^\]]+\]$", re.MULTILINE)


class _CheckError(Exception):
    """A git command of the check failed."""


def _judges(name: str) -> bool:
    """Tell the tests and fixtures, which prove the rules, from the rules themselves."""
    return name.endswith("Tests.cs") or name.startswith(f"{RULES_FOLDER}Fixtures/")


def _git(runner: Runner, directory: Path, *arguments: str) -> str:
    code, output = runner(["git", *arguments], directory)
    if code != 0:
        raise _CheckError(f"git {arguments[0]} failed: {output.strip()}")
    return output


def _names(output: str) -> list[str]:
    return [name for name in output.split("\0") if name]


def _copy_last_commit(root: Path, tree: Path, runner: Runner) -> None:
    """Write the files of `HEAD` to a new folder; git keeps no record of it, so removing the folder is enough."""
    archive = tree.with_suffix(".tar")
    _git(runner, root, "archive", "--format=tar", f"--output={archive}", "HEAD")
    with tarfile.open(archive) as files:
        files.extractall(tree, filter="data")


def _task_files(root: Path, runner: Runner) -> list[str]:
    listed = _git(runner, root, "ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", RULES_FOLDER)
    # A file that the task deleted is still listed.
    return [name for name in _names(listed) if (root / name).is_file()]


def _same_judges(root: Path, tree: Path, committed: list[str], files: list[str]) -> bool:
    """Tell whether the task has the tests and fixtures that the copy got from `HEAD`."""
    judges = set(filter(_judges, files))
    if judges != set(filter(_judges, committed)):
        return False
    return all((root / name).read_bytes() == (tree / name).read_bytes() for name in judges)


def _use_task_files(root: Path, tree: Path, committed: list[str], files: list[str], *, judges: bool) -> None:
    """Replace the rules in the copy with those of the task, and with `judges` also the tests and fixtures."""
    for name in committed:
        if judges or not _judges(name):
            (tree / name).unlink(missing_ok=True)
    for name in files:
        if judges or not _judges(name):
            (tree / name).parent.mkdir(parents=True, exist_ok=True)
            # Without the old modification time: the build would take the file for one it has already compiled.
            shutil.copyfile(root / name, tree / name)


def _compare(root: Path, tree: Path, committed: list[str], runner: Runner) -> tuple[bool, list[str]]:
    _copy_last_commit(root, tree, runner)
    # First with the old rules: a project file that leaves out the old tests would otherwise look like a success.
    _, output = runner(TEST_COMMAND, tree)
    expected = set(PASSED_TEST.findall(output))
    if not expected:
        return False, ["No test of the last commit passes with its own rules:", *gate.trim_tests(output)]
    files = _task_files(root, runner)
    _use_task_files(root, tree, committed, files, judges=False)
    code, output = runner(TEST_COMMAND, tree)
    if code != 0:
        return False, ["The tests and fixtures of the last commit fail with the new rules:", *gate.trim_tests(output)]
    if missing := sorted(expected.difference(PASSED_TEST.findall(output))):
        return False, ["Tests of the last commit did not run with the new rules:", *missing]
    # Then with the tests of the task: a removed test would leave the next check less to compare with.
    # With unchanged tests and fixtures the run above was already that.
    if not _same_judges(root, tree, committed, files):
        _use_task_files(root, tree, committed, files, judges=True)
        code, output = runner(TEST_COMMAND, tree)
        if code != 0:
            return False, ["The tests of the task fail:", *gate.trim_tests(output)]
        if missing := sorted(expected.difference(PASSED_TEST.findall(output))):
            return False, ["Tests of the last commit are missing from the tests of the task:", *missing]
    return True, [f"{len(expected)} tests of the last commit pass with the new rules"]


def check(root: Path, runner: Runner) -> tuple[bool, list[str]]:
    """Run the tests and fixtures of `HEAD` against the rules in the working tree, which is not changed.

    The task must also keep every fixture file and every passed test of `HEAD`.

    An exception of `runner`, such as an immediate stop, also removes the temporary copy.
    """
    try:
        committed = _names(_git(runner, root, "ls-tree", "-r", "-z", "--name-only", "HEAD", "--", RULES_FOLDER))
        fixtures = f"{RULES_FOLDER}Fixtures/"
        if removed := [name for name in committed if name.startswith(fixtures) and not (root / name).is_file()]:
            return False, ["Fixture files of the last commit were removed:", *removed]
        if not any(name.endswith("Tests.cs") for name in committed):
            return True, [f"nothing to compare: the last commit has no tests in {RULES_FOLDER}"]
        with tempfile.TemporaryDirectory(prefix="rules-check-") as directory:
            tree = Path(directory) / "tree"
            passed, lines = _compare(root, tree, committed, runner)
    except (_CheckError, OSError, tarfile.TarError) as error:
        return False, [str(error)]
    return passed, [line.replace(f"{tree}{os.sep}", "") for line in lines]
