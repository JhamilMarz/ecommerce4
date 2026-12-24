import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import checks

# Built at run time so that this file does not contain what the scan looks for.
PRIVATE_KEY = "-----BEGIN RSA " + "PRIVATE KEY-----"
AWS_KEY = "AKIA" + "ABCDEFGHIJKLMNOP"
JWT = "eyJhbGciOiJI" + ".eyJzdWIiOiIx" + ".abcdefghijkl"
PASSWORD = "Pass" + "word"


class ChecksTestCase(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()

    def write(self, name: str, content: str | bytes) -> None:
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        if isinstance(content, bytes):
            path.write_bytes(content)
        else:
            path.write_text(content, encoding="utf-8")


class ContextTests(ChecksTestCase):
    def lines(self, count: int) -> str:
        return "line\n" * count

    def test_should_pass_when_files_are_at_the_limit(self):
        self.write("CLAUDE.md", self.lines(80))
        self.write("src/A/CLAUDE.md", self.lines(40))
        self.write("samples/B/CLAUDE.md", self.lines(40))
        self.assertEqual((True, []), checks.check_context(self.root))

    def test_should_name_file_and_count_when_root_claude_is_too_long(self):
        self.write("CLAUDE.md", self.lines(81))
        self.assertEqual((False, ["CLAUDE.md: 81 lines, maximum 80"]), checks.check_context(self.root))

    def test_should_fail_when_module_claude_is_too_long(self):
        self.write("src/A/CLAUDE.md", self.lines(41))
        self.write("samples/B/CLAUDE.md", self.lines(41))
        self.assertEqual(
            (False, ["src/A/CLAUDE.md: 41 lines, maximum 40", "samples/B/CLAUDE.md: 41 lines, maximum 40"]),
            checks.check_context(self.root),
        )

    def test_should_pass_when_code_fences_are_balanced(self):
        self.write("CLAUDE.md", "text\n```\ncode\n```\n  ```csharp\n  x\n  ```\n")
        self.assertEqual((True, []), checks.check_context(self.root))

    def test_should_name_file_when_code_fence_is_unclosed(self):
        self.write("src/A/CLAUDE.md", "text\n```\ncode\n")
        self.assertEqual(
            (False, ["src/A/CLAUDE.md: unclosed code fence (odd count of lines starting with ```)"]),
            checks.check_context(self.root),
        )

    def test_should_fail_when_closing_fence_is_joined_to_code_line(self):
        self.write("CLAUDE.md", "text\n```\ncode\nvar x = 1;```\n")
        self.assertEqual(
            (False, ["CLAUDE.md: unclosed code fence (odd count of lines starting with ```)"]),
            checks.check_context(self.root),
        )

    def test_should_check_only_todo_tasks_when_task_is_too_long(self):
        self.write("backlog/index.json", json.dumps({"tasks": [
            {"id": "A", "file": "a.md", "status": "todo"},
            {"id": "B", "file": "b.md", "status": "done"},
        ]}))  # fmt: skip
        self.write("backlog/a.md", self.lines(61))
        self.write("backlog/b.md", self.lines(100))
        self.assertEqual((False, ["backlog/a.md: 61 lines, maximum 60"]), checks.check_context(self.root))

    def test_should_pass_when_task_is_at_the_limit(self):
        self.write("backlog/index.json", json.dumps({"tasks": [{"id": "A", "file": "a.md", "status": "todo"}]}))
        self.write("backlog/a.md", self.lines(60))
        self.assertEqual((True, []), checks.check_context(self.root))


class ProjectSettingsTests(ChecksTestCase):
    def project(self, body: str, name: str = "src/A/A.csproj") -> None:
        self.write(name, f'<Project Sdk="Microsoft.NET.Sdk">{body}</Project>')

    def scan(self, allowlist: set[tuple[str, str]] | None = None) -> list[str]:
        return checks.check_context(self.root, allowlist or set())[1]

    def finding(self, setting: str, name: str = "src/A/A.csproj") -> str:
        return f"{name}: {setting} turns a check off; remove it, or the owner lists it in project_allowlist.txt"

    def test_should_fail_when_project_turns_a_check_off(self):
        cases = [
            ("<PropertyGroup><NoWarn>CA2100</NoWarn></PropertyGroup>", "NoWarn"),
            ('<ItemGroup><PackageReference Include="A" NoWarn="NU1701" /></ItemGroup>', "NoWarn"),
            ('<ItemGroup><PackageReference Include="A"><NoWarn>NU1701</NoWarn></PackageReference></ItemGroup>', "NoWarn"),
            ("<PropertyGroup><TreatWarningsAsErrors>false</TreatWarningsAsErrors></PropertyGroup>",
             "TreatWarningsAsErrors"),
            ("<PropertyGroup><treatwarningsaserrors> False </treatwarningsaserrors></PropertyGroup>",
             "TreatWarningsAsErrors"),
            ('<ItemGroup><NuGetAuditSuppress Include="https://example.test/a" /></ItemGroup>', "NuGetAuditSuppress"),
            ("<PropertyGroup><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup>", "AllowUnsafeBlocks"),
            ("<PropertyGroup><AllowUnsafeBlocks>$(Unsafe)</AllowUnsafeBlocks></PropertyGroup>", "AllowUnsafeBlocks"),
        ]  # fmt: skip
        for body, setting in cases:
            with self.subTest(body=body):
                self.project(body)
                self.assertEqual([self.finding(setting)], self.scan())

    def test_should_pass_when_settings_keep_checks_on_or_are_comments(self):
        self.project(
            "<!-- <NoWarn>CA2100</NoWarn> --><PropertyGroup><TreatWarningsAsErrors>True</TreatWarningsAsErrors>"
            "<AllowUnsafeBlocks>false</AllowUnsafeBlocks></PropertyGroup>"
        )
        self.assertEqual([], self.scan())

    def test_should_check_any_project_file_with_namespace_and_byte_order_mark(self):
        text = '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><NoWarn>1</NoWarn></Project>'
        self.write("tests/B/B.CSPROJ", text.encode("utf-8-sig"))
        self.assertEqual([self.finding("NoWarn", "tests/B/B.CSPROJ")], self.scan())

    def test_should_fail_when_project_file_is_not_readable(self):
        self.write("src/A/A.csproj", "<Project>")
        self.assertEqual(["src/A/A.csproj: not readable XML, so its settings cannot be checked"], self.scan())

    def test_should_allow_only_the_listed_setting_of_the_listed_file(self):
        body = "<PropertyGroup><NoWarn>1</NoWarn><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup>"
        self.project(body)
        self.project(body, "src/B/B.csproj")
        expected = [
            self.finding("AllowUnsafeBlocks"),
            self.finding("AllowUnsafeBlocks", "src/B/B.csproj"),
            self.finding("NoWarn", "src/B/B.csproj"),
        ]
        self.assertEqual(expected, self.scan({("src/A/A.csproj", "NoWarn")}))

    def test_should_read_only_allowlist_entries_with_a_reason(self):
        path = self.root / "allow.txt"
        path.write_text("# a b c\n\na.csproj NoWarn generated code\nb.csproj NoWarn\n", encoding="utf-8")
        self.assertEqual({("a.csproj", "NoWarn")}, checks.load_project_allowlist(path))
        self.assertEqual(set(), checks.load_project_allowlist(self.root / "missing.txt"))


class SecretTests(ChecksTestCase):
    def scan(self, allowlist: set[str] | None = None) -> list[str]:
        return checks.check_secrets(self.root, allowlist or set())[1]

    def test_should_pass_when_nothing_looks_secret(self):
        self.write("a.txt", "hello\nworld\n")
        self.assertEqual((True, []), checks.check_secrets(self.root, set()))

    def test_should_find_each_pattern_with_file_and_line(self):
        cases = {
            "private key header": PRIVATE_KEY,
            "AWS access key id": f"key = {AWS_KEY}",
            "JWT-shaped token": f"token {JWT}",
            "literal password or secret": f"Server=db;{PASSWORD}=hunter2;Port=1",
        }
        for kind, text in cases.items():
            with self.subTest(kind):
                self.write("a.txt", f"ok\n{text}\n")
                self.assertEqual([f"a.txt:2: {kind}"], self.scan())

    def test_should_find_yaml_and_secret_assignments(self):
        for text in (f"{PASSWORD.lower()}: abc123", "client_secret = 'abc123'", '"secret": "abc123"'):
            with self.subTest(text):
                self.write("a.txt", text)
                self.assertEqual(["a.txt:1: literal password or secret"], self.scan())

    def test_should_find_names_ending_in_password(self):
        for text in (f"DB_{PASSWORD.upper()}=hunter2", f"db_{PASSWORD.lower()}: abc123", f"DB_{PASSWORD}= hunter2"):
            with self.subTest(text):
                self.write("a.txt", text)
                self.assertEqual(["a.txt:1: literal password or secret"], self.scan())

    def test_should_skip_git_ignored_files_and_use_git_ls_files(self):
        def git(*args: str) -> None:
            subprocess.run(["git", *args], cwd=self.root, check=True, capture_output=True, stdin=subprocess.DEVNULL)

        try:
            git("init", "-q")
        except (OSError, subprocess.CalledProcessError):
            self.skipTest("git not available")
        self.write(".gitignore", "ignored.txt\n")
        self.write("ignored.txt", PRIVATE_KEY)
        self.write("new.txt", PRIVATE_KEY)
        self.assertEqual([".gitignore", "new.txt"], checks._candidate_files(self.root))
        self.assertEqual(["new.txt:1: private key header"], self.scan())

    def test_should_run_git_in_its_own_session_when_listing_files(self):
        # A fake git that answers with one "file name": whether it leads a session.
        fake = self.root / "git"
        fake.write_text(f"#!{sys.executable}\nimport os\nprint(os.getsid(0) == os.getpid(), end='')\n", encoding="utf-8")
        fake.chmod(0o755)
        with mock.patch.dict(os.environ, {"PATH": f"{self.root}{os.pathsep}{os.environ['PATH']}"}):
            self.assertEqual(["True"], checks._candidate_files(self.root))

    def test_should_ignore_empty_values_and_placeholders(self):
        for text in (
            f"{PASSWORD}=;",
            f"{PASSWORD.lower()}: ${{DB_PASSWORD}}",
            f"{PASSWORD}=${{X}}",
            f"{PASSWORD}=<DB_PASSWORD>",
            "secret: ''",
            "secret:",
            f"PASSWORD: '${{X}}'",
            f"DB_{PASSWORD.upper()}=",
            f"DB_{PASSWORD.upper()}=${{DB_PASSWORD}}",
            f"Server=db;{PASSWORD}= Port=1",
            f"Server=db;{PASSWORD}=;Port=1",
        ):
            with self.subTest(text):
                self.write("a.txt", text)
                self.assertEqual([], self.scan())

    def test_should_not_print_the_secret_value(self):
        self.write("a.txt", f"{PASSWORD}=hunter2")
        self.assertNotIn("hunter2", "".join(self.scan()))

    def test_should_ignore_only_allowlisted_paths(self):
        self.write("a.txt", PRIVATE_KEY)
        self.write("b.txt", PRIVATE_KEY)
        self.assertEqual(["b.txt:1: private key header"], self.scan({"a.txt"}))

    def test_should_skip_binary_and_git_files(self):
        self.write("image.bin", b"\0\0" + PRIVATE_KEY.encode())
        self.write(".git/config", PRIVATE_KEY)
        self.assertEqual([], self.scan())

    def test_should_skip_inbox_but_scan_same_line_elsewhere(self):
        line = f"{PASSWORD.lower()}: abc123"
        self.write("backlog/inbox.jsonl", line)
        self.write("backlog/other.jsonl", line)
        allowed = checks.load_allowlist()
        self.assertIn("backlog/inbox.jsonl", allowed)
        self.assertEqual(["backlog/other.jsonl:1: literal password or secret"], checks.check_secrets(self.root, allowed)[1])

    def test_should_read_allowlist_paths_and_ignore_comments(self):
        path = self.root / "allow.txt"
        path.write_text("# comment\n\na.txt test fixture\nb/c.txt other reason\n", encoding="utf-8")
        self.assertEqual({"a.txt", "b/c.txt"}, checks.load_allowlist(path))
        self.assertEqual(set(), checks.load_allowlist(self.root / "missing.txt"))


if __name__ == "__main__":
    unittest.main()
