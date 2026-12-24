"""Check the ASVS requirement table and count its states. Standard library only.

Usage: python3 orchestrator/asvs.py [BASE]

BASE is the commit before a push, or the base of a pull request: then every commit since BASE is checked too.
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


def _table_at(root: Path, commit: str) -> list[Row]:
    names = _git(root, "ls-tree", "--name-only", "-z", commit, "--", f"{TABLE}/").stdout.split("\0")
    rows = []
    for name in names:
        if Path(name).match(CHAPTERS):
            rows.extend(_rows(name, _git(root, "show", f"{commit}:./{name}").stdout))
    return rows


def _is_commit(root: Path, name: str) -> bool:
    arguments = ("rev-parse", "--verify", "--quiet", "--end-of-options", f"{name}^{{commit}}")
    return _git(root, *arguments, check=False).returncode == 0


def read_head_table(root: Path) -> list[Row]:
    """The table of the last commit; empty outside a git repository or before the first commit."""
    return _table_at(root, "HEAD") if _is_commit(root, "HEAD") else []


def _by_id(rows: list[Row]) -> dict[str, Row]:
    """The rows that are protected from then on: a malformed line is not one."""
    return {row.id: row for row in rows if len(row.cells) == COLUMNS}


def _edits(row: Row, before: Row) -> list[str]:
    edits = []
    if row.cells[1] != before.cells[1]:
        edits.append("level changed")
    if row.cells[2] != before.cells[2]:
        edits.append("requirement text changed")
    return edits


def _commit_findings(root: Path, commit: str, parents: list[str]) -> list[str]:
    """Rows that one commit removes or edits. A merge may keep the version of any of its parents."""
    if parents and all(
        _git(root, "diff", "--quiet", parent, commit, "--", TABLE, check=False).returncode == 0 for parent in parents
    ):
        return []
    after = {row.id: row for row in _table_at(root, commit)}
    versions: dict[str, list[Row]] = {}
    for parent in parents:
        for id_, row in _by_id(_table_at(root, parent)).items():
            versions.setdefault(id_, []).append(row)
    findings = []
    for id_, before in versions.items():
        row = after.get(id_)
        if row is None:
            findings.append(f"{commit[:12]}: {before[0].file}: {id_}: id removed")
            continue
        if len(row.cells) != COLUMNS:
            edits = [f"{len(row.cells)} columns, expected {COLUMNS}"]
        else:
            differences = [_edits(row, version) for version in before]
            edits = differences[0] if all(differences) else []
        findings.extend(f"{commit[:12]}: {row.file}: {id_}: {edit}" for edit in edits)
    return findings


def _history_findings(root: Path, base: str) -> tuple[dict[str, Row], list[str]]:
    """The protected rows of `base`, and what each commit after it removes or edits."""
    # A push that creates the branch has only zeros as the commit before it: check the whole history.
    created = base != "" and set(base) == {"0"}
    # Fail closed: a shallow clone or a forced push can leave the base out.
    if not created and not _is_commit(root, base):
        return {}, [f"base commit '{base}' is not in the repository, so its commits cannot be checked"]
    commits = _git(root, "rev-list", "--reverse", "--parents", "HEAD" if created else f"{base}..HEAD").stdout
    findings = []
    for line in commits.splitlines():
        commit, *parents = line.split()
        findings.extend(_commit_findings(root, commit, parents))
    return {} if created else _by_id(_table_at(root, base)), findings


def _plan_ids(root: Path) -> set[str]:
    ids = set()
    roadmap = root / "docs" / "roadmap.md"
    if roadmap.is_file():
        ids.update(PLAN_ID.findall(roadmap.read_text(encoding="utf-8")))
    index = root / "backlog" / "index.json"
    if index.is_file():
        ids.update(task["id"] for task in json.loads(index.read_text(encoding="utf-8")).get("tasks", []))
    return ids


def _committable_files(root: Path) -> set[str] | None:
    """Tracked files and new files that are not ignored; None outside a git repository."""
    listing = _git(root, "ls-files", "-z", "--cached", "--others", "--exclude-standard", check=False)
    return set(listing.stdout.split("\0")) if listing.returncode == 0 else None


def _proof_problem(root: Path, name: str, files: set[str] | None) -> str | None:
    path = Path(name)
    if path.is_absolute() or ".." in path.parts or not (root / path).is_file():
        return f"proof path does not exist: {name}"
    # A clean checkout does not have an ignored file.
    if files is not None and path.as_posix() not in files:
        return f"proof path is ignored by git: {name}"
    return None


def _proof_problems(root: Path, state: str, proof: str, plan_ids: set[str], files: set[str] | None) -> list[str]:
    entries = [entry for entry in (part.strip().strip("`") for part in proof.split(";")) if entry]
    if state in ("proven", "decision"):
        if not entries:
            return [f"state {state} needs the path of its proof"]
        # Every path, not only one: a proof that names a deleted test is worse than none.
        return [problem for entry in entries if (problem := _proof_problem(root, entry, files))]
    if state == "planned":
        if not entries:
            return ["state planned needs an epic or task id"]
        return [f"unknown epic or task id: {entry}" for entry in entries if entry not in plan_ids]
    if state == "not-applicable" and not entries:
        return ["state not-applicable needs a reason"]
    return []


def check(root: Path, base: str | None = None) -> tuple[bool, list[str]]:
    """Fail when a row of `HEAD` is gone or edited, or a row has a state its proof does not support.

    With `base`, also fail when a row of `base` or of any commit after it is gone or edited.
    """
    rows = read_table(root)
    head = _by_id(read_head_table(root))
    old, history = ({}, []) if base is None else _history_findings(root, base)
    plan_ids = _plan_ids(root)
    files = _committable_files(root)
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
        state, proof = row.cells[3:]
        edits = [edit for table in (head, old) if (before := table.get(row.id)) for edit in _edits(row, before)]
        findings.extend(f"{name}: {edit}" for edit in dict.fromkeys(edits))
        if state not in STATES:
            findings.append(f"{name}: unknown state '{state}'")
            continue
        findings.extend(f"{name}: {problem}" for problem in _proof_problems(root, state, proof, plan_ids, files))
    findings.extend(f"{row.file}: {id_}: id removed" for id_, row in (old | head).items() if id_ not in seen)
    findings.extend(history)
    return not findings, findings


def count_states(root: Path) -> dict[str, dict[str, int]]:
    """Rows of each known state per chapter."""
    counts: dict[str, dict[str, int]] = {}
    for row in read_table(root):
        chapter = counts.setdefault(Path(row.file).stem, dict.fromkeys(STATES, 0))
        if len(row.cells) == COLUMNS and row.cells[3] in chapter:
            chapter[row.cells[3]] += 1
    return counts


def main(root: Path = REPOSITORY_ROOT, base: str | None = None) -> int:
    for chapter, states in count_states(root).items():
        print(f"{chapter}: " + ", ".join(f"{state} {count}" for state, count in states.items()))
    passed, findings = check(root, base)
    for finding in findings:
        print(finding)
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main(base=sys.argv[1] if len(sys.argv) > 1 else None))
