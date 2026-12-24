import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import backlog

TASK = """---
id: {id}
title: Task: {id}
epic: changes
model: {model}   # a comment
commit: feat(x)
depends_on: [{depends_on}]
---
## Goal
Goal.
## Context (read only these)
- docs/a.md
## Allowed paths
- a.txt, b.txt (note, with comma)
- src/**
## Acceptance criteria
- [ ] Works
## Verification
run one && run two
## Out of scope
- Nothing
"""


class BacklogTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.entries = []

    def add(self, task_id, status="todo", depends_on=(), model="sonnet"):
        """Add a valid task to the index and write its file."""
        file = f"{task_id}.md"
        text = TASK.format(id=task_id, model=model, depends_on=", ".join(depends_on))
        (self.root / file).write_text(text, encoding="utf-8")
        self.entries.append({"id": task_id, "file": file, "status": status, "depends_on": list(depends_on)})
        self.write_index()

    def write_index(self):
        (self.root / "index.json").write_text(json.dumps({"tasks": self.entries}), encoding="utf-8")

    def replace_in_file(self, task_id, old, new):
        path = self.root / f"{task_id}.md"
        text = path.read_text(encoding="utf-8")
        self.assertIn(old, text)
        path.write_text(text.replace(old, new), encoding="utf-8")

    def assert_problems(self, *expected):
        self.assertEqual(backlog.validate(self.root), list(expected))


class LoadTests(BacklogTests):
    def test_loads_index_and_task(self):
        self.add("T1", depends_on=["T0", "T2"])
        self.assertEqual(backlog.load_index(self.root), self.entries)
        task = backlog.load_task(self.root / "T1.md")
        self.assertEqual((task.id, task.title, task.model, task.commit), ("T1", "Task: T1", "sonnet", "feat(x)"))
        self.assertEqual(task.depends_on, ["T0", "T2"])
        self.assertEqual(task.allowed_paths, ["a.txt", "b.txt", "src/**"])
        self.assertEqual(task.verification, "run one && run two")

    def test_invalid_task_raises(self):
        self.add("T1", model="gpt")
        with self.assertRaisesRegex(backlog.BacklogError, "unknown model 'gpt'"):
            backlog.load_task(self.root / "T1.md")

    def test_malformed_index_raises(self):
        for text in ("{", "[]", '{"tasks": {}}', '{"tasks": [{"id": "T1"}]}'):
            with self.subTest(text=text):
                (self.root / "index.json").write_text(text, encoding="utf-8")
                with self.assertRaises(backlog.BacklogError):
                    backlog.load_index(self.root)


class NextTaskTests(BacklogTests):
    def test_first_todo_with_done_dependencies_in_index_order(self):
        self.add("T1", "done")
        self.add("T2", "doing")
        self.add("T3", depends_on=["T1", "T2"])
        self.add("T5", depends_on=["T1"])
        self.add("T4")
        self.assertEqual(backlog.next_task(self.root).id, "T5")

    def test_none_when_nothing_is_ready(self):
        self.add("T1", "blocked")
        self.add("T2", depends_on=["T1"])
        self.assertIsNone(backlog.next_task(self.root))


class AddTaskTests(BacklogTests):
    def test_next_change_id_follows_entries_and_files(self):
        self.assertEqual(self.next_id(), "C-001")
        self.add("C-007")
        self.add("E01-T099")
        self.assertEqual(self.next_id(), "C-008")
        (self.root / "changes").mkdir()
        (self.root / "changes/C-120-not-registered.md").touch()
        self.assertEqual(self.next_id(), "C-121")

    def next_id(self):
        self.write_index()
        return backlog.next_change_id(self.root)

    def test_adds_entry_at_the_end(self):
        self.add("T1", "done")
        backlog.add_task("C-001", "changes/C-001-a.md", self.root)
        added = {"id": "C-001", "file": "changes/C-001-a.md", "status": "todo", "depends_on": []}
        self.assertEqual(backlog.load_index(self.root), [*self.entries, added])

    def test_fixes_is_one_task_id(self):
        self.add("T1")
        self.assertIsNone(backlog.load_task(self.root / "T1.md").fixes)
        self.replace_in_file("T1", "epic: changes\n", "epic: changes\nfixes: T0\n")
        self.assertEqual(backlog.load_task(self.root / "T1.md").fixes, "T0")
        self.replace_in_file("T1", "fixes: T0", "fixes: [T0]")
        self.assert_problems("T1: field 'fixes' must be one task id")


