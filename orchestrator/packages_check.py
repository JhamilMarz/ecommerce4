"""Fail on NuGet packages with a known vulnerability or a license that is not accepted (ADR-0014)."""

import json
import re
import xml.etree.ElementTree as ET
from collections.abc import Callable
from pathlib import Path

SOLUTION = "Platform.slnx"
ALLOWED_LICENSES = {"MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "PostgreSQL"}
# Packages without a license expression, accepted after reading their license: `package version reason`.
ALLOWLIST = "orchestrator/license_allowlist.txt"
# The files that decide which packages are resolved. The git pathspec matches `*.csproj` in every folder.
PACKAGE_FILES = ["Directory.Packages.props", "*.csproj"]
VULNERABLE_COMMAND = [
    "dotnet", "list", SOLUTION, "package",
    "--vulnerable", "--include-transitive", "--format", "json", "--no-restore",
]  # fmt: skip
# NuGet could not get the vulnerability data: a warning, but then an empty list proves nothing.
NO_DATA_CODE = "NU1900"

# Receives a command and its working directory; returns the exit code and the combined output.
Runner = Callable[[list[str], Path], tuple[int, str]]


def _should_scan(runner: Runner, root: Path, ci: bool) -> bool:
    """The scan needs the network and takes a while: locally it runs only when the packages may have changed."""
    if ci:
        return True
    code, output = runner(["git", "status", "--porcelain", "--untracked-files=all", "--", *PACKAGE_FILES], root)
    return code != 0 or bool(output.strip())


def _read_scan(output: str) -> tuple[list[str], str | None]:
    """Return the vulnerable packages and, when the answer is not complete, why."""
    findings: set[str] = set()
    try:
        # dotnet may print text before and after the JSON, which starts a line.
        start = re.search(r"^\{", output, re.MULTILINE)
        if start is None:
            raise ValueError("no JSON")
        document, _ = json.JSONDecoder().raw_decode(output, start.start())
        projects = document["projects"]
        for project in projects:
            for framework in project.get("frameworks", []):
                for package in framework.get("topLevelPackages", []) + framework.get("transitivePackages", []):
                    for vulnerability in package.get("vulnerabilities", []):
                        findings.add(
                            f"{package['id']} {package['resolvedVersion']}: {vulnerability['severity']} "
                            f"vulnerability, {vulnerability['advisoryurl']}"
                        )
        problems = [
            str(problem.get("text", ""))
            for problem in document.get("problems", [])
            if problem.get("level") == "error" or NO_DATA_CODE in str(problem.get("text", ""))
        ]
    except (ValueError, KeyError, TypeError, AttributeError):
        return [], "unreadable answer of `dotnet list package`"
    if not projects:
        problems.append("`dotnet list package` named no project")
    return sorted(findings), " ".join(problems[0].split()) if problems else None


def scan_vulnerabilities(runner: Runner, root: Path) -> tuple[list[str], str | None]:
    """Return the vulnerable packages and, when the check could not run, why."""
    code, output = runner(VULNERABLE_COMMAND, root)
    findings, problem = _read_scan(output)
    if code != 0:
        first = next((line.strip() for line in output.splitlines() if line.strip() not in ("", "{")), "no output")
        problem = f"`dotnet list package` exited with {code}: {first}"
    return findings, problem


def _resolved_packages(root: Path) -> dict[tuple[str, str], Path | None]:
    """Map (name, version) of every package of every project of the solution to its folder; None when it is missing."""
    packages: dict[tuple[str, str], Path | None] = {}
    for project in ET.parse(root / SOLUTION).getroot().iter("Project"):
        assets_file = root / Path(project.attrib["Path"].replace("\\", "/")).parent / "obj" / "project.assets.json"
        assets = json.loads(assets_file.read_text(encoding="utf-8"))
        for key, library in assets["libraries"].items():
            if library["type"] != "package":
                continue
            name, version = key.split("/", 1)
            folders = (Path(folder, library["path"]) for folder in assets["packageFolders"])
            packages[name, version] = next((folder for folder in folders if folder.is_dir()), None)
    return packages


def _license_expression(nuspec: Path) -> str | None:
    """Return the license expression; None for a license file, a license URL or nothing."""
    for element in ET.parse(nuspec).getroot().iter():
        # The XML namespace depends on the version of the nuspec schema.
        if element.tag.rsplit("}", 1)[-1] == "license" and element.get("type") == "expression":
            return (element.text or "").strip() or None
    return None


def _is_allowed(expression: str) -> bool:
    """Every license that a compound expression names has to be accepted."""
    names = [name for name in re.split(r"\s+(?:OR|AND)\s+|[()]", expression) if name.strip()]
    return bool(names) and all(name.strip() in ALLOWED_LICENSES for name in names)


def _read_allowlist(root: Path) -> tuple[set[tuple[str, str]], list[str]]:
    """Return the accepted (name, version) pairs, in lower case, and the incomplete lines."""
    path = root / ALLOWLIST
    accepted: set[tuple[str, str]] = set()
    findings: list[str] = []
    if path.is_file():
        for line in path.read_text(encoding="utf-8").splitlines():
            parts = line.split(maxsplit=2)
            if not parts or parts[0].startswith("#"):
                continue
            if len(parts) < 3 or not parts[1][0].isdigit():
                findings.append(f"{ALLOWLIST}: {parts[0]} needs a version and a reason")
            else:
                accepted.add((parts[0].lower(), parts[1].lower()))
    return accepted, findings


def check_licenses(root: Path) -> list[str]:
    """Return one line per package whose license is not accepted."""
    accepted, findings = _read_allowlist(root)
    try:
        for (name, version), folder in sorted(_resolved_packages(root).items()):
            if folder is None:
                findings.append(f"{name} {version}: not in the package folder, run `dotnet restore`")
                continue
            expression = _license_expression(folder / f"{name.lower()}.nuspec")
            if expression is None:
                if (name.lower(), version.lower()) not in accepted:
                    findings.append(f"{name} {version}: no license expression and not in {ALLOWLIST}")
            elif not _is_allowed(expression):
                findings.append(f"{name} {version}: license {expression} is not allowed")
    except (OSError, ET.ParseError, ValueError, KeyError, TypeError, AttributeError) as error:
        findings.append(f"Cannot read the resolved packages: {error}")
    return findings


def check(runner: Runner, root: Path, ci: bool) -> tuple[bool, list[str]]:
    """Return the result and its lines: the findings, or what a passing check has to tell."""
    findings: list[str] = []
    notes: list[str] = []
    if _should_scan(runner, root, ci):
        findings, problem = scan_vulnerabilities(runner, root)
        if problem:
            (findings if ci else notes).append(f"the vulnerability check did not run: {problem}"[:300])
    findings += check_licenses(root)
    return not findings, findings + notes
