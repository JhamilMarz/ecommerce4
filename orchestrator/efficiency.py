"""Report the efficiency of the flow per epic, from the metrics of the agent runs. Measures: ADR-0012.

Usage: python3 orchestrator/efficiency.py [--group E04] [--sizes]
"""

import argparse
import json
import sys
from collections import defaultdict
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from statistics import median

import backlog

METRICS_NAME = "metrics.jsonl"
NOTE = "USD is the client's estimate at list price, not the plan quota"
AGENT_ROLES = ("implementer", "reviewer", "security-reviewer")
GATE_ROLE = "gate"
TIMED_ROLES = (*AGENT_ROLES, GATE_ROLE)
COMMIT_ROLE = "commit"  # The size of a task commit; never cost, rework or time.
# The task size range in changed lines (docs/agent-workflow.md, "Task file"): a done task outside it is listed.
SIZE_MIN = 100
SIZE_MAX = 600  # From this size on.
# Name and lowest size of each bucket, in ascending order.
SIZE_BUCKETS = (("<100", 0), ("100-299", SIZE_MIN), ("300-599", 300), ("600+", SIZE_MAX))
SIZE_HEADINGS = ("size", "tasks", "rework", "agent-min/task")
SUCCESSFUL = ("passed", "approved")
STOPPED = ("limit", "interrupted")
HEADINGS = (
    "group", "done", "USD/task", "rework", "first try", "blocked", "stopped",
    "hours", "agent-h", "gate-h", "gate-share", "min/task",
)  # fmt: skip


class ReportError(Exception):
    """The report cannot be made from the files or the request."""


@dataclass(frozen=True)
class Row:
    group: str
    done: int  # Tasks that are `done` and have metrics.
    cost_per_task: float | None  # The cost of all tasks of the group, divided by `done`.
    rework: float | None  # Share of the cost, from 0 to 1.
    first_try: int  # Done tasks with exactly one implementer run.
    blocked: int | None  # None when some line has no outcome, as `stopped`.
    stopped: int | None
    # Time; None when no line of the group has its times.
    hours: float | None  # Wall-clock, from the first start to the last end.
    agent_hours: float | None
    gate_hours: float | None
    gate_share: float | None  # Of the agent and gate time, from 0 to 1.
    minutes_per_task: float | None  # Median agent and gate time of the done tasks with all their times.

    def cells(self) -> list[str]:
        return [
            self.group,
            str(self.done),
            "-" if self.cost_per_task is None else f"{self.cost_per_task:.2f}",
            "-" if self.rework is None else f"{self.rework:.0%}",
            str(self.first_try),
            "-" if self.blocked is None else str(self.blocked),
            "-" if self.stopped is None else str(self.stopped),
            "-" if self.hours is None else f"{self.hours:.1f}",
            "-" if self.agent_hours is None else f"{self.agent_hours:.1f}",
            "-" if self.gate_hours is None else f"{self.gate_hours:.1f}",
            "-" if self.gate_share is None else f"{self.gate_share:.0%}",
            "-" if self.minutes_per_task is None else f"{self.minutes_per_task:.0f}",
        ]


def group_of(task_id: str) -> str:
    return task_id.split("-", 1)[0]


def _is_line(line: object) -> bool:
    if not isinstance(line, dict):
        return False
    cost = line.get("total_cost_usd", 0)
    return (
        isinstance(line.get("task"), str)
        and isinstance(line.get("role"), str)
        and isinstance(line.get("outcome", ""), str)
        and isinstance(cost, int | float)
        and (line["role"] != COMMIT_ROLE or isinstance(line.get("changed_lines"), int))
    )


def load_metrics(path: Path) -> list[dict]:
    """Load the lines in file order, which is the order of the runs."""
    try:
        text = path.read_text(encoding="utf-8")
    except FileNotFoundError:
        raise ReportError(f"missing file {path.name}") from None
    except (OSError, UnicodeDecodeError) as error:
        raise ReportError(f"cannot read {path.name}: {error}") from error
    lines = []
    # Not `splitlines`: a JSON string may hold other line separators than the newline.
    for number, content in enumerate(text.split("\n"), 1):
        if not content.strip():
            continue
        try:
            line = json.loads(content)
        except ValueError:
            line = None
        if not _is_line(line):
            raise ReportError(f"{path.name}: line {number} is not a valid metrics line")
        lines.append(line)
    return lines


