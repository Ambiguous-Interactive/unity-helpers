"""Pin when Unity Compatibility runs coalesce and when they keep a per-commit run."""

from __future__ import annotations

import sys
from pathlib import Path
from typing import cast

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from github_expression import evaluate

ROOT = Path(__file__).resolve().parents[2]
SHA = "0123456789abcdef0123456789abcdef01234567"


def concurrency() -> dict[str, str]:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/unity-compatibility.yml").read_text(encoding="utf-8")
    )
    return cast("dict[str, str]", workflow["concurrency"])


def context(event: str, message: str | None) -> dict[str, object]:
    return {
        "github": {
            "event_name": event,
            "sha": SHA,
            "event": {"head_commit": None if message is None else {"message": message}},
        }
    }


@pytest.mark.parametrize(
    ("event", "message", "group", "cancel"),
    [
        pytest.param("push", "Fix a drawer (#1450)", "unity-compatibility-main", False, id="merge"),
        pytest.param("push", None, "unity-compatibility-main", False, id="push-no-head-commit"),
        pytest.param(
            "push", "Mention release: notes (#1451)", "unity-compatibility-main", False, id="infix"
        ),
        pytest.param(
            "push", "release: 3.7.3 (#1452)\n\nbody", f"unity-compatibility-{SHA}", True, id="rel"
        ),
        pytest.param(
            "push", "Release: 3.7.3 (#1452)", f"unity-compatibility-{SHA}", True, id="rel-case"
        ),
        pytest.param("workflow_dispatch", None, f"unity-compatibility-{SHA}", True, id="dispatch"),
        pytest.param(
            "workflow_dispatch", "Fix (#1)", f"unity-compatibility-{SHA}", True, id="dispatch-msg"
        ),
    ],
)
def test_merges_coalesce_while_releases_and_dispatches_keep_their_commit(
    event: str, message: str | None, group: str, cancel: bool
) -> None:
    current = context(event, message)
    assert evaluate(concurrency()["group"], current) == group
    assert evaluate(concurrency()["cancel-in-progress"], current) is cancel


@pytest.mark.parametrize(
    ("expression", "expected"),
    [
        pytest.param("'a' && 'b'", "b", id="and-returns-right"),
        pytest.param("'' && 'b'", "", id="and-returns-left"),
        pytest.param("'' || 'b'", "b", id="or-returns-right"),
        pytest.param("!('A' == 'a')", False, id="case-insensitive-equality"),
        pytest.param("format('x-{0}-{1}', 'a', 'b')", "x-a-b", id="format"),
        pytest.param("github.missing.path == null", True, id="missing-is-null"),
        pytest.param("'it''s'", "it's", id="escaped-quote"),
    ],
)
def test_evaluator_follows_github_semantics(expression: str, expected: object) -> None:
    assert evaluate(expression, {"github": {}}) == expected


@pytest.mark.parametrize(
    "expression",
    ["contains('a', 'b')", "1 == 1", "'a' <= 'b'", "('a'", "github.sha github.sha"],
)
def test_evaluator_rejects_what_it_does_not_understand(expression: str) -> None:
    with pytest.raises(ValueError, match=r"."):
        evaluate(expression, {"github": {}})
