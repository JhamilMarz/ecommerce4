"""Read, validate and update the backlog. Format: docs/agent-workflow.md.

Usage: python3 orchestrator/backlog.py validate
"""

import argparse
import graphlib
import json
import os
import re
import sys
from dataclasses import dataclass
from pathlib import Path

BACKLOG = Path(__file__).resolve().parent.parent / "backlog"
INDEX_NAME = "index.json"
INBOX_NAME = "inbox.jsonl"  # Findings of the agents that no triage task has handled yet.
CHANGES_EPIC = "changes"  # Change tasks are not an epic, so they need no triage task.
STATUSES = ("todo", "doing", "approval", "done", "blocked")
MODELS = ("opus", "sonnet", "haiku")
EFFORTS = ("low", "medium", "high", "xhigh")  # Lowest first.
# The architecture rules judge the work of the agents, so only a task that changes nothing else may change them.
RULES_FOLDER = "tests/Platform.Architecture.Tests/"
# Characters that the files of one `**` pattern in `Context` may have: an agent reads them all, and folders grow.
MAX_CONTEXT_PATTERN = 30_000
UNREAD_FOLDERS = frozenset({".git", "__pycache__", "bin", "obj"})  # Version control data and build output.
REQUIRED_FIELDS = ("id", "title", "epic", "model", "commit", "depends_on")
REQUIRED_SECTIONS = ("Goal", "Context", "Allowed paths", "Acceptance criteria", "Verification", "Out of scope")

Fields = dict[str, str | list[str]]


class BacklogError(Exception):
    """The backlog cannot be read or updated as requested."""


@dataclass(frozen=True)
class Task:
    id: str
    title: str
    model: str
    commit: str
    depends_on: list[str]
    allowed_paths: list[str]
    verification: str
    path: Path
    triage: bool = False  # The task that empties the inbox of an epic.
    effort: str | None = None  # Overrides the default effort of the implementer.
    rules: bool = False  # Changes the architecture tests and nothing else.
    fixes: str | None = None  # The blocked task whose blocker this task fixes; the orchestrator writes it.


def _parse_front_matter(lines: list[str]) -> Fields:
    """Parse `key: scalar` and `key: [a, b]` lines; ` #` starts a comment."""
    fields: Fields = {}
    for line in lines:
        key, separator, value = line.partition(":")
        if not separator:
            continue
        value = re.split(r"(?:^|\s)#", value, maxsplit=1)[0].strip()
        if value.startswith("[") and value.endswith("]"):
            fields[key.strip()] = [item.strip() for item in value[1:-1].split(",") if item.strip()]
        else:
            fields[key.strip()] = value
    return fields


def _parse_task(text: str) -> tuple[Fields, dict[str, str]]:
    """Split a task file into front matter fields and section name -> body."""
    lines = text.splitlines()
    fields: Fields = {}
    if lines and lines[0] == "---" and "---" in lines[1:]:
        end = lines.index("---", 1)
        fields = _parse_front_matter(lines[1:end])
        lines = lines[end + 1 :]

    sections: dict[str, list[str]] = {}
    body: list[str] = []
    for line in lines:
        if line.startswith("## "):
            # "Context (read only these)" is the section "Context".
            name = re.sub(r"\s+\(.*\)\s*$", "", line[3:]).strip()
            body = sections.setdefault(name, [])
        else:
            body.append(line)
    return fields, {name: "\n".join(content).strip() for name, content in sections.items()}


def _split_patterns(line: str) -> list[str]:
    """Split a pattern line at commas, without the notes in parentheses."""
    line = re.sub(r"\s+\([^()]*\)(?=\s*(?:,|$))", "", line)
    return [pattern.strip() for pattern in line.split(",") if pattern.strip()]


def _allowed_patterns(section: str) -> list[str]:
    items = [line.strip()[2:] for line in section.splitlines() if line.strip().startswith("- ")]
    return [pattern for item in items for pattern in _split_patterns(item)]