def _times(line: dict) -> tuple[datetime, datetime] | None:
    """Return the start and end of a run; None for a line without them, as the older ones."""
    try:
        start, end = (datetime.fromisoformat(line[name]) for name in ("started_at", "ended_at"))
    except (KeyError, TypeError, ValueError):
        return None
    # Times with and without a zone cannot be compared.
    return (start, end) if start.tzinfo and end.tzinfo else None


def _is_untimed(line: dict) -> bool:
    return line["role"] in TIMED_ROLES and _times(line) is None


def _time_measures(lines: list[dict], done: set[str]) -> dict[str, float | None]:
    timed = [(line, times) for line in lines if line["role"] in TIMED_ROLES and (times := _times(line))]
    if not timed:
        return dict.fromkeys(("hours", "agent_hours", "gate_hours", "gate_share", "minutes_per_task"))
    agent = gate = 0.0  # Seconds.
    tasks: dict[str, float] = defaultdict(float)
    for line, (start, end) in timed:
        seconds = (end - start).total_seconds()
        if line["role"] == GATE_ROLE:
            gate += seconds
        else:
            agent += seconds
        tasks[line["task"]] += seconds
    # A task with an older line would look faster than it was.
    partial = {line["task"] for line in lines if _is_untimed(line)}
    finished = [seconds for task, seconds in tasks.items() if task in done - partial]
    wall = max(end for _, (_, end) in timed) - min(start for _, (start, _) in timed)
    return {
        "hours": wall.total_seconds() / 3600,
        "agent_hours": agent / 3600,
        "gate_hours": gate / 3600,
        "gate_share": gate / (agent + gate) if agent + gate else None,
        "minutes_per_task": median(finished) / 60 if finished else None,
    }


def _costs(lines: list[dict]) -> tuple[float, float]:
    """Return the cost of the agent runs and the part of it that is rework: the later runs of a role in a task."""
    seen: set[tuple[str, str]] = set()  # Task and role of the runs so far.
    cost = rework = 0.0
    for line in lines:
        task, role = line["task"], line["role"]
        if role not in AGENT_ROLES:
            continue
        run_cost = line.get("total_cost_usd", 0)
        cost += run_cost
        if (task, role) in seen:
            rework += run_cost
        seen.add((task, role))
    return cost, rework


def _row(group: str, lines: list[dict], done: set[str]) -> Row:
    implementer_runs: dict[str, int] = defaultdict(int)
    for line in lines:
        if line["role"] == "implementer":
            implementer_runs[line["task"]] += 1
    cost, rework = _costs(lines)
    finished = done & {line["task"] for line in lines if line["role"] in AGENT_ROLES}
    # A gate line would count a stop again: the line of its agent has it already. A commit line is no run.
    runs = [line for line in lines if line["role"] not in (GATE_ROLE, COMMIT_ROLE)]
    complete = all("outcome" in line for line in runs)
    return Row(
        group=group,
        done=len(finished),
        cost_per_task=cost / len(finished) if finished else None,
        rework=rework / cost if cost else None,
        first_try=sum(implementer_runs.get(task) == 1 for task in finished),
        blocked=sum(line.get("outcome") == "blocked" for line in runs) if complete else None,
        stopped=sum(line.get("outcome") in STOPPED for line in runs) if complete else None,
        **_time_measures(lines, done),
    )


def _load_groups(directory: Path) -> tuple[dict[str, list[dict]], set[str]]:
    """Return the metrics lines by group and the ids of the `done` tasks."""
    lines = load_metrics(directory / METRICS_NAME)
    try:
        done = {entry["id"] for entry in backlog.load_index(directory) if entry["status"] == "done"}
    except backlog.BacklogError as error:
        raise ReportError(str(error)) from error
    groups: dict[str, list[dict]] = defaultdict(list)
    for line in lines:
        groups[group_of(line["task"])].append(line)
    return groups, done


def _table(headings: tuple[str, ...], rows: list[list[str]]) -> str:
    cells = [list(headings), *rows]
    widths = [max(len(line[column]) for line in cells) for column in range(len(headings))]
    return "\n".join(
        "  ".join([line[0].ljust(widths[0]), *(cell.rjust(width) for cell, width in zip(line[1:], widths[1:]))])
        for line in cells
    )