class SetStatusTests(BacklogTests):
    def test_accepts_each_status_and_keeps_one_task_per_line(self):
        self.add("T1")
        self.add("T2", depends_on=["T1"])
        for status in ("doing", "done", "blocked", "todo"):
            with self.subTest(status=status):
                backlog.set_status("T1", status, self.root)
                self.assertEqual(
                    (self.root / "index.json").read_text(encoding="utf-8"),
                    '{\n  "tasks": [\n'
                    f'    {{"id": "T1", "file": "T1.md", "status": "{status}", "depends_on": []}},\n'
                    '    {"id": "T2", "file": "T2.md", "status": "todo", "depends_on": ["T1"]}\n'
                    "  ]\n}\n",
                )

    def test_rejects_unknown_status_and_task(self):
        self.add("T1")
        before = (self.root / "index.json").read_bytes()
        for task_id, status in (("T1", "started"), ("T9", "done")):
            with self.subTest(task_id=task_id), self.assertRaises(backlog.BacklogError):
                backlog.set_status(task_id, status, self.root)
        self.assertEqual((self.root / "index.json").read_bytes(), before)

    def test_interrupted_write_keeps_the_old_index(self):
        self.add("T1")
        before = (self.root / "index.json").read_bytes()
        with mock.patch("backlog.os.replace", side_effect=OSError), self.assertRaises(OSError):
            backlog.set_status("T1", "done", self.root)
        self.assertEqual((self.root / "index.json").read_bytes(), before)


