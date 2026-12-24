import contextlib
import io
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import asvs

CHAPTER = "docs/security/asvs/V01.md"
REPOSITORY_ROOT = Path(__file__).resolve().parents[2]


def row(id_="V1.1.1", state="open", proof="", level="1", text="Verify that it works."):
    return f"| {id_} | {level} | {text} | {state} | {proof} |"


class AsvsTestCase(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()

    def write(self, name: str, content: str) -> None:
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(content, encoding="utf-8")

    def table(self, *rows: str, name: str = CHAPTER) -> None:
        header = "# V1\n\n| Id | Level | Requirement | State | Proof |\n|---|---|---|---|---|\n"
        self.write(name, header + "".join(f"{line}\n" for line in rows))

    def git(self, *arguments: str) -> str:
        identity = ["-c", "user.name=test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false"]
        command = ["git", *identity, *arguments]
        result = subprocess.run(
            command, cwd=self.root, check=True, capture_output=True, stdin=subprocess.DEVNULL, encoding="utf-8"
        )
        return result.stdout.strip()

    def commit(self) -> str:
        for arguments in (["init", "-q"], ["add", "-A"], ["commit", "-q", "--allow-empty", "-m", "x"]):
            self.git(*arguments)
        return self.git("rev-parse", "HEAD")

    def findings(self, base: str | None = None) -> list[str]:
        passed, findings = asvs.check(self.root, base)
        self.assertEqual(not findings, passed)
        return findings


class HeadTests(AsvsTestCase):
    def setUp(self):
        super().setUp()
        self.table(row(), row("V1.1.2"))
        self.commit()

    def test_should_pass_when_table_is_unchanged(self):
        self.assertEqual([], self.findings())

    def test_should_fail_when_id_is_removed(self):
        self.table(row())
        self.assertEqual([f"{CHAPTER}: V1.1.2: id removed"], self.findings())

    def test_should_fail_when_chapter_file_is_removed(self):
        (self.root / CHAPTER).unlink()
        self.assertEqual([f"{CHAPTER}: V1.1.1: id removed", f"{CHAPTER}: V1.1.2: id removed"], self.findings())

    def test_should_fail_when_requirement_text_or_level_changes(self):
        self.table(row(text="Verify less."), row("V1.1.2", level="2"))
        self.assertEqual(
            [f"{CHAPTER}: V1.1.1: requirement text changed", f"{CHAPTER}: V1.1.2: level changed"], self.findings()
        )


class BaseTests(AsvsTestCase):
    def setUp(self):
        super().setUp()
        self.table(row(), row("V1.1.2"))
        self.base = self.commit()

    def change(self, *rows: str) -> str:
        self.table(*rows)
        return self.commit()[:12]

    def test_should_fail_when_a_committed_change_removes_or_edits_a_row(self):
        commit = self.change(row(text="Verify less."))
        self.assertEqual([], self.findings())
        self.assertEqual(
            [
                f"{CHAPTER}: V1.1.1: requirement text changed",
                f"{CHAPTER}: V1.1.2: id removed",
                f"{commit}: {CHAPTER}: V1.1.1: requirement text changed",
                f"{commit}: {CHAPTER}: V1.1.2: id removed",
            ],
            self.findings(self.base),
        )

    def test_should_fail_when_a_later_commit_restores_the_row(self):
        removal = self.change(row())
        self.change(row(), row("V1.1.2"))
        self.assertEqual([f"{removal}: {CHAPTER}: V1.1.2: id removed"], self.findings(self.base))

    def test_should_fail_when_a_row_added_after_the_base_is_removed(self):
        self.change(row(), row("V1.1.2"), row("V1.1.3"))
        removal = self.change(row(), row("V1.1.2"))
        self.assertEqual([f"{removal}: {CHAPTER}: V1.1.3: id removed"], self.findings(self.base))

    def test_should_pass_when_merged_commits_only_add_rows_or_change_states(self):
        main = self.git("branch", "--show-current")
        self.git("checkout", "-q", "-b", "feature")
        self.change(row(state="not-applicable", proof="reason"), row("V1.1.2"))
        self.git("checkout", "-q", main)
        self.change(row(), row("V1.1.2"), row("V1.1.3"))
        self.git("merge", "-q", "--no-ff", "-m", "merge", "feature")
        self.assertEqual([], self.findings(self.base))

    def test_should_fail_when_the_base_is_not_in_the_repository(self):
        for base in ("", "1" * 40):
            with self.subTest(base):
                self.assertEqual(
                    [f"base commit '{base}' is not in the repository, so its commits cannot be checked"],
                    self.findings(base),
                )

    def test_should_check_the_whole_history_when_the_base_is_zeros(self):
        removal = self.change(row())
        self.assertEqual([f"{removal}: {CHAPTER}: V1.1.2: id removed"], self.findings("0" * 40))


class ProofFileTests(AsvsTestCase):
    def setUp(self):
        super().setUp()
        self.write(".gitignore", "*.log\n")
        self.write("tests/tracked.log", "")
        self.commit()
        self.git("add", "-f", "tests/tracked.log")

    def test_should_pass_when_proof_is_tracked_or_new(self):
        self.write("tests/new.cs", "")
        self.table(row(state="proven", proof="tests/tracked.log; tests/new.cs; ./tests/new.cs"))
        self.assertEqual([], self.findings())

    def test_should_fail_when_proof_is_ignored(self):
        self.write("tests/local.log", "")
        self.table(row(state="proven", proof="tests/local.log"))
        self.assertEqual([f"{CHAPTER}: V1.1.1: proof path is ignored by git: tests/local.log"], self.findings())


class RowTests(AsvsTestCase):
    def test_should_fail_when_id_is_repeated_across_files(self):
        other = "docs/security/asvs/V02.md"
        self.table(row())
        self.table(row(), name=other)
        self.assertEqual([f"{other}: V1.1.1: repeated id"], self.findings())

    def test_should_fail_when_state_is_unknown(self):
        self.table(row(state="done"))
        self.assertEqual([f"{CHAPTER}: V1.1.1: unknown state 'done'"], self.findings())

    def test_should_fail_when_row_has_wrong_number_of_columns(self):
        for line, count in (("| V1.1.1 | 1 | text | open |", 4), (row(proof="a | b"), 6)):
            with self.subTest(count):
                self.table(line)
                self.assertEqual([f"{CHAPTER}: V1.1.1: {count} columns, expected 5"], self.findings())

    def test_should_pass_when_every_state_has_its_proof(self):
        self.write("tests/a.cs", "")
        self.write("docs/adr/0001.md", "")
        self.write("docs/roadmap.md", "| E11 Release |\n")
        self.write("backlog/index.json", json.dumps({"tasks": [{"id": "C-037"}]}))
        self.table(
            row("V1.1.1", "open", "what is missing"),
            row("V1.1.2", "planned", "E11"),
            row("V1.1.3", "planned", "C-037"),
            row("V1.1.4", "proven", "tests/a.cs; `docs/adr/0001.md`"),
            row("V1.1.5", "decision", "docs/adr/0001.md"),
            row("V1.1.6", "not-applicable", "no such feature"),
        )
        self.assertEqual([], self.findings())

    def test_should_fail_when_proof_is_empty(self):
        cases = {
            "proven": "state proven needs the path of its proof",
            "decision": "state decision needs the path of its proof",
            "planned": "state planned needs an epic or task id",
            "not-applicable": "state not-applicable needs a reason",
        }
        for state, problem in cases.items():
            with self.subTest(state):
                self.table(row(state=state))
                self.assertEqual([f"{CHAPTER}: V1.1.1: {problem}"], self.findings())

    def test_should_fail_when_any_proof_path_is_missing_or_outside_the_repository(self):
        self.write("tests/a.cs", "")
        for name in ("tests/deleted.cs", "tests", str(self.root / "tests/a.cs"), "tests/../tests/a.cs"):
            with self.subTest(name):
                self.table(row(state="proven", proof=f"tests/a.cs; {name}"))
                self.assertEqual([f"{CHAPTER}: V1.1.1: proof path does not exist: {name}"], self.findings())

    def test_should_fail_when_planned_id_does_not_exist(self):
        self.write("docs/roadmap.md", "| E11 Release |\n")
        self.table(row(state="planned", proof="E99"))
        self.assertEqual([f"{CHAPTER}: V1.1.1: unknown epic or task id: E99"], self.findings())


class ReportTests(AsvsTestCase):
    def test_should_print_the_count_of_each_state_per_chapter(self):
        self.table(row(), row("V1.1.2", "not-applicable", "reason"))
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            self.assertEqual(0, asvs.main(self.root))
        self.assertEqual("V01: open 1, planned 0, proven 0, decision 0, not-applicable 1\n", output.getvalue())

    def test_should_pass_for_the_table_of_the_repository(self):
        self.assertEqual((True, []), asvs.check(REPOSITORY_ROOT))
        self.assertEqual(253, len(asvs.read_table(REPOSITORY_ROOT)))


if __name__ == "__main__":
    unittest.main()