def _failed_runs(lines: list[dict]) -> str:
    """Return the number and cost of the failed runs per outcome, most expensive first."""
    failed: dict[str, list[float]] = defaultdict(list)
    for line in lines:
        outcome = line.get("outcome")
        if line["role"] in AGENT_ROLES and outcome is not None and outcome not in SUCCESSFUL:
            failed[outcome].append(line.get("total_cost_usd", 0))
    ordered = sorted(failed.items(), key=lambda item: (-sum(item[1]), item[0]))
    text = [f"  {outcome}: {len(costs)} runs, {sum(costs):.2f} USD" for outcome, costs in ordered]
    text = ["Failed runs per outcome:", *(text or ["  none recorded"])]
    if unknown := sum(line["role"] in AGENT_ROLES and "outcome" not in line for line in lines):
        text.append(f"  not counted: {unknown} runs without outcome")
    return "\n".join(text)


def _skipped(lines: list[dict]) -> str:
    """Say how many runs the time columns leave out; empty when none."""
    count = sum(map(_is_untimed, lines))
    return f"Time: skipped {count} lines without start and end times" if count else ""


def summary(directory: Path, groups: set[str]) -> str:
    """Return the rows of these groups, without the failed runs; empty when none has metrics."""
    if not groups:
        return ""
    loaded, done = _load_groups(directory)
    rows = [_row(group, loaded[group], done) for group in sorted(groups & loaded.keys())]
    if not rows:
        return ""
    skipped = _skipped([line for group in groups & loaded.keys() for line in loaded[group]])
    table = _table(HEADINGS, [row.cells() for row in rows])
    return "\n".join(filter(None, [f"Efficiency ({NOTE}):", table, skipped]))


def _require_group(loaded: dict[str, list[dict]], group: str | None) -> None:
    if group is not None and group not in loaded:
        raise ReportError(f"unknown group '{group}'; groups with metrics: {', '.join(sorted(loaded)) or '-'}")


def _size_cells(name: str, tasks: list[list[dict]]) -> list[str]:
    """Return the row of a size bucket, from the metrics lines of each of its tasks."""
    cost, rework = _costs([line for lines in tasks for line in lines])
    minutes = []
    for lines in tasks:
        times = [_times(line) for line in lines if line["role"] in AGENT_ROLES]
        # A task with an older line would look faster than it was.
        if times and all(times):
            minutes.append(sum((end - start).total_seconds() for start, end in times) / 60)
    return [
        name,
        str(len(tasks)),
        f"{rework / cost:.0%}" if cost else "-",
        f"{median(minutes):.0f}" if minutes else "-",
    ]


def sizes_report(directory: Path, group: str | None = None) -> str:
    """Return the measures per size of all committed tasks, and the done tasks of the group out of range."""
    loaded, done = _load_groups(directory)
    _require_group(loaded, group)
    tasks: dict[str, list[dict]] = defaultdict(list)
    sizes: dict[str, int] = {}
    for line in (line for lines in loaded.values() for line in lines):
        tasks[line["task"]].append(line)
        if line["role"] == COMMIT_ROLE:
            sizes[line["task"]] = line["changed_lines"]  # The last commit of a task counts.
    upper = [*(low for _, low in SIZE_BUCKETS[1:]), float("inf")]
    rows = [
        _size_cells(name, [tasks[task] for task, size in sizes.items() if low <= size < high])
        for (name, low), high in zip(SIZE_BUCKETS, upper)
    ]
    flagged = [
        f"  {task}: {size} lines"
        for task, size in sorted(sizes.items())
        if task in done and group in (None, group_of(task)) and not SIZE_MIN <= size < SIZE_MAX
    ]
    title = "Changed lines of the task commit, all tasks with a commit line:"
    heading = f"Done tasks below {SIZE_MIN} or from {SIZE_MAX} changed lines ({group or 'all groups'}):"
    listing = "\n".join([heading, *(flagged or ["  none"])])
    return f"{title}\n{_table(SIZE_HEADINGS, rows)}\n\n{listing}"


def report(directory: Path, group: str | None = None) -> str:
    """Return the full report of every group, or of one."""
    loaded, done = _load_groups(directory)
    _require_group(loaded, group)
    names = sorted(loaded) if group is None else [group]
    table = _table(HEADINGS, [_row(name, loaded[name], done).cells() for name in names])
    lines = [line for name in names for line in loaded[name]]
    return "\n\n".join(filter(None, [NOTE, table, _skipped(lines), _failed_runs(lines)]))


def main(arguments: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Report the efficiency of the flow per epic.")
    parser.add_argument("--group", help="print one group, for example E04 or C")
    parser.add_argument("--sizes", action="store_true", help="print the measures per task size")
    parser.add_argument("--backlog", type=Path, default=backlog.BACKLOG, help="backlog directory")
    options = parser.parse_args(arguments)
    try:
        make = sizes_report if options.sizes else report
        print(make(options.backlog, options.group))
    except ReportError as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
