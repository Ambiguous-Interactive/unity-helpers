"""Prove that main waits only while a pull request needs a Unity machine, and never for ever."""

from __future__ import annotations

import http.client
import inspect
import re
import sys
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import cast

import pytest
import yaml

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts/unity"))
import wait_for_pull_requests as subject  # noqa: E402
from github_expression import evaluate  # noqa: E402

SELECTED = "Unity 6000.6.0f1 (selected modes)"
PUSHED_UNITY_JOBS = ("unity-tests", "unity-tests-single-threaded")
Record = dict[str, object]
Jobs = dict[int, list[Record]]
State = tuple[dict[int, str], Jobs]


def workflow_jobs(file: str) -> dict[str, Record]:
    workflow = cast(
        "Record", yaml.safe_load((ROOT / ".github/workflows" / file).read_text("utf-8"))
    )
    return cast("dict[str, Record]", workflow["jobs"])


def condition(job: Record) -> str:
    return str(job["if"]).strip().removeprefix("${{").removesuffix("}}").strip()


def started_ago(**age: float) -> str:
    started = datetime.now(UTC) - timedelta(**age)
    return started.strftime("%Y-%m-%dT%H:%M:%SZ")


class GitHub:
    """Serve one state per poll; the last state repeats."""

    def __init__(self, *states: State | Exception) -> None:
        self.states = states
        self.poll = -1

    def read(self, endpoint: str) -> object:
        status = re.search(r"runs\?event=pull_request&status=(\w+)&per_page=100$", endpoint)
        if status and status[1] == subject.ACTIVE_RUN[0]:
            self.poll += 1
        state = self.states[min(self.poll, len(self.states) - 1)]
        if isinstance(state, Exception):
            raise state
        runs, jobs = state
        if status:
            return {
                "workflow_runs": [
                    {"id": run, "status": runs[run], "run_started_at": started_ago()}
                    for run in runs
                    if runs[run] == status[1]
                ]
            }
        return {"jobs": jobs.get(int(endpoint.split("/")[2]), [])}


class Clock:
    def __init__(self) -> None:
        self.now = 1000.0

    def read(self) -> float:
        return self.now

    def sleep(self, seconds: float) -> None:
        assert seconds >= 0
        self.now += seconds


def job(status: str, name: str = SELECTED) -> dict[str, object]:
    return {"name": name, "status": status}


def run(github: GitHub, *, grace: float = 0, limit: float = 600) -> tuple[str, float]:
    clock = Clock()
    reason = subject.wait(
        github.read,
        grace=grace,
        limit=limit,
        poll=30,
        clock=clock.read,
        sleep=clock.sleep,
    )
    return reason, clock.now - 1000.0


@pytest.mark.parametrize(
    ("runs", "jobs"),
    [
        ({}, {}),
        ({1: "completed"}, {1: [job("queued")]}),
        ({1: "waiting"}, {}),
        ({1: "in_progress"}, {1: [job("in_progress")]}),
        ({1: "in_progress"}, {1: [job("completed")]}),
        (
            {1: "in_progress"},
            {1: [job("in_progress"), job("queued", "Unity CI Success")]},
        ),
    ],
    ids=[
        "none",
        "completed",
        "needs-a-person",
        "running",
        "skipped",
        "only-hosted-left",
    ],
)
def test_main_starts_at_once_when_no_pull_request_waits(runs: dict[int, str], jobs: Jobs) -> None:
    assert run(GitHub((runs, jobs))) == ("no pull request is waiting", 0)


@pytest.mark.parametrize(
    ("status", "jobs"),
    [
        ("queued", []),
        ("in_progress", [job("in_progress", "Resolve Unity test matrix")]),
        ("in_progress", [job("queued")]),
        ("pending", [job("waiting")]),
        (
            "in_progress",
            [
                job("completed"),
                job("queued", "Unity 6000.6.0f1 (SINGLE_THREADED modes)"),
            ],
        ),
    ],
    ids=["new", "choosing", "queued", "pending", "second-job-queued"],
)
def test_main_waits_until_the_pull_request_has_a_machine(
    status: str, jobs: list[dict[str, object]]
) -> None:
    waiting = ({7: status}, {7: jobs})
    started = ({7: "in_progress"}, {7: [job("in_progress")]})
    assert run(GitHub(waiting, waiting, started)) == ("no pull request is waiting", 60)


