"""Cheap repository checks run by the gate: context sizes and likely secrets. Standard library only."""

import json
import os
import re
import subprocess
from pathlib import Path

ROOT_CLAUDE_MAX_LINES = 80
MODULE_CLAUDE_MAX_LINES = 40
TASK_MAX_LINES = 60
MAX_SCANNED_BYTES = 1_000_000
ALLOWLIST = Path(__file__).resolve().parent / "secret_allowlist.txt"

SECRET_PATTERNS = (
    ("private key header", re.compile(r"-----BEGIN (?:[A-Z]+ )*PRIVATE KEY-----")),
    ("AWS access key id", re.compile(r"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b")),
    ("JWT-shaped token", re.compile(r"\beyJ[\w-]{8,}\.eyJ[\w-]{8,}\.[\w-]{8,}")),
    (
        "literal password or secret",
        # Names may end in the keyword (`DB_PASSWORD`). After `=`, a space is skipped only when the next token
        # is not itself an option (`Password= Port=1` is an empty password followed by an option).
        re.compile(
            r"""(?ix)\b\w*(?:password|pwd|secret)["']?"""
            r"""(?:[ \t]*=(?:[ \t]+(?![^\s"';,`]*=))?|:\s*)"""
            r"""["']?(?P<value>[^\s"';,`]+)"""
        ),
    ),
)


def _line_count(path: Path) -> int:
    with path.open("rb") as file:
        return sum(1 for _ in file)


def _has_unclosed_fence(path: Path) -> bool:
    # A fence line starts (after spaces) with three backticks; an odd count means one is missing or joined to code.
    text = path.read_text(encoding="utf-8", errors="replace")
    fences = sum(1 for line in text.splitlines() if line.lstrip(" ").startswith("```"))
    return fences % 2 == 1


def check_context(root: Path) -> tuple[bool, list[str]]:
    """Fail when CLAUDE.md or todo task files exceed their line limits, or a CLAUDE.md has an unclosed fence."""
    candidates: list[tuple[Path, int]] = []
    if (root / "CLAUDE.md").is_file():
        candidates.append((root / "CLAUDE.md", ROOT_CLAUDE_MAX_LINES))
    for top in ("src", "samples"):
        for path in sorted((root / top).rglob("CLAUDE.md")):
            candidates.append((path, MODULE_CLAUDE_MAX_LINES))
    index = root / "backlog" / "index.json"
    if index.is_file():
        for task in json.loads(index.read_text(encoding="utf-8")).get("tasks", []):
            path = root / "backlog" / task["file"]
            if task.get("status") == "todo" and path.is_file():
                candidates.append((path, TASK_MAX_LINES))
    findings = []
    for path, maximum in candidates:
        name = path.relative_to(root).as_posix()
        count = _line_count(path)
        if count > maximum:
            findings.append(f"{name}: {count} lines, maximum {maximum}")
        if path.name == "CLAUDE.md" and _has_unclosed_fence(path):
            findings.append(f"{name}: unclosed code fence (odd count of lines starting with ```)")
    return not findings, findings


def load_allowlist(path: Path = ALLOWLIST) -> set[str]:
    """Lines are `path reason`; blank lines and `#` comments are ignored."""
    if not path.is_file():
        return set()
    entries = (line.strip() for line in path.read_text(encoding="utf-8").splitlines())
    return {entry.split(None, 1)[0] for entry in entries if entry and not entry.startswith("#")}


def _candidate_files(root: Path) -> list[str]:
    """Files tracked by git or new and not ignored; a plain walk outside a git repository."""
    try:
        process = subprocess.run(
            ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
            cwd=root,
            stdin=subprocess.DEVNULL,
            capture_output=True,
            check=True,
            # A Ctrl+C that only asks `run.py` to stop later must not kill git: the walk below has ignored files.
            start_new_session=True,
        )
        return sorted({name for name in process.stdout.decode("utf-8", "replace").split("\0") if name})
    except (OSError, subprocess.CalledProcessError):
        found = []
        for directory, directories, files in os.walk(root):
            directories[:] = [name for name in directories if name != ".git"]
            found.extend(Path(directory, name).relative_to(root).as_posix() for name in files)
        return sorted(found)


def _is_placeholder(value: str) -> bool:
    # `${NAME}` as the task says; `<NAME>` is the same idea in documentation.
    return value.startswith(("${", "<")) or not value.strip("\"'")


def _secret_kinds(line: str) -> list[str]:
    kinds = []
    for kind, pattern in SECRET_PATTERNS:
        for match in pattern.finditer(line):
            value = match.groupdict().get("value")
            if value is None or not _is_placeholder(value):
                kinds.append(kind)
                break
    return kinds


def check_secrets(root: Path, allowlist: set[str] | None = None) -> tuple[bool, list[str]]:
    """Fail on likely secrets; reports path, line and kind, never the value."""
    allowed = load_allowlist() if allowlist is None else allowlist
    findings = []
    for name in _candidate_files(root):
        path = root / name
        if name in allowed or not path.is_file() or path.is_symlink() or path.stat().st_size > MAX_SCANNED_BYTES:
            continue
        data = path.read_bytes()
        if b"\0" in data[:8000]:
            continue
        for number, line in enumerate(data.decode("utf-8", "replace").splitlines(), start=1):
            findings.extend(f"{name}:{number}: {kind}" for kind in _secret_kinds(line))
    return not findings, findings