class ValidateTests(BacklogTests):
    def test_valid(self):
        self.add("T1")
        self.add("T2", depends_on=["T1"])
        self.assert_problems()

    def test_missing_file(self):
        self.add("T1")
        (self.root / "T1.md").unlink()
        self.assert_problems("T1: missing file T1.md")

    def test_duplicate_id(self):
        self.add("T1")
        self.add("T1")
        self.assert_problems("T1: duplicate id")

    def test_unknown_dependency(self):
        self.add("T1", depends_on=["T9"])
        self.assert_problems("T1: unknown dependency 'T9'")

    def test_cycle(self):
        self.add("T1", depends_on=["T2"])
        self.add("T2", depends_on=["T1"])
        problems = backlog.validate(self.root)
        self.assertEqual(len(problems), 1)
        self.assertRegex(problems[0], r"^dependency cycle: (T1 -> T2 -> T1|T2 -> T1 -> T2)$")

    def test_self_dependency(self):
        self.add("T1", depends_on=["T1"])
        self.assert_problems("dependency cycle: T1 -> T1")

    def test_unknown_model(self):
        self.add("T1", model="gpt")
        self.assert_problems("T1: unknown model 'gpt'")

    def test_unknown_status(self):
        self.add("T1", "started")
        self.assert_problems("T1: unknown status 'started'")

    def test_missing_or_empty_section(self):
        self.add("T1")
        self.replace_in_file("T1", "## Goal\nGoal.\n", "")
        self.replace_in_file("T1", "run one && run two\n", "")
        self.assert_problems("T1: missing section 'Goal'", "T1: missing section 'Verification'")

    def test_allowed_paths_without_list(self):
        self.add("T1")
        self.replace_in_file("T1", "- a.txt, b.txt (note, with comma)\n- src/**", "anything")
        self.assert_problems("T1: section 'Allowed paths' has no '- <path>' lines")

    def test_unfinished_task_must_not_list_the_architecture_tests(self):
        path = f"{backlog.RULES_FOLDER}**"
        reason = f"only a task with 'rules: true' changes {backlog.RULES_FOLDER}"
        problem = f"'Allowed paths' must not list '{path}': {reason}"
        self.add("T1")
        self.add("T2", status="blocked")
        self.add("T3", status="done")
        self.add("T4")
        for task_id in ("T1", "T2", "T3", "T4"):
            self.replace_in_file(task_id, "- src/**", f"- {path}")
        self.set_epic("T4", "changes", "rules: false\n")
        self.assert_problems(f"T1: {problem}", f"T2: {problem}", f"T4: {problem}")

    def add_rules_task(self, *patterns):
        self.add("T1")
        self.set_epic("T1", "changes", "rules: true\n")
        lines = "\n".join(f"- {pattern}" for pattern in patterns)
        self.replace_in_file("T1", "- a.txt, b.txt (note, with comma)\n- src/**", lines)

    def test_rules_task_lists_the_architecture_tests(self):
        self.add_rules_task(f"{backlog.RULES_FOLDER}**", f"{backlog.RULES_FOLDER}BoundaryRules.cs")
        self.add("T2")
        self.assert_problems()
        self.assertTrue(backlog.load_task(self.root / "T1.md").rules)
        self.assertFalse(backlog.load_task(self.root / "T2.md").rules)

    def test_rules_task_must_not_list_other_paths(self):
        wrong = ("src/**", "tests/**", "**", f"{backlog.RULES_FOLDER}../x", "tests/Platform.Architecture.TestsX/a")
        self.add_rules_task(f"{backlog.RULES_FOLDER}**", *wrong)
        reason = f"a task with 'rules: true' changes only {backlog.RULES_FOLDER}"
        self.assert_problems(*(f"T1: 'Allowed paths' must not list '{path}': {reason}" for path in wrong))

    def test_invalid_rules_value(self):
        self.add("T1")
        self.set_epic("T1", "changes", "rules: yes\n")
        self.assert_problems("T1: field 'rules' must be true or false")

    def test_missing_or_malformed_field(self):
        self.add("T1")
        self.replace_in_file("T1", "commit: feat(x)\n", "")
        self.replace_in_file("T1", "title: Task: T1", "title: [a, b]")
        self.assert_problems("T1: missing field 'commit'", "T1: field 'title' must be a scalar")

    def test_index_and_file_differ(self):
        self.add("T0")
        self.add("T1", depends_on=["T0"])
        self.replace_in_file("T1", "id: T1", "id: T2")
        self.replace_in_file("T1", "depends_on: [T0]", "depends_on: []")
        self.assert_problems(
            "T1: id differs: index 'T1', file 'T2'",
            "T1: depends_on differs: index ['T0'], file []",
        )

    def set_epic(self, task_id, epic, extra=""):
        self.replace_in_file(task_id, "epic: changes\n", f"epic: {epic}\n{extra}")

    def test_epic_with_todo_task_needs_triage_task(self):
        self.add("T1", "done")
        self.add("T2")
        self.set_epic("T1", "E01")
        self.set_epic("T2", "E01")
        self.assert_problems("epic E01: has todo tasks but no task with 'triage: true'")
        self.replace_in_file("T1", "epic: E01\n", "epic: E01\ntriage: true\n")
        self.assert_problems()
        self.assertTrue(backlog.load_task(self.root / "T1.md").triage)
        self.assertFalse(backlog.load_task(self.root / "T2.md").triage)

    def test_epic_without_todo_task_needs_no_triage_task(self):
        self.add("T1", "done")
        self.set_epic("T1", "E01")
        self.assert_problems()

    def test_invalid_triage_value(self):
        self.add("T1")
        self.set_epic("T1", "changes", "triage: yes\n")
        self.assert_problems("T1: field 'triage' must be true or false")

    def test_optional_effort(self):
        self.add("T1")
        self.assertIsNone(backlog.load_task(self.root / "T1.md").effort)
        self.set_epic("T1", "changes", "effort: low\n")
        for effort in ("low", "medium", "high", "xhigh"):
            with self.subTest(effort):
                self.assert_problems()
                self.assertEqual(backlog.load_task(self.root / "T1.md").effort, effort)
            following = {"low": "medium", "medium": "high", "high": "xhigh", "xhigh": "max"}[effort]
            self.replace_in_file("T1", f"effort: {effort}", f"effort: {following}")
        self.assert_problems("T1: field 'effort' must be one of low, medium, high, xhigh")

    def test_task_under_changes_folder_loads(self):
        (self.root / "changes").mkdir()
        text = TASK.format(id="C-001", model="sonnet", depends_on="")
        (self.root / "changes/C-001-x.md").write_text(text, encoding="utf-8")
        self.entries.append({"id": "C-001", "file": "changes/C-001-x.md", "status": "todo", "depends_on": []})
        self.write_index()
        self.assert_problems()
        self.assertEqual(backlog.next_task(self.root).id, "C-001")

    def test_command_exit_code(self):
        self.add("T1")
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            self.assertEqual(backlog.main(["validate", "--backlog", str(self.root)]), 0)
            (self.root / "T1.md").unlink()
            self.assertEqual(backlog.main(["validate", "--backlog", str(self.root)]), 1)
        self.assertEqual(output.getvalue(), "Backlog is valid\nT1: missing file T1.md\n")

    def test_real_backlog(self):
        self.assertEqual(backlog.validate(), [])


