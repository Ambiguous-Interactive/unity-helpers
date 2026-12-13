"""Collect the required-CI feedback cohort from the GitHub REST API.

The cohort answers one question: how long does a published revision take to reach
green on every required check, including runner queue and cleanup? It reads the
required contexts and their app identities from the active branch rules, then for
each recent pull-request revision records the first publication time, the last
required completion time, the first successor publication, the outcome, and the
Unity selected-modes job timings when that job exists.

A revision is green when every required context succeeded and no successor was
published on the same branch before the last completion; a later completion is
superseded, matching the documented method. The token is read from GITHUB_TOKEN
(or TOKEN) and is never printed. Usage:

    GITHUB_TOKEN=... uv run --project scripts/python~ --locked --no-dev \
        python scripts/ci_feedback_cohort.py --out Tests/PerformanceEvidence/ci-feedback-cohort.json
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.request
from dataclasses import asdict, dataclass
from datetime import datetime
from pathlib import Path
from typing import Literal, cast

API = "https://api.github.com"
LABEL = "[ci-feedback-cohort]"
Outcome = Literal["green", "failed", "superseded", "pending"]
SELECTED_MODES = "selected modes"
ACCEPTED_CONCLUSIONS = frozenset(("success", "neutral", "skipped"))
TERMINAL_FAILURES = frozenset(("failure", "cancelled", "timed_out", "action_required", "stale"))
LINK = re.compile(r'<(?P<url>[^>]+)>;\s*rel="(?P<relation>[^"]+)"')


@dataclass(frozen=True)
class Revision:
    head: str
    branch: str
    pull_request: int | None
    published: str | None
    successor: str | None
    last_required: str | None
    seconds: float | None
    outcome: Outcome
    required: dict[str, str]
    selected_modes_seconds: float | None
    selected_modes_queue_seconds: float | None
    selected_modes_runner: str | None


def fetch(url: str, token: str) -> tuple[object, str]:
    for attempt in range(3):
        request = urllib.request.Request(  # noqa: S310 - fixed HTTPS API host.
            url,
            headers={
                "Authorization": f"Bearer {token}",
                "Accept": "application/vnd.github+json",
                "X-GitHub-Api-Version": "2022-11-28",
            },
        )
        try:
            with urllib.request.urlopen(  # noqa: S310 - fixed HTTPS API host.
                request, timeout=60
            ) as response:
                payload = json.loads(response.read().decode("utf-8"))
                return payload, response.headers.get("Link") or ""
        except urllib.error.HTTPError as error:
            if error.code in {500, 502, 503, 504} and attempt < 2:
                time.sleep(2**attempt)
                continue
            raise
    raise RuntimeError(f"Request failed after retries: {url}")


def next_link(link_header: str) -> str | None:
    for match in LINK.finditer(link_header):
        if match.group("relation") == "next":
            return match.group("url")
    return None


def collect_pages(url: str, token: str, key: str | None = None) -> list[dict[str, object]]:
    items: list[dict[str, object]] = []
    current: str | None = url
    while current:
        payload, link = fetch(current, token)
        batch = (
            cast("list[dict[str, object]]", payload)
            if key is None
            else cast("list[dict[str, object]]", cast("dict[str, object]", payload).get(key) or [])
        )
        items.extend(batch)
        current = next_link(link)
    return items


def parse_time(value: str | None) -> datetime | None:
    return None if not value else datetime.fromisoformat(value.replace("Z", "+00:00"))


def required_contexts(token: str, repository: str) -> list[tuple[str, int | None]]:
    payload, _ = fetch(f"{API}/repos/{repository}/rules/branches/main", token)
    contexts: list[tuple[str, int | None]] = []
    for rule in cast("list[dict[str, object]]", payload):
        if rule.get("type") != "required_status_checks":
            continue
        parameters = cast("dict[str, object]", rule.get("parameters") or {})
        checks = cast("list[dict[str, object]]", parameters.get("required_status_checks") or [])
        for check in checks:
            app_id = check.get("app_id")
            contexts.append(
                (str(check.get("context")), app_id if isinstance(app_id, int) else None)
            )
    if not contexts:
        raise ValueError("The repository has no required status checks to sample.")
    return contexts


def check_outcomes(
    token: str,
    repository: str,
    head: str,
    pull_request: int | None,
    required: list[tuple[str, int | None]],
) -> dict[str, tuple[str, str | None]]:
    runs = collect_pages(
        f"{API}/repos/{repository}/commits/{head}/check-runs?filter=all&per_page=100",
        token,
        key="check_runs",
    )
    latest: dict[str, tuple[int, str, str | None]] = {}
    for run in runs:
        name = str(run.get("name"))
        app = cast("dict[str, object]", run.get("app") or {})
        suites = cast("list[dict[str, object]]", run.get("pull_requests") or [])
        identity = next((app_id for context, app_id in required if context == name), None)
        if identity is not None and app.get("id") != identity:
            continue
        if (
            pull_request is not None
            and suites
            and not any(suite.get("number") == pull_request for suite in suites)
        ):
            continue
        identifier = int(cast("int", run.get("id") or 0))
        previous = latest.get(name)
        if previous is None or identifier > previous[0]:
            latest[name] = (
                identifier,
                str(run.get("conclusion") or run.get("status")),
                cast("str | None", run.get("completed_at")),
            )
    return {name: (value[1], value[2]) for name, value in latest.items()}


def publications(token: str, repository: str) -> dict[str, list[tuple[str, str]]]:
    """Map a branch ref to its (head sha, timestamp) publications, oldest first."""
    activity = collect_pages(f"{API}/repos/{repository}/activity?per_page=100", token)
    timeline: dict[str, list[tuple[str, str]]] = {}
    for entry in activity:
        after = str(entry.get("after") or "")
        ref = str(entry.get("ref") or "")
        stamp = cast("str | None", entry.get("timestamp"))
        if not after or after.strip("0") == "" or not ref or stamp is None:
            continue
        timeline.setdefault(ref, []).append((after, stamp))
    for entries in timeline.values():
        entries.sort(key=lambda entry: entry[1])
    return timeline


def selected_modes(
    token: str, repository: str, head: str
) -> tuple[float | None, float | None, str | None]:
    payload, _ = fetch(f"{API}/repos/{repository}/actions/runs?head_sha={head}&per_page=100", token)
    runs = cast(
        "list[dict[str, object]]",
        cast("dict[str, object]", payload).get("workflow_runs") or [],
    )
    for run in runs:
        if run.get("name") != "Unity Tests":
            continue
        jobs, _ = fetch(
            f"{API}/repos/{repository}/actions/runs/{run.get('id')}/jobs?per_page=100",
            token,
        )
        for job in cast(
            "list[dict[str, object]]", cast("dict[str, object]", jobs).get("jobs") or []
        ):
            if SELECTED_MODES not in str(job.get("name")):
                continue
            created = parse_time(cast("str | None", job.get("created_at")))
            started = parse_time(cast("str | None", job.get("started_at")))
            completed = parse_time(cast("str | None", job.get("completed_at")))
            if started is None or completed is None:
                continue
            duration = (completed - started).total_seconds()
            if duration <= 0:
                continue
            queue = None
            if created is not None:
                queue_seconds = (started - created).total_seconds()
                if queue_seconds >= 0:
                    queue = queue_seconds
            return (
                duration,
                queue,
                cast("str | None", job.get("runner_name")),
            )
    return None, None, None


def summarize(values: list[float]) -> dict[str, float] | None:
    if not values:
        return None
    ordered = sorted(values)

    def rank(percent: int) -> float:
        index = max(0, min(len(ordered) - 1, -(-len(ordered) * percent // 100) - 1))
        return round(ordered[index], 1)

    middle = len(ordered) // 2
    median = ordered[middle] if len(ordered) % 2 else (ordered[middle - 1] + ordered[middle]) / 2
    return {
        "count": len(ordered),
        "min": round(ordered[0], 1),
        "median": round(median, 1),
        "p95": rank(95),
        "max": round(ordered[-1], 1),
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository", default="Ambiguous-Interactive/unity-helpers")
    parser.add_argument("--limit", type=int, default=60, help="Distinct heads to sample.")
    parser.add_argument("--out", type=Path, required=True)
    arguments = parser.parse_args(argv)
    token = os.environ.get("GITHUB_TOKEN") or os.environ.get("TOKEN")
    if not token:
        print(
            f"{LABEL} GITHUB_TOKEN or TOKEN must be set to the prompt-free token.",
            file=sys.stderr,
        )
        return 1
    try:
        required = required_contexts(token, arguments.repository)
        runs = collect_pages(
            f"{API}/repos/{arguments.repository}/actions/runs?event=pull_request&per_page=100",
            token,
            key="workflow_runs",
        )
        publication_map = publications(token, arguments.repository)
    except (urllib.error.URLError, json.JSONDecodeError, RuntimeError, ValueError) as error:
        print(f"{LABEL} collection failed: {error}", file=sys.stderr)
        return 1
    heads: dict[str, tuple[str, int | None]] = {}
    for run in runs:
        head = str(run.get("head_sha") or "")
        branch = str(run.get("head_branch") or "")
        pull_requests = cast("list[dict[str, object]]", run.get("pull_requests") or [])
        number = pull_requests[0].get("number") if pull_requests else None
        if head and head not in heads:
            heads[head] = (branch, number if isinstance(number, int) else None)
        if len(heads) >= arguments.limit:
            break
    revisions: list[Revision] = []
    for head, (branch, number) in heads.items():
        outcomes = check_outcomes(token, arguments.repository, head, number, required)
        required_outcomes = {
            context: outcomes.get(context, ("missing", None))[0] for context, _ in required
        }
        completions = [
            value
            for context, _ in required
            if context in outcomes and outcomes[context][0] in ACCEPTED_CONCLUSIONS
            for value in [outcomes[context][1]]
            if value is not None
        ]
        last = max(completions) if len(completions) == len(required) else None
        branch_entries = publication_map.get(f"refs/heads/{branch}", [])
        published = min((stamp for sha, stamp in branch_entries if sha == head), default=None)
        successors = sorted(
            stamp for sha, stamp in branch_entries if sha != head and stamp > (published or "")
        )
        successor = successors[0] if successors else None
        superseded = last is not None and successor is not None and successor < last
        outcome: Outcome
        if last is not None and not superseded:
            outcome = "green"
        elif superseded:
            outcome = "superseded"
        elif any(value in TERMINAL_FAILURES for value in required_outcomes.values()):
            outcome = "failed"
        else:
            outcome = "pending"
        seconds = None
        published_time = parse_time(published)
        last_time = parse_time(last)
        if published_time is not None and last_time is not None:
            seconds = max(0.0, (last_time - published_time).total_seconds())
        modes_seconds, modes_queue, runner = (None, None, None)
        if outcome == "green":
            modes_seconds, modes_queue, runner = selected_modes(token, arguments.repository, head)
        revisions.append(
            Revision(
                head=head,
                branch=branch,
                pull_request=number,
                published=published,
                successor=successor,
                last_required=last,
                seconds=seconds,
                outcome=outcome,
                required=required_outcomes,
                selected_modes_seconds=modes_seconds,
                selected_modes_queue_seconds=modes_queue,
                selected_modes_runner=runner,
            )
        )
        print(
            f"{LABEL} {head[:8]} {outcome:10} {seconds if seconds is not None else 'n/a'}s",
            file=sys.stderr,
        )
    green = [revision for revision in revisions if revision.outcome == "green"]
    green_seconds = [revision.seconds for revision in green if revision.seconds is not None]
    modes = [
        revision.selected_modes_seconds
        for revision in revisions
        if revision.selected_modes_seconds is not None
    ]
    queues = [
        revision.selected_modes_queue_seconds
        for revision in revisions
        if revision.selected_modes_queue_seconds is not None
    ]
    payload = {
        "collected_at": datetime.now().astimezone().isoformat(timespec="seconds"),
        "repository": arguments.repository,
        "required_contexts": [context for context, _ in required],
        "sample_limit": arguments.limit,
        "summary": {
            "distinct_heads": len(revisions),
            "green": len(green),
            "failed": sum(1 for revision in revisions if revision.outcome == "failed"),
            "superseded": sum(1 for revision in revisions if revision.outcome == "superseded"),
            "pending": sum(1 for revision in revisions if revision.outcome == "pending"),
            "push_to_green_seconds": summarize(green_seconds),
            "selected_modes_seconds": summarize(modes),
            "selected_modes_queue_seconds": summarize(queues),
        },
        "revisions": [asdict(revision) for revision in revisions],
    }
    arguments.out.parent.mkdir(parents=True, exist_ok=True)
    arguments.out.write_text(json.dumps(payload, indent=2) + "\n", encoding="utf-8")
    print(f"{LABEL} wrote {arguments.out} ({len(revisions)} revisions)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
