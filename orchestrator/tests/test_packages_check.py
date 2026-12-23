import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import packages_check

ADVISORY = "https://github.com/advisories/GHSA-test"
EXPRESSION = '<license type="expression">{}</license>'


def scan(packages: str = "topLevelPackages", severity: str | None = None, problems: list | None = None) -> str:
    """The JSON of `dotnet list package`; a project without findings has no `frameworks`."""
    project: dict = {"path": "src/A/A.csproj"}
    if severity:
        vulnerability = {"severity": severity, "advisoryurl": ADVISORY}
        package = {"id": "Bad.Package", "resolvedVersion": "1.2.3", "vulnerabilities": [vulnerability]}
        project["frameworks"] = [{"framework": "net10.0", packages: [package]}]
    return json.dumps({"version": 1, "projects": [project]} | ({"problems": problems} if problems else {}))


class FakeRunner:
    def __init__(self, scan_output: str = scan(), scan_code: int = 0, changed: str = " M Directory.Packages.props"):
        self.answers = {"git": (0, changed), "dotnet": (scan_code, scan_output)}
        self.commands: list[list[str]] = []

    def __call__(self, command: list[str], directory: Path) -> tuple[int, str]:
        self.commands.append(command)
        return self.answers[command[0]]

    @property
    def scanned(self) -> bool:
        return packages_check.VULNERABLE_COMMAND in self.commands


class PackagesCheckTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.libraries: dict = {"Platform.A/1.0.0": {"type": "project", "path": "../A.csproj"}}
        self.write(packages_check.SOLUTION, '<Solution><Project Path="src/A/A.csproj" /></Solution>')
        self.write_assets()

    def write(self, path: str, text: str) -> None:
        file = self.root / path
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(text, encoding="utf-8")

    def write_assets(self) -> None:
        folders = {str(self.root / "empty"): {}, str(self.root / "packages"): {}}
        self.write("src/A/obj/project.assets.json", json.dumps({"libraries": self.libraries, "packageFolders": folders}))

    def add_package(self, name: str, license_element: str) -> None:
        path = f"{name.lower()}/1.0.0"
        self.libraries[f"{name}/1.0.0"] = {"type": "package", "path": path}
        self.write_assets()
        self.write(
            f"packages/{path}/{name.lower()}.nuspec",
            f'<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">'
            f"<metadata>{license_element}</metadata></package>",
        )

    def check(self, runner: FakeRunner, ci: bool = False) -> tuple[bool, list[str]]:
        return packages_check.check(runner, self.root, ci)

    def test_should_pass_without_output_when_nothing_is_found(self):
        self.add_package("Good.Package", EXPRESSION.format("MIT"))
        self.assertEqual((True, []), self.check(FakeRunner()))

    def test_should_name_package_version_severity_and_advisory_when_vulnerable(self):
        for packages in ("topLevelPackages", "transitivePackages"):
            for severity in ("Low", "Critical"):
                with self.subTest(packages=packages, severity=severity):
                    self.assertEqual(
                        (False, [f"Bad.Package 1.2.3: {severity} vulnerability, {ADVISORY}"]),
                        self.check(FakeRunner(scan(packages, severity))),
                    )

    def test_should_scan_only_in_ci_or_when_package_files_changed(self):
        for changed, ci, expected in (("", False, False), ("", True, True), ("?? src/B/B.csproj", False, True)):
            with self.subTest(changed=changed, ci=ci):
                runner = FakeRunner(changed=changed)
                self.assertTrue(self.check(runner, ci)[0])
                self.assertEqual(expected, runner.scanned)

    def test_should_report_that_the_check_did_not_run_and_fail_only_in_ci(self):
        no_data = [{"level": "warning", "text": "warning NU1900: no vulnerability data"}]
        cases = {
            "command failure": FakeRunner("error: cannot load\nmore", 1),
            "not json": FakeRunner("noise"),
            "error problem": FakeRunner(scan(problems=[{"level": "error", "text": "no network"}])),
            "no data": FakeRunner(scan(problems=no_data)),
            "no project": FakeRunner('{"projects": []}'),
        }
        for name, runner in cases.items():
            for ci in (False, True):
                with self.subTest(name, ci=ci):
                    passed, lines = self.check(runner, ci)
                    self.assertEqual(not ci, passed)
                    self.assertEqual(1, len(lines))
                    self.assertTrue(lines[0].startswith("the vulnerability check did not run: "), lines[0])
                    self.assertNotIn("\n", lines[0])

    def test_should_fail_when_license_expression_is_not_allowed(self):
        for name, expression in (("Gpl", "GPL-3.0-only"), ("Dual", "MIT OR GPL-3.0-only")):
            self.add_package(name, EXPRESSION.format(expression))
        for name, expression in (("Bsd", "BSD-3-Clause"), ("Both", "(MIT OR Apache-2.0)")):
            self.add_package(name, EXPRESSION.format(expression))
        self.assertEqual(
            (
                False,
                [
                    "Dual 1.0.0: license MIT OR GPL-3.0-only is not allowed",
                    "Gpl 1.0.0: license GPL-3.0-only is not allowed",
                ],
            ),
            self.check(FakeRunner()),
        )

    def test_should_require_allowlist_when_package_has_no_expression(self):
        self.add_package("With.File", '<license type="file">LICENSE</license>')
        self.add_package("With.Url", "<licenseUrl>https://example.test</licenseUrl>")
        self.write(packages_check.ALLOWLIST, "# comment\nWith.File MIT in its file\n")
        passed, lines = self.check(FakeRunner())
        self.assertFalse(passed)
        self.assertEqual([f"With.Url 1.0.0: no license expression and not in {packages_check.ALLOWLIST}"], lines)

    def test_should_fail_when_allowlist_line_has_no_reason(self):
        self.write(packages_check.ALLOWLIST, "With.File\n")
        self.assertEqual(
            (False, [f"{packages_check.ALLOWLIST}: With.File has no reason"]), self.check(FakeRunner())
        )

    def test_should_fail_when_packages_cannot_be_read(self):
        self.libraries["Gone/1.0.0"] = {"type": "package", "path": "gone/1.0.0"}
        self.write_assets()
        self.assertIn("Gone 1.0.0: not in the package folder", self.check(FakeRunner())[1][0])
        (self.root / "src/A/obj/project.assets.json").unlink()
        passed, lines = self.check(FakeRunner())
        self.assertFalse(passed)
        self.assertTrue(lines[0].startswith("Cannot read the resolved packages: "), lines[0])


if __name__ == "__main__":
    unittest.main()