class ContextSizeTests(BacklogTests):
    LIMIT = backlog.MAX_CONTEXT_PATTERN

    def setUp(self):
        super().setUp()
        self.repository = self.root
        self.root = self.repository / "backlog"
        self.root.mkdir()

    def write(self, path, size, character="x"):
        file = self.repository / path
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(character * size, encoding="utf-8")

    def add_with_context(self, context, task_id="T1", status="todo"):
        self.add(task_id, status)
        self.replace_in_file(task_id, "- docs/a.md", context)

    def problem(self, pattern, size, task_id="T1"):
        limit = f"more than {self.LIMIT:,}: list exact files"
        return f"{task_id}: 'Context' pattern '{pattern}' matches {size:,} characters, {limit}"

    def test_pattern_at_and_above_the_limit(self):
        # Two bytes each: the limit counts characters.
        self.write("src/M/a.cs", self.LIMIT - 1, "ñ")
        self.write("src/M/sub/b.cs", 1)
        self.write("src/Other/c.cs", self.LIMIT)
        self.add_with_context("- src/M/** (golden slice)")
        self.assert_problems()
        self.write("src/M/sub/b.cs", 2)
        self.assert_problems(self.problem("src/M/**", self.LIMIT + 1))

    def test_each_pattern_counts_alone(self):
        self.write("src/A/a.cs", self.LIMIT)
        self.write("src/B/b.cs", self.LIMIT)
        self.add_with_context("- src/A/**, src/B/**\n- src/A/a.cs")
        self.assert_problems()

    def test_pattern_with_markdown_around_it(self):
        self.write("src/M/a.cs", self.LIMIT + 1)
        for context, pattern in (
            ("- `src/M/**`", "src/M/**"),
            ("- the slice in `src/M/**`.", "src/M/**"),
            ("- the slice in src/M/**.", "src/M/**"),
            ("- src/**/*.cs", "src/**/*.cs"),
        ):
            with self.subTest(context):
                self.entries.clear()
                self.add_with_context(context)
                self.assert_problems(self.problem(pattern, self.LIMIT + 1))

    def test_bold_text_and_notes_are_not_patterns(self):
        self.write("src/M/a.cs", self.LIMIT + 1)
        self.add_with_context("- docs/a.md, **not** the rest (nor src/M/**)")
        self.assert_problems()

    def test_build_folders_are_not_counted(self):
        self.write("src/M/a.cs", self.LIMIT)
        for folder in ("bin", "obj", "sub/bin", "sub/obj"):
            self.write(f"src/M/{folder}/big.dll", self.LIMIT)
        self.add_with_context("- src/M/**\n- src/M/bin/**")
        self.assert_problems()

    def test_pattern_that_matches_nothing(self):
        self.add_with_context("- src/Missing/**\n- ../**\n- /etc/**")
        self.assert_problems()

    def test_only_todo_tasks_are_checked(self):
        self.write("src/M/a.cs", self.LIMIT + 1)
        for task_id, status in (("T1", "done"), ("T2", "doing"), ("T3", "blocked"), ("T4", "approval")):
            self.add_with_context("- src/M/**", task_id, status)
        self.assert_problems()

    def test_triage_task_is_not_checked(self):
        self.write("src/M/a.cs", self.LIMIT + 1)
        self.add_with_context("- src/M/**")
        self.replace_in_file("T1", "epic: changes\n", "epic: changes\ntriage: true\n")
        self.assert_problems()


class IsAllowedTests(unittest.TestCase):
    def check(self, pattern, allowed, denied):
        for path in allowed + denied:
            with self.subTest(pattern=pattern, path=path):
                self.assertEqual(backlog.is_allowed(path, [pattern]), path in allowed)

    def test_exact_path(self):
        self.check("a/b.txt", ["a/b.txt"], ["a/bxtxt", "a/b.txt.bak", "x/a/b.txt", "a"])

    def test_double_star(self):
        self.check("src/**", ["src/a", "src/a/b.cs"], ["src", "srcs/a", "x/src/a", "src/../secret"])
        self.check("src/**/C.md", ["src/C.md", "src/a/b/C.md"], ["src/xC.md", "C.md"])

    def test_architecture_tests_are_allowed_only_for_a_rules_task(self):
        path = f"{backlog.RULES_FOLDER}BoundaryRules.cs"
        for pattern in (path, f"{backlog.RULES_FOLDER}**", "tests/**", "**"):
            self.check(pattern, [], [path])
            self.assertTrue(backlog.is_allowed(path, [pattern], rules=True))

    def test_rules_task_changes_nothing_else(self):
        for path in ("src/a", "tests/Other/a", "backlog/index.json", f"{backlog.RULES_FOLDER}../a"):
            with self.subTest(path):
                self.assertFalse(backlog.is_allowed(path, ["**"], rules=True))

    def test_note_in_parentheses_is_ignored(self):
        self.check("src/** (only fixes, if required)", ["src/a"], ["if required", "only fixes"])

    def test_several_patterns_on_one_line(self):
        self.check("a.txt (new), b/**, c.txt (old)", ["a.txt", "b/x", "c.txt"], ["d.txt", "a.txt, b/x"])

    def test_several_lines_and_no_lines(self):
        self.assertTrue(backlog.is_allowed("b", ["a", "b"]))
        self.assertFalse(backlog.is_allowed("a", []))


if __name__ == "__main__":
    unittest.main()
