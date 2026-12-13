"""Selected-modes timing collection must treat degenerate durations as unavailable."""

from __future__ import annotations

import sys
from pathlib import Path
from typing import TYPE_CHECKING

if TYPE_CHECKING:
    import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import ci_feedback_cohort
from ci_feedback_cohort import selected_modes


def job(
    created: str | None,
    started: str | None,
    completed: str | None,
    runner: str | None = "runner-1",
) -> dict[str, object]:
    return {
        "name": "Unity 6000.6.0f1 (selected modes)",
        "created_at": created,
        "started_at": started,
        "completed_at": completed,
        "runner_name": runner,
    }


def install_fetch(
    monkeypatch: pytest.MonkeyPatch, runs_by_head: dict[str, list[dict[str, object]]]
) -> None:
    def fake_fetch(url: str, _token: str) -> tuple[object, str]:
        if "/actions/runs?" in url:
            for head, runs in runs_by_head.items():
                if head in url:
                    return {"workflow_runs": runs}, ""
            return {"workflow_runs": []}, ""
        for runs in runs_by_head.values():
            for run in runs:
                if f"/actions/runs/{run['id']}/jobs" in url:
                    return {"jobs": run["jobs"]}, ""
        return {}, ""

    monkeypatch.setattr(ci_feedback_cohort, "fetch", fake_fetch)


def unity_run(run_id: int, jobs: list[dict[str, object]]) -> dict[str, object]:
    return {"id": run_id, "name": "Unity Tests", "jobs": jobs}


def test_negative_duration_is_unavailable(monkeypatch: pytest.MonkeyPatch) -> None:
    install_fetch(
        monkeypatch,
        {
            "head-a": [
                unity_run(
                    1,
                    [
                        job(
                            "2026-01-01T00:00:00Z",
                            "2026-01-01T00:01:00Z",
                            "2026-01-01T00:00:59Z",
                            runner=None,
                        )
                    ],
                )
            ]
        },
    )
    assert selected_modes("token", "owner/repo", "head-a") == (None, None, None)


def test_zero_duration_is_unavailable(monkeypatch: pytest.MonkeyPatch) -> None:
    install_fetch(
        monkeypatch,
        {
            "head-a": [
                unity_run(
                    1,
                    [
                        job(
                            "2026-01-01T00:00:00Z",
                            "2026-01-01T00:01:00Z",
                            "2026-01-01T00:01:00Z",
                            runner=None,
                        )
                    ],
                )
            ]
        },
    )
    assert selected_modes("token", "owner/repo", "head-a") == (None, None, None)


def test_degenerate_job_falls_through_to_valid_run(monkeypatch: pytest.MonkeyPatch) -> None:
    install_fetch(
        monkeypatch,
        {
            "head-a": [
                unity_run(
                    1,
                    [
                        job(
                            "2026-01-01T00:00:00Z",
                            "2026-01-01T00:01:00Z",
                            "2026-01-01T00:00:59Z",
                            runner=None,
                        )
                    ],
                ),
                unity_run(
                    2,
                    [
                        job(
                            "2026-01-01T00:02:00Z",
                            "2026-01-01T00:03:00Z",
                            "2026-01-01T00:10:00Z",
                        )
                    ],
                ),
            ]
        },
    )
    assert selected_modes("token", "owner/repo", "head-a") == (420.0, 60.0, "runner-1")


def test_negative_queue_is_unavailable_but_duration_kept(monkeypatch: pytest.MonkeyPatch) -> None:
    install_fetch(
        monkeypatch,
        {
            "head-a": [
                unity_run(
                    1,
                    [
                        job(
                            "2026-01-01T00:05:00Z",
                            "2026-01-01T00:01:00Z",
                            "2026-01-01T00:10:00Z",
                        )
                    ],
                )
            ]
        },
    )
    assert selected_modes("token", "owner/repo", "head-a") == (540.0, None, "runner-1")


def test_normal_timing_unchanged(monkeypatch: pytest.MonkeyPatch) -> None:
    install_fetch(
        monkeypatch,
        {
            "head-a": [
                unity_run(
                    1,
                    [
                        job(
                            "2026-01-01T00:00:00Z",
                            "2026-01-01T00:02:30Z",
                            "2026-01-01T00:12:30Z",
                        )
                    ],
                )
            ]
        },
    )
    assert selected_modes("token", "owner/repo", "head-a") == (600.0, 150.0, "runner-1")