def test_a_pull_request_that_opens_during_the_grace_time_goes_first() -> None:
    waiting = ({7: "queued"}, {7: [job("queued")]})
    started = ({7: "in_progress"}, {7: [job("in_progress")]})
    states: list[State] = [
        ({}, {}),
        ({}, {}),
        waiting,
        waiting,
        waiting,
        waiting,
        started,
    ]
    assert run(GitHub(*states), grace=90) == ("no pull request is waiting", 180)
    assert run(GitHub(({}, {})), grace=90) == ("no pull request is waiting", 90)


@pytest.mark.parametrize("limit", [0, 10, 100, 600])
def test_the_limit_ends_the_wait(limit: float) -> None:
    waiting = ({7: "queued"}, {7: [job("queued")]})
    assert run(GitHub(waiting), limit=limit) == (
        f"the limit of {limit} s passed",
        limit,
    )


@pytest.mark.parametrize(
    "error",
    [
        OSError("offline"),
        TypeError("not a list"),
        ValueError("not JSON"),
        http.client.IncompleteRead(b""),
    ],
    ids=["network", "shape", "payload", "short-read"],
)
def test_main_starts_when_github_cannot_be_read(error: Exception) -> None:
    assert run(GitHub(error)) == ("GitHub could not be read", 60)


def test_one_failed_read_does_not_end_the_wait() -> None:
    waiting = ({7: "queued"}, {7: [job("queued")]})
    started = ({7: "in_progress"}, {7: [job("completed")]})
    states: list[State | Exception] = [
        OSError("a"),
        OSError("b"),
        waiting,
        OSError("c"),
        OSError("d"),
        started,
    ]
    assert run(GitHub(*states)) == ("no pull request is waiting", 150)


@pytest.mark.parametrize("payload", [[], {}, {"workflow_runs": {}}, {"workflow_runs": [1]}])
def test_an_unexpected_payload_is_a_failed_read(payload: object) -> None:
    with pytest.raises(TypeError, match="GitHub"):
        subject.waiting_pull_requests(lambda _: payload, datetime.now(UTC))


@pytest.mark.parametrize("known", ["run_started_at", "created_at"])
@pytest.mark.parametrize(("minutes", "expected"), [(0, [7]), (170, [7]), (190, []), (1440, [])])
def test_a_run_that_no_machine_takes_stops_holding_main(
    minutes: float, expected: list[int], known: str
) -> None:
    listed: Record = {"id": 7, "status": "queued", "run_started_at": None}
    listed[known] = started_ago(minutes=minutes)
    listing: Record = {"workflow_runs": [listed]}
    waiting = subject.waiting_pull_requests(
        lambda endpoint: listing if "/workflows/" in endpoint else {"jobs": []},
        datetime.now(UTC),
    )
    assert waiting == expected


@pytest.mark.parametrize("change", range(len(subject.ACTIVE_RUN) + 1))
@pytest.mark.parametrize(
    ("before", "after"),
    [("queued", "pending"), ("pending", "queued"), ("queued", "in_progress")],
)
def test_a_run_that_changes_during_a_poll_is_seen_once(
    before: str, after: str, change: int
) -> None:
    requests: list[str] = []

    def read(endpoint: str) -> object:
        if "/workflows/" not in endpoint:
            return {"jobs": [job("queued")]}
        status = before if len(requests) < change else after
        requests.append(endpoint)
        listed = [{"id": 7, "status": status, "run_started_at": started_ago()}]
        return {"workflow_runs": listed if f"status={status}&" in endpoint else []}

    assert subject.waiting_pull_requests(read, datetime.now(UTC)) == [7]


