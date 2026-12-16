"""Merge Cobertura reports and enforce line coverage thresholds per folder.

Usage: python3 orchestrator/coverage_check.py <results directory>
"""

import argparse
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPORT_NAME = "coverage.cobertura.xml"
THRESHOLDS = {"src": 80, "samples": 70}
MAX_FILES_LISTED = 10
REPOSITORY_ROOT = Path(__file__).resolve().parent.parent

# Repository-relative file -> line number -> covered by at least one test project.
Coverage = dict[Path, dict[int, bool]]


def _relative_path(filename: str, sources: list[str], root: Path) -> Path | None:
    """Resolve a Cobertura file name; None when it is outside the repository."""
    # An absolute file name ignores the source it is joined to.
    candidates = [Path(source, filename).resolve() for source in sources or ["/"]]
    inside = [path for path in candidates if path.is_relative_to(root)]
    if not inside:
        return None
    chosen = next((path for path in inside if path.is_file()), inside[0])
    return chosen.relative_to(root)


def merge_reports(reports: list[Path], root: Path) -> Coverage:
    """Union the reports by file and line; keep only folders with a threshold."""
    root = root.resolve()
    merged: Coverage = {}
    for report in reports:
        document = ET.parse(report).getroot()
        sources = [source.text.strip() for source in document.iter("source") if source.text]
        for class_element in document.iter("class"):
            path = _relative_path(class_element.attrib["filename"], sources, root)
            if path is None or path.parts[0] not in THRESHOLDS or "obj" in path.parts:
                continue
            lines = merged.setdefault(path, {})
            for line in class_element.iter("line"):
                number = int(line.attrib["number"])
                lines[number] = lines.get(number, False) or int(line.attrib["hits"]) > 0
    return merged


def evaluate(coverage: Coverage) -> tuple[bool, str]:
    """Compare each folder with its threshold; return the result and a printable report."""
    report: list[str] = []
    failed: set[str] = set()
    for folder, threshold in THRESHOLDS.items():
        hits = [hit for path, lines in coverage.items() if path.parts[0] == folder for hit in lines.values()]
        if not hits:
            report.append(f"{folder}/: no coverable lines")
            continue
        covered, total = sum(hits), len(hits)
        passed = covered * 100 >= threshold * total
        if not passed:
            failed.add(folder)
        # Round down, so that a failing folder never shows its threshold as reached.
        tenths = covered * 1000 // total
        report.append(
            f"{folder}/: {tenths // 10}.{tenths % 10}% ({covered}/{total} lines), "
            f"required {threshold}%: {'ok' if passed else 'FAILED'}"
        )

    if failed:
        uncovered = [
            (list(lines.values()).count(False), path.as_posix())
            for path, lines in coverage.items()
            if path.parts[0] in failed
        ]
        worst = sorted((item for item in uncovered if item[0]), key=lambda item: (-item[0], item[1]))
        report.append("Files with most uncovered lines:")
        report.extend(f"  {count:>5}  {path}" for count, path in worst[:MAX_FILES_LISTED])
    return not failed, "\n".join(report)


def check(results: Path, root: Path = REPOSITORY_ROOT) -> tuple[bool, str]:
    """Check every report under the results directory."""
    reports = sorted(results.rglob(REPORT_NAME))
    if not reports:
        return False, f"No {REPORT_NAME} found under {results}"
    try:
        coverage = merge_reports(reports, root)
    except (ET.ParseError, KeyError, ValueError) as error:
        return False, f"Invalid coverage report: {error!r}"
    return evaluate(coverage)


def main(arguments: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Enforce line coverage thresholds per folder.")
    parser.add_argument("results", type=Path, help=f"directory searched for {REPORT_NAME} files")
    parser.add_argument("--root", type=Path, default=REPOSITORY_ROOT, help="repository root")
    options = parser.parse_args(arguments)
    passed, report = check(options.results, options.root)
    print(report)
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
