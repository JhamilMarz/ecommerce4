"""Check the ASVS requirement table and count its states. Standard library only.

Usage: python3 orchestrator/asvs.py
"""

import json
import re
import subprocess
import sys
from pathlib import Path
from typing import NamedTuple

REPOSITORY_ROOT = Path(__file__).resolve().parent.parent
TABLE = "docs/security/asvs"
CHAPTERS = "V*.md"
STATES = ("open", "planned", "proven", "decision", "not-applicable")
COLUMNS = 5  # Id, Level, Requirement, State, Proof

CELL_SEPARATOR = re.compile(r"(?<!\\)\|")
HEADER = re.compile(r"^\|\s*(Id\s*\||:?-{3})")
PLAN_ID = re.compile(r"\b(?:E\d{2}(?:-T\d{3})?|C-\d{3})\b")


class Row(NamedTuple):
    file: str  # Relative to the repository root.
    cells: tuple[str, ...]

    @property
    def id(self) -> str:
        return self.cells[0] if self.cells and self.cells[0] else "(no id)"


def _rows(file: str, text: str) -> list[Row]:
    """Every table line except the header; a line with too few or too many columns is returned as it is."""
    rows = []
    for line in text.splitlines():
        line = line.strip()
        if line.startswith("|") and not HEADER.match(line):
            cells = CELL_SEPARATOR.split(line.removeprefix("|").removesuffix("|"))
            rows.append(Row(file, tuple(cell.strip() for cell in cells)))
    return rows


def read_table(root: Path) -> list[Row]:
    rows = []
    for path in sorted((root / TABLE).glob(CHAPTERS)):
        rows.extend(_rows(path.relative_to(root).as_posix(), path.read_text(encoding="utf-8", errors="replace")))
    return rows


def _git(root: Path, *arguments: str, check: bool = True) -> subprocess.CompletedProcess:
    return subprocess.run(
        ["git", *arguments],
        cwd=root,
        stdin=subprocess.DEVNULL,
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        check=check,
        # As in `checks.py`: a Ctrl+C that only asks `run.py` to stop later must not kill git.
        start_new_session=True,
    )


def read_head_table(root: Path) -> list[Row]:
    """The table of the last commit; empty outside a git repository or before the first commit."""
    if _git(root, "rev-parse", "--verify", "--quiet", "HEAD", check=False).returncode != 0:
        return []
    names = _git(root, "ls-tree", "--name-only", "-z", "HEAD", "--", f"{TABLE}/").stdout.split("\0")
    rows = []
    for name in names:
        if Path(name).match(CHAPTERS):
            rows.extend(_rows(name, _git(root, "show", f"HEAD:./{name}").stdout))
    return rows


def _plan_ids(root: Path) -> set[str]:
    ids = set()
    roadmap = root / "docs" / "roadmap.md"
    if roadmap.is_file():
        ids.update(PLAN_ID.findall(roadmap.read_text(encoding="utf-8")))
    index = root / "backlog" / "index.json"
    if index.is_file():
        ids.update(task["id"] for task in json.loads(index.read_text(encoding="utf-8")).get("tasks", []))
    return ids


def _is_repository_file(root: Path, name: str) -> bool:
    path = Path(name)
    return not path.is_absolute() and ".." not in path.parts and (root / path).is_file()


def _proof_problems(root: Path, state: str, proof: str, plan_ids: set[str]) -> list[str]:
    entries = [entry for entry in (part.strip().strip("`") for part in proof.split(";")) if entry]
    if state in ("proven", "decision"):
        if not entries:
            return [f"state {state} needs the path of its proof"]
        # Every path, not only one: a proof that names a deleted test is worse than none.
        return [f"proof path does not exist: {entry}" for entry in entries if not _is_repository_file(root, entry)]
    if state == "planned":
        if not entries:
            return ["state planned needs an epic or task id"]
        return [f"unknown epic or task id: {entry}" for entry in entries if entry not in plan_ids]
    if state == "not-applicable" and not entries:
        return ["state not-applicable needs a reason"]
    return []


def check(root: Path) -> tuple[bool, list[str]]:
    """Fail when a row of `HEAD` is gone or edited, or a row has a state its proof does not support."""
    rows = read_table(root)
    head = {row.id: row for row in read_head_table(root) if len(row.cells) == COLUMNS}
    plan_ids = _plan_ids(root)
    findings = []
    seen: set[str] = set()
    for row in rows:
        name = f"{row.file}: {row.id}"
        if row.id in seen:
            findings.append(f"{name}: repeated id")
        seen.add(row.id)
        if len(row.cells) != COLUMNS:
            findings.append(f"{name}: {len(row.cells)} columns, expected {COLUMNS}")
            continue
        _, level, requirement, state, proof = row.cells
        if before := head.get(row.id):
            if level != before.cells[1]:
                findings.append(f"{name}: level changed")
            if requirement != before.cells[2]:
                findings.append(f"{name}: requirement text changed")
        if state not in STATES:
            findings.append(f"{name}: unknown state '{state}'")
            continue
        findings.extend(f"{name}: {problem}" for problem in _proof_problems(root, state, proof, plan_ids))
    findings.extend(f"{row.file}: {id_}: id removed" for id_, row in head.items() if id_ not in seen)
    return not findings, findings


def count_states(root: Path) -> dict[str, dict[str, int]]:
    """Rows of each known state per chapter."""
    counts: dict[str, dict[str, int]] = {}
    for row in read_table(root):
        chapter = counts.setdefault(Path(row.file).stem, dict.fromkeys(STATES, 0))
        if len(row.cells) == COLUMNS and row.cells[3] in chapter:
            chapter[row.cells[3]] += 1
    return counts


def main(root: Path = REPOSITORY_ROOT) -> int:
    for chapter, states in count_states(root).items():
        print(f"{chapter}: " + ", ".join(f"{state} {count}" for state, count in states.items()))
    passed, findings = check(root)
    for finding in findings:
        print(finding)
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