def _task_problems(fields: Fields, sections: dict[str, str]) -> list[str]:
    problems = [f"missing field '{name}'" for name in REQUIRED_FIELDS if name not in fields or fields[name] == ""]
    for name in REQUIRED_FIELDS:
        expected = list if name == "depends_on" else str
        if fields.get(name, "") != "" and not isinstance(fields[name], expected):
            problems.append(f"field '{name}' must be a {'list' if expected is list else 'scalar'}")
    if fields.get("model") and fields["model"] not in MODELS:
        problems.append(f"unknown model '{fields['model']}'")
    problems += [
        f"field '{name}' must be true or false"
        for name in ("triage", "rules")
        if name in fields and fields[name] not in ("true", "false")
    ]
    if "fixes" in fields and (not fields["fixes"] or not isinstance(fields["fixes"], str)):
        problems.append("field 'fixes' must be one task id")
    if "effort" in fields and fields["effort"] not in EFFORTS:
        problems.append(f"field 'effort' must be one of {', '.join(EFFORTS)}")
    problems += [f"missing section '{name}'" for name in REQUIRED_SECTIONS if not sections.get(name)]
    if sections.get("Allowed paths") and not _allowed_patterns(sections["Allowed paths"]):
        problems.append("section 'Allowed paths' has no '- <path>' lines")
    return problems