def test_a_missing_token_is_reported(
    monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    monkeypatch.delenv("GITHUB_TOKEN", raising=False)
    monkeypatch.setattr(sys, "argv", ["wait_for_pull_requests.py"])
    assert subject.main() == 2
    assert "GITHUB_TOKEN" in capsys.readouterr().err


@pytest.mark.parametrize("result", ["success", "failure", "cancelled", "skipped"])
@pytest.mark.parametrize("name", PUSHED_UNITY_JOBS)
def test_no_outcome_of_the_wait_skips_main_coverage(name: str, result: str) -> None:
    job = workflow_jobs("unity-tests.yml")[name]
    needs = cast("list[str]", job["needs"])
    assert "main-queue-wait" in needs
    context: Record = {
        "github": {"event_name": "push", "ref_protected": True},
        "inputs": {},
        "cancelled": False,
        "needs": {
            "matrix-config": {
                "result": "success",
                "outputs": {
                    "test-modes": '["editmode"]',
                    "superseded": "false",
                    "unity-skip": "false",
                    "combine-variants": "false",
                },
            },
            "runner-preflight": {"result": "success"},
            "main-queue-wait": {"result": result},
        },
    }
    assert evaluate(condition(job), context) is True


@pytest.mark.parametrize(
    ("event", "protected", "expected"),
    [
        ("push", True, True),
        ("push", False, False),
        ("pull_request", False, False),
        ("workflow_dispatch", True, False),
    ],
)
def test_only_a_push_to_a_protected_branch_waits(
    event: str, protected: bool, expected: bool
) -> None:
    job = workflow_jobs("unity-tests.yml")["main-queue-wait"]
    context: Record = {"github": {"event_name": event, "ref_protected": protected}}
    assert evaluate(condition(job), context) is expected
    assert job["runs-on"] == "ubuntu-latest"
    assert job["permissions"] == {"contents": "read", "actions": "read"}


def test_no_step_can_fail_the_job_or_outlast_it() -> None:
    job = workflow_jobs("unity-tests.yml")["main-queue-wait"]
    steps = cast("list[Record]", job["steps"])
    limit = re.search(
        r'"--limit-seconds", type=float, default=(\d+)', inspect.getsource(subject.main)
    )
    assert limit is not None
    minutes = [cast("int", step["timeout-minutes"]) for step in steps]
    assert int(limit[1]) < minutes[-1] * 60 <= int(limit[1]) + 60, (
        "a slow request must not add to it"
    )
    assert sum(minutes) < cast("int", job["timeout-minutes"])
    assert all(step["continue-on-error"] is True for step in steps)


def test_the_last_step_runs_this_script_with_a_token() -> None:
    """A broken command would only end the wait early, so nothing else would report it."""
    job = workflow_jobs("unity-tests.yml")["main-queue-wait"]
    step = cast("list[Record]", job["steps"])[-1]
    script = Path(subject.__file__).resolve().relative_to(ROOT).as_posix()
    assert step["run"] == (f"uv run --project scripts/python~ --locked --no-dev python {script}")
    assert step["env"] == {"GITHUB_TOKEN": "${{ github.token }}"}


def test_the_job_names_that_the_wait_reads_are_the_licensed_ones() -> None:
    jobs = workflow_jobs("unity-tests.yml")
    licensed = {
        name
        for name, job in jobs.items()
        if subject.LICENSED_JOB.fullmatch(
            str(job["name"]).replace("${{ matrix.unity-version }}", "6")
        )
    }
    assert licensed == set(PUSHED_UNITY_JOBS)


def test_compatibility_keeps_one_leg_at_a_time_without_the_wait() -> None:
    jobs = workflow_jobs("unity-compatibility.yml")
    assert "main-queue-wait" not in jobs
    assert "main-queue-wait" not in cast("list[str]", jobs["unity-tests"]["needs"])
    assert cast("Record", jobs["unity-tests"]["strategy"])["max-parallel"] == 1
