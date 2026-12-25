"""Hold a main push off the Unity machines while a pull request waits for one.

Runners take jobs in the order they were queued. Without this wait, a merge queues its own long
jobs first, and the pull request that opens a minute later waits behind them. The wait never
skips coverage: it ends when no pull request is waiting, when the limit passes, or when GitHub
cannot be read.
"""

from __future__ import annotations

import argparse
import http.client
import json
import os
import re
import sys
import time
import urllib.request
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import TYPE_CHECKING, cast

if TYPE_CHECKING:
    from collections.abc import Callable

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from cli_encoding import configure_output

LABEL = "[wait-for-pull-requests]"
WORKFLOW = "unity-tests.yml"
FAILED_READS = 3
# GitHub keeps a job that no runner takes for a day. Such a run must not hold every push until then.
STALE_RUN = timedelta(hours=3)
# `waiting` and `action_required` runs need a person, so they must not hold main.
# A run can move between queued and pending both ways, so pending is asked for before and after queued.
ACTIVE_RUN = ("requested", "pending", "queued", "pending", "in_progress")
STARTED_JOB = frozenset(("in_progress", "completed"))
LICENSED_JOB = re.compile(r"^Unity .+ \(.+ modes\)$")
REPOSITORY = re.compile(r"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")


def records(payload: object, key: str) -> list[dict[str, object]]:
    if not isinstance(payload, dict):
        raise TypeError("GitHub did not return an object.")
    values = cast("dict[str, object]", payload).get(key)
    if not isinstance(values, list):
        raise TypeError(f"GitHub did not return a list of {key}.")
    items = cast("list[object]", values)
    if not all(isinstance(item, dict) for item in items):
        raise TypeError(f"GitHub returned an unexpected entry in {key}.")
    return cast("list[dict[str, object]]", items)


def waits_for_a_machine(jobs: list[dict[str, object]]) -> bool:
    """A run without a listed Unity job has not finished choosing what to run."""
    licensed = [job for job in jobs if LICENSED_JOB.fullmatch(str(job.get("name")))]
    return not licensed or any(job.get("status") not in STARTED_JOB for job in licensed)


def is_stale(run: dict[str, object], now: datetime) -> bool:
    started = datetime.fromisoformat(str(run.get("run_started_at") or run.get("created_at")))
    return now - started > STALE_RUN


def active_runs(read: Callable[[str], object]) -> dict[int, dict[str, object]]:
    """Ask for each status: finished runs would push an old waiting run off the first page."""
    active: dict[int, dict[str, object]] = {}
    for status in ACTIVE_RUN:
        listing = read(
            f"actions/workflows/{WORKFLOW}/runs?event=pull_request&status={status}&per_page=100"
        )
        for run in records(listing, "workflow_runs"):
            identity = run.get("id")
            if isinstance(identity, int):
                active[identity] = run
    return active


def waiting_pull_requests(read: Callable[[str], object], now: datetime) -> list[int]:
    """Return the active runs of pull requests whose Unity job has not started."""
    waiting: list[int] = []
    for identity, run in active_runs(read).items():
        if is_stale(run, now):
            continue
        jobs = records(read(f"actions/runs/{identity}/jobs?filter=latest&per_page=100"), "jobs")
        if waits_for_a_machine(jobs):
            waiting.append(identity)
    return waiting


def wait(
    read: Callable[[str], object],
    *,
    grace: float,
    limit: float,
    poll: float,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
) -> str:
    """Return why main may use the machines now."""
    started = clock()
    failures = 0
    while True:
        elapsed = clock() - started
        if limit <= elapsed:
            return f"the limit of {limit:.0f} s passed"
        try:
            waiting = waiting_pull_requests(read, datetime.now(UTC))
            failures = 0
        except (OSError, TypeError, ValueError, http.client.HTTPException) as error:
            failures += 1
            print(f"{LABEL} GitHub could not be read ({failures}/{FAILED_READS}): {error}")
            if failures >= FAILED_READS:
                return "GitHub could not be read"
        else:
            if waiting:
                print(f"{LABEL} {elapsed:.0f} s: waiting for runs {waiting}", flush=True)
            elif grace <= elapsed:
                return "no pull request is waiting"
        sleep(max(0.0, min(poll, limit - (clock() - started))))


def github_reader(repository: str, token: str) -> Callable[[str], object]:
    if not REPOSITORY.fullmatch(repository):
        raise ValueError("GITHUB_REPOSITORY must be in owner/name form.")

    def read(endpoint: str) -> object:
        request = urllib.request.Request(
            f"https://api.github.com/repos/{repository}/{endpoint}",
            headers={
                "Authorization": f"Bearer {token}",
                "Accept": "application/vnd.github+json",
                "X-GitHub-Api-Version": "2022-11-28",
            },
        )
        with urllib.request.urlopen(request, timeout=30) as response:  # noqa: S310 - fixed HTTPS API origin.
            return json.loads(response.read().decode("utf-8"))

    return read


def main() -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--grace-seconds", type=float, default=150)
    parser.add_argument("--limit-seconds", type=float, default=2700)
    parser.add_argument("--poll-seconds", type=float, default=30)
    args = parser.parse_args()
    token = os.environ.get("GITHUB_TOKEN", "")
    if not token:
        print(f"{LABEL} GITHUB_TOKEN is missing.", file=sys.stderr)
        return 2
    reason = wait(
        github_reader(os.environ.get("GITHUB_REPOSITORY", ""), token),
        grace=args.grace_seconds,
        limit=args.limit_seconds,
        poll=args.poll_seconds,
    )
    print(f"{LABEL} Starting: {reason}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