def _read_task(path: Path) -> tuple[Fields, dict[str, str]]:
    try:
        return _parse_task(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        raise BacklogError(f"missing file {path.name}") from None
    except (OSError, UnicodeDecodeError) as error:
        raise BacklogError(f"cannot read {path.name}: {error}") from error


def load_task(path: Path) -> Task:
    """Load one task file; raise BacklogError when it is not valid."""
    fields, sections = _read_task(path)
    problems = _task_problems(fields, sections)
    if problems:
        raise BacklogError(f"{path.name}: {'; '.join(problems)}")
    return Task(
        id=fields["id"],
        title=fields["title"],
        model=fields["model"],
        commit=fields["commit"],
        depends_on=fields["depends_on"],
        allowed_paths=_allowed_patterns(sections["Allowed paths"]),
        verification=sections["Verification"],
        path=path,
        triage=fields.get("triage") == "true",
        effort=fields.get("effort"),
        rules=fields.get("rules") == "true",
        fixes=fields.get("fixes"),
    )


def _rules_folder_problems(fields: Fields, sections: dict[str, str]) -> list[str]:
    """Report patterns on the wrong side of the rules folder; `is_allowed` denies its files for wider ones too."""
    patterns = _allowed_patterns(sections.get("Allowed paths", ""))
    if fields.get("rules") == "true":
        reason = f"a task with 'rules: true' changes only {RULES_FOLDER}"
        wrong = [item for item in patterns if not item.startswith(RULES_FOLDER) or ".." in item.split("/")]
    else:
        reason = f"only a task with 'rules: true' changes {RULES_FOLDER}"
        wrong = [item for item in patterns if item.startswith(RULES_FOLDER.rstrip("/"))]
    return [f"'Allowed paths' must not list '{pattern}': {reason}" for pattern in wrong]


def _matched_size(root: Path, pattern: str) -> int:
    """Count the characters of the files under `root` that a pattern matches, without the unread folders."""
    fixed = pattern.split("*", 1)[0].rpartition("/")[0]  # The folder before the first wildcard.
    parts = fixed.split("/")
    if fixed.startswith("/") or ".." in parts or UNREAD_FOLDERS.intersection(parts):
        return 0
    # Agents read a single `*` of `Context` as a wildcard too, within one name.
    regex = re.compile(_pattern_to_regex(pattern).replace(r"\*", "[^/]*"), re.DOTALL)
    size = 0
    for folder, folders, files in os.walk(root / fixed):
        folders[:] = [name for name in folders if name not in UNREAD_FOLDERS]
        for path in (Path(folder, name) for name in files):
            if regex.fullmatch(path.relative_to(root).as_posix()) and path.is_file():
                size += len(path.read_text(encoding="utf-8", errors="replace"))
    return size


def _context_problems(sections: dict[str, str], root: Path) -> list[str]:
    """Report each `**` pattern of `Context` whose files are too large to read."""
    words = [word for item in _allowed_patterns(sections.get("Context", "")) for word in item.split()]
    # A leading dot is part of the path; the closing backtick may come before or after the punctuation.
    patterns = [word.lstrip("`").rstrip("`.,;:") for word in words]
    return [
        f"'Context' pattern '{pattern}' matches {size:,} characters, more than {MAX_CONTEXT_PATTERN:,}: "
        "list exact files"
        for pattern in patterns
        # Without a folder it is Markdown bold, unless it is the whole repository.
        if "**" in pattern and ("/" in pattern or pattern == "**")
        if (size := _matched_size(root, pattern)) > MAX_CONTEXT_PATTERN
    ]


def _is_entry(entry: object) -> bool:
    return (
        isinstance(entry, dict)
        and all(isinstance(entry.get(key), str) for key in ("id", "file", "status"))
        and isinstance(entry.get("depends_on"), list)
        and all(isinstance(item, str) for item in entry["depends_on"])
    )


def load_index(backlog: Path = BACKLOG) -> list[dict]:
    """Load the index entries, in order."""
    try:
        index = json.loads((backlog / INDEX_NAME).read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        raise BacklogError(f"cannot read {INDEX_NAME}: {error}") from error
    entries = index.get("tasks") if isinstance(index, dict) else None
    if not isinstance(entries, list):
        raise BacklogError(f"{INDEX_NAME}: 'tasks' must be a list")
    for position, entry in enumerate(entries):
        if not _is_entry(entry):
            raise BacklogError(f"{INDEX_NAME}: task {position} needs text id, file, status and a depends_on list")
    return entries


def next_task(backlog: Path = BACKLOG) -> Task | None:
    """Return the first `todo` task whose dependencies are all `done`."""
    entries = load_index(backlog)
    done = {entry["id"] for entry in entries if entry["status"] == "done"}
    for entry in entries:
        if entry["status"] == "todo" and done.issuperset(entry["depends_on"]):
            return load_task(backlog / entry["file"])
    return None


def next_change_id(backlog: Path = BACKLOG) -> str:
    """Return the `C-<nnn>` after the last one used by an entry or a task file."""
    names = [entry["id"] for entry in load_index(backlog)]
    names += [path.name for path in (backlog / CHANGES_EPIC).glob("C-*")]
    numbers = [int(match[1]) for name in names if (match := re.match(r"C-(\d+)", name, re.ASCII))]
    return f"C-{max(numbers, default=0) + 1:03}"


def add_task(task_id: str, file: str, backlog: Path = BACKLOG) -> None:
    """Register a `todo` task without dependencies at the end of the index."""
    entry = {"id": task_id, "file": file, "status": "todo", "depends_on": []}
    _write_index([*load_index(backlog), entry], backlog)


def set_status(task_id: str, status: str, backlog: Path = BACKLOG) -> None:
    """Change the status of one task."""
    if status not in STATUSES:
        raise BacklogError(f"unknown status '{status}'")
    entries = load_index(backlog)
    entry = next((entry for entry in entries if entry["id"] == task_id), None)
    if entry is None:
        raise BacklogError(f"unknown task '{task_id}'")
    entry["status"] = status
    _write_index(entries, backlog)


def _write_index(entries: list[dict], backlog: Path) -> None:
    """Replace the index atomically."""
    lines = ",\n".join(f"    {json.dumps(item, ensure_ascii=False)}" for item in entries)
    # Same directory as the index: os.replace is atomic only within one file system.
    temporary = backlog / f"{INDEX_NAME}.tmp"
    with temporary.open("w", encoding="utf-8") as file:
        file.write(f'{{\n  "tasks": [\n{lines}\n  ]\n}}\n')
        file.flush()
        os.fsync(file.fileno())
    os.replace(temporary, backlog / INDEX_NAME)


def validate(backlog: Path = BACKLOG) -> list[str]:
    """Return every problem found in the index and its task files.

    The `Context` paths of the tasks start in the parent folder of `backlog`, the root of the repository.
    """
    try:
        entries = load_index(backlog)
    except BacklogError as error:
        return [str(error)]

    problems: list[str] = []
    ids = {entry["id"] for entry in entries}
    seen: set[str] = set()
    waiting: set[str] = set()  # Epics with a `todo` task.
    triaged: set[str] = set()  # Epics with a triage task.
    for entry in entries:
        task_id = entry["id"]
        found: list[str] = []
        if task_id in seen:
            found.append("duplicate id")
        seen.add(task_id)
        if entry["status"] not in STATUSES:
            found.append(f"unknown status '{entry['status']}'")
        found += [f"unknown dependency '{item}'" for item in entry["depends_on"] if item not in ids]
        try:
            fields, sections = _read_task(backlog / entry["file"])
        except BacklogError as error:
            found.append(str(error))
        else:
            found += _task_problems(fields, sections)
            # Finished tasks from before this rule stay as they are.
            if entry["status"] != "done":
                found += _rules_folder_problems(fields, sections)
            if entry["status"] == "todo" and fields.get("triage") != "true":
                found += _context_problems(sections, backlog.resolve().parent)
            epic = fields.get("epic")
            if isinstance(epic, str) and epic:
                if entry["status"] == "todo":
                    waiting.add(epic)
                if fields.get("triage") == "true":
                    triaged.add(epic)
            found += [
                f"{name} differs: index {entry[name]!r}, file {fields[name]!r}"
                for name in ("id", "depends_on")
                if name in fields and fields[name] != entry[name]
            ]
        problems += [f"{task_id}: {problem}" for problem in found]

    problems += [
        f"epic {epic}: has todo tasks but no task with 'triage: true'"
        for epic in sorted(waiting - triaged - {CHANGES_EPIC})
    ]

    try:
        graphlib.TopologicalSorter({entry["id"]: entry["depends_on"] for entry in entries}).prepare()
    except graphlib.CycleError as error:
        problems.append(f"dependency cycle: {' -> '.join(error.args[1])}")
    return problems


def _pattern_to_regex(pattern: str) -> str:
    """Translate a pattern; `**/` also matches no folder at all, as in git."""
    parts = re.split(r"((?:^|(?<=/))\*\*/|\*\*)", pattern)
    wildcards = {"**/": "(?:.*/)?", "**": ".*"}
    return "".join(wildcards.get(part, re.escape(part)) for part in parts)


def is_allowed(path: str, patterns: list[str], rules: bool = False) -> bool:
    """Match a repository-relative path with `Allowed paths` lines (exact paths and `**`).

    Files in `RULES_FOLDER` match only for a rules task, and for that one no other file does.
    """
    if ".." in path.split("/") or path.startswith(RULES_FOLDER) != rules:
        return False
    return any(
        re.fullmatch(_pattern_to_regex(pattern), path, re.DOTALL)
        for line in patterns
        for pattern in _split_patterns(line)
    )


def main(arguments: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Work with the task backlog.")
    commands = parser.add_subparsers(dest="command", required=True)
    validate_parser = commands.add_parser("validate", help="report every problem; exit code 1 if any")
    validate_parser.add_argument("--backlog", type=Path, default=BACKLOG, help="backlog directory")
    options = parser.parse_args(arguments)
    problems = validate(options.backlog)
    print("\n".join(problems) if problems else "Backlog is valid")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
