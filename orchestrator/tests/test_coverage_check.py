import contextlib
import io
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import coverage_check


def hits(covered: int, total: int) -> dict[int, int]:
    return {number: int(number <= covered) for number in range(1, total + 1)}


class CoverageCheckTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()
        self.results = self.root / "TestResults"
        self.results.mkdir()

    def write_report(self, project: str, files: dict[str, dict[int, int]], sources=("/",), absolute=True):
        """Write a report; by default file names are relative to `/`, as Coverlet does."""
        prefix = f"{self.root.as_posix().lstrip('/')}/" if absolute else ""
        classes = "".join(
            f'<class name="C" filename="{prefix}{name}"><methods /><lines>'
            + "".join(f'<line number="{number}" hits="{count}" />' for number, count in lines.items())
            + "</lines></class>"
            for name, lines in files.items()
        )
        source_elements = "".join(f"<source>{source}</source>" for source in sources)
        report = self.results / project / coverage_check.REPORT_NAME
        report.parent.mkdir()
        report.write_text(
            f"<coverage><sources>{source_elements}</sources><packages><package><classes>"
            f"{classes}</classes></package></packages></coverage>",
            encoding="utf-8",
        )

    def run_main(self) -> tuple[int, str]:
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            code = coverage_check.main([str(self.results), "--root", str(self.root)])
        return code, output.getvalue()

    def test_should_union_lines_when_projects_cover_different_lines(self):
        # Each project covers 50%; together they cover every line.
        self.write_report("a", {"src/A.cs": {1: 1, 2: 0}})
        self.write_report("b", {"src/A.cs": {1: 0, 2: 3}})
        code, output = self.run_main()
        self.assertEqual(code, 0)
        self.assertIn("src/: 100.0% (2/2 lines)", output)

    def test_should_union_lines_when_classes_share_a_file(self):
        self.write_report("a", {"src/A.cs": {1: 1}, "src/./A.cs": {1: 0, 2: 1}})
        self.assertIn("(2/2 lines)", self.run_main()[1])

    def test_should_apply_threshold_to_src(self):
        for covered, expected in ((80, 0), (79, 1)):
            with self.subTest(covered=covered):
                self.write_report(str(covered), {f"src/{covered}.cs": hits(covered, 100)})
                self.assertEqual(self.run_main()[0], expected)
                (self.results / str(covered) / coverage_check.REPORT_NAME).unlink()

    def test_should_apply_threshold_to_samples(self):
        for covered, expected in ((70, 0), (69, 1)):
            with self.subTest(covered=covered):
                self.write_report(str(covered), {f"samples/{covered}.cs": hits(covered, 100)})
                self.assertEqual(self.run_main()[0], expected)
                (self.results / str(covered) / coverage_check.REPORT_NAME).unlink()

    def test_should_not_show_threshold_as_reached_when_just_below(self):
        self.write_report("a", {"src/A.cs": hits(7999, 10000)})
        code, output = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("src/: 79.9%", output)

    def test_should_pass_when_folder_has_no_coverable_lines(self):
        self.write_report("a", {"src/A.cs": {1: 1}})
        code, output = self.run_main()
        self.assertEqual(code, 0)
        self.assertIn("samples/: no coverable lines", output)

    def test_should_fail_when_no_report_exists(self):
        code, output = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("No coverage.cobertura.xml found", output)

    def test_should_fail_when_report_is_malformed(self):
        (self.results / coverage_check.REPORT_NAME).write_text("<coverage>", encoding="utf-8")
        code, output = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("Invalid coverage report", output)

    def test_should_ignore_tests_generated_and_external_files(self):
        self.write_report(
            "a",
            {
                "src/A.cs": {1: 1},
                "src/M/obj/Debug/G.cs": {1: 0},
                "tests/T.cs": {1: 0},
                "../src/External.cs": {1: 0},
            },
        )
        code, output = self.run_main()
        self.assertEqual(code, 0)
        self.assertIn("src/: 100.0% (1/1 lines)", output)

    def test_should_resolve_file_against_the_source_that_contains_it(self):
        second = self.root / "src" / "Second"
        second.mkdir(parents=True)
        (second / "B.cs").touch()
        self.write_report(
            "a", {"B.cs": {1: 0}}, sources=(f"{self.root}/src/First/", f"{second}/"), absolute=False
        )
        self.assertIn("src/Second/B.cs", self.run_main()[1])

    def test_should_list_ten_worst_files_when_failing(self):
        files = {f"src/F{count:02}.cs": hits(0, count) for count in range(1, 13)}
        self.write_report("a", {**files, "samples/S.cs": hits(70, 100)})
        code, output = self.run_main()
        self.assertEqual(code, 1)
        self.assertIn("src/: 0.0%", output)
        self.assertIn("samples/: 70.0%", output)
        listed = [line.split()[1] for line in output.splitlines() if line.startswith("  ")]
        self.assertEqual(listed, [f"src/F{count:02}.cs" for count in range(12, 2, -1)])


if __name__ == "__main__":
    unittest.main()
