import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import gate
import rules_check
from backlog import RULES_FOLDER


class RulesCheckTests(unittest.TestCase):
    """A real git repository with a fake `dotnet test`.

    A line of `Rules.cs` is a violation the rules detect, a line of a `*Tests.cs` file one that a test expects.
    """

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.trees = []
        self.runs = []
        self.git("init", "-q")
        for name, value in (("user.name", "t"), ("user.email", "t@example.com"), ("commit.gpgsign", "false")):
            self.git("config", name, value)
        self.write("Rules.cs", "Alpha\nBeta\n")
        self.write("RulesTests.cs", "Alpha\nBeta\n")
        self.write("Fixtures/Modules.cs", "old fixture")
        self.write("Tests.csproj", "<Project />")
        (self.root / ".gitignore").write_text("obj/\n", encoding="utf-8")
        self.commit()

    def write(self, name, text):
        path = self.root / RULES_FOLDER / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def git(self, *arguments):
        return subprocess.run(["git", *arguments], cwd=self.root, check=True, capture_output=True, text=True).stdout

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", "commit")

    def runner(self, command, directory):
        if command[0] == "git":
            return gate.run_in_own_session(command, directory)
        self.assertEqual(command, rules_check.TEST_COMMAND)
        folder = directory / RULES_FOLDER
        self.trees.append(directory)
        self.files = {str(path.relative_to(folder)): path.read_text() for path in folder.rglob("*") if path.is_file()}
        self.runs.append(self.files)
        return self.dotnet_test(directory)

    def dotnet_test(self, directory):
        if "Compile Remove" in self.files["Tests.csproj"]:
            return 0, "No test is available in Tests.dll"
        rules = "\n".join(text for name, text in self.files.items() if not name.endswith("Tests.cs"))
        if "syntax error" in rules:
            return 1, f"{directory}/{RULES_FOLDER}Rules.cs(1,1): error CS1002: ; expected [{directory}/Tests.csproj]"
        lines, code = [], 0
        tests = [text for name, text in sorted(self.files.items(), reverse=True) if name.endswith("Tests.cs")]
        for test in dict.fromkeys("\n".join(tests).split()):
            if test in rules.split():
                lines.append(f"  Passed T.Should_Detect_{test} [1 ms]")
            else:
                code = 1
                lines += [f"  Failed T.Should_Detect_{test} [1 ms]", "  Error Message:", "   Assert.Equal() Failure"]
                lines.append("  Stack Trace:")
        return code, "\n".join(lines)

    def check(self):
        """Run the check; it must leave no copy behind and not change the working tree."""
        before = self.git("status", "--porcelain")
        try:
            return rules_check.check(self.root, self.runner)
        finally:
            self.assertEqual(self.git("status", "--porcelain"), before)
            self.assert_no_copy()

    def assert_no_copy(self):
        for tree in self.trees:
            self.assertFalse(tree.parent.exists())
            self.assertFalse(tree.is_relative_to(self.root))

    def test_should_pass_when_new_rule_is_valid(self):
        self.write("Rules.cs", "Alpha\nBeta\nGamma\n")
        self.write("MoreRules.cs", "Delta\n")
        self.write("RulesTests.cs", "Alpha\nBeta\nGamma\nDelta\n")
        self.write("MoreRulesTests.cs", "Delta\n")
        self.write("Fixtures/Modules.cs", "new fixture")
        self.write("obj/generated.cs", "ignored by git")
        passed, lines = self.check()
        self.assertTrue(passed, lines)
        self.assertEqual(lines, ["2 tests of the last commit pass with the new rules"])
        expected = {
            "Rules.cs": "Alpha\nBeta\nGamma\n",
            "MoreRules.cs": "Delta\n",
            "RulesTests.cs": "Alpha\nBeta\n",
            "Fixtures/Modules.cs": "old fixture",
            "Tests.csproj": "<Project />",
        }
        self.assertEqual(self.runs[1], expected)
        of_task = {"RulesTests.cs": "Alpha\nBeta\nGamma\nDelta\n", "MoreRulesTests.cs": "Delta\n"}
        self.assertEqual(self.runs[2], expected | of_task | {"Fixtures/Modules.cs": "new fixture"})

    def test_should_not_run_the_tests_again_when_tests_and_fixtures_are_unchanged(self):
        self.write("Rules.cs", "Alpha\nBeta\nGamma\n")
        passed, lines = self.check()
        self.assertTrue(passed, lines)
        self.assertEqual(len(self.runs), 2)

    def test_should_fail_when_task_removes_a_test(self):
        self.write("RulesTests.cs", "Alpha\n")
        passed, lines = self.check()
        self.assertFalse(passed)
        expected = ["Tests of the last commit are missing from the tests of the task:", "T.Should_Detect_Beta"]
        self.assertEqual(lines, expected)

    def test_should_fail_when_task_removes_a_test_file(self):
        (self.root / RULES_FOLDER / "RulesTests.cs").unlink()
        self.write("OtherTests.cs", "Beta\n")
        passed, lines = self.check()
        self.assertFalse(passed)
        self.assertEqual(lines[1:], ["T.Should_Detect_Alpha"])

    def test_should_pass_when_tests_move_to_another_file(self):
        (self.root / RULES_FOLDER / "RulesTests.cs").rename(self.root / RULES_FOLDER / "MovedTests.cs")
        passed, lines = self.check()
        self.assertTrue(passed, lines)
        self.assertNotIn("RulesTests.cs", self.runs[2])

    def test_should_fail_when_a_test_of_the_task_fails(self):
        self.write("RulesTests.cs", "Alpha\nBeta\nGamma\n")
        passed, lines = self.check()
        self.assertFalse(passed)
        self.assertEqual(lines[:2], ["The tests of the task fail:", "Failed T.Should_Detect_Gamma [1 ms]"])

    def test_should_fail_when_task_removes_a_fixture(self):
        (self.root / RULES_FOLDER / "Fixtures/Modules.cs").unlink()
        passed, lines = self.check()
        self.assertFalse(passed)
        expected = ["Fixture files of the last commit were removed:", f"{RULES_FOLDER}Fixtures/Modules.cs"]
        self.assertEqual(lines, expected)
        self.assertEqual(self.trees, [])

    def test_should_fail_when_rule_is_relaxed_together_with_its_test_and_fixture(self):
        self.write("Rules.cs", "Alpha\n")
        self.write("RulesTests.cs", "Alpha\n")
        self.write("Fixtures/Modules.cs", "new fixture")
        passed, lines = self.check()
        self.assertFalse(passed)
        expected = ["Failed T.Should_Detect_Beta [1 ms]", "     Assert.Equal() Failure"]
        self.assertEqual(lines, ["The tests and fixtures of the last commit fail with the new rules:", *expected])

    def test_should_use_moved_rule_and_not_the_deleted_file(self):
        (self.root / RULES_FOLDER / "Rules.cs").rename(self.root / RULES_FOLDER / "Moved.cs")
        passed, lines = self.check()
        self.assertTrue(passed, lines)
        self.assertIn("Moved.cs", self.files)
        self.assertNotIn("Rules.cs", self.files)

    def test_should_fail_when_old_tests_do_not_compile(self):
        self.write("Rules.cs", "syntax error")
        passed, lines = self.check()
        self.assertFalse(passed)
        self.assertEqual(lines[1:], [f"{RULES_FOLDER}Rules.cs(1,1): error CS1002: ; expected"])

    def test_should_fail_when_project_leaves_out_the_old_tests(self):
        self.write("Tests.csproj", '<Compile Remove="RulesTests.cs" />')
        passed, lines = self.check()
        self.assertFalse(passed)
        self.assertEqual(lines[1:], ["T.Should_Detect_Alpha", "T.Should_Detect_Beta"])

    def test_should_accept_fix_when_old_test_failed_with_old_rules(self):
        self.write("Rules.cs", "Alpha\n")
        self.commit()
        self.write("Rules.cs", "Alpha\nBeta\n")
        self.assertEqual(self.check(), (True, ["1 tests of the last commit pass with the new rules"]))

    def test_should_fail_when_no_old_test_passes_with_old_rules(self):
        self.write("Rules.cs", "syntax error")
        self.commit()
        self.write("Rules.cs", "Alpha\nBeta\n")
        passed, lines = self.check()
        self.assertFalse(passed)
        self.assertIn("No test of the last commit passes", lines[0])

    def test_should_pass_without_dotnet_when_folder_is_not_in_last_commit(self):
        self.git("rm", "-r", "-q", "--cached", RULES_FOLDER)
        self.git("commit", "-q", "-m", "no rules")
        passed, lines = self.check()
        self.assertTrue(passed)
        self.assertIn("nothing to compare", lines[0])
        self.assertEqual(self.trees, [])

    def test_should_remove_copy_when_command_is_interrupted(self):
        self.dotnet_test = lambda _: (_ for _ in ()).throw(KeyboardInterrupt)
        with self.assertRaises(KeyboardInterrupt):
            self.check()
        self.assertEqual(len(self.trees), 1)

    def test_should_fail_when_git_fails(self):
        passed, lines = rules_check.check(self.root, lambda command, _: (128, "fatal: broken"))
        self.assertFalse(passed)
        self.assertEqual(lines, ["git ls-tree failed: fatal: broken"])


if __name__ == "__main__":
    unittest.main()
