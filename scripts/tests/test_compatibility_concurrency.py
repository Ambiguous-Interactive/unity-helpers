"""Pin when Unity Compatibility runs coalesce and when they keep a per-commit run."""

from __future__ import annotations

import re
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
    # Mirrors the Actions push payload, whose commit objects carry no added/removed/modified.
    head = None if message is None else {"id": SHA, "message": message}
    return {"github": {"event_name": event, "sha": SHA, "event": {"head_commit": head}}}


PER_COMMIT = f"unity-compatibility-{SHA}"
SHARED = "unity-compatibility-main"
# This repository squash-merges with the PR title and body; release-prepare.yml writes this line.
SQUASH_BODY = "\n\n## Checklist\n\n- [ ] Squash-merge with the default `release: 3.7.3` title."


@pytest.mark.parametrize(
    ("event", "message", "group", "cancel"),
    [
        pytest.param("push", "Fix a drawer (#1450)", SHARED, False, id="merge"),
        pytest.param("push", None, SHARED, False, id="push-no-head-commit"),
        pytest.param("push", "Bump npm tooling (#1451)", SHARED, False, id="package-only"),
        pytest.param("push", "release: 3.7.3 (#1452)" + SQUASH_BODY, PER_COMMIT, True, id="rel"),
        pytest.param("push", "Release: 3.7.3 (#1452)", PER_COMMIT, True, id="rel-case"),
        pytest.param("push", "Ship 3.7.3 (#1452)" + SQUASH_BODY, PER_COMMIT, True, id="title-edit"),
        pytest.param("push", "Note the release: notes (#1)", PER_COMMIT, True, id="mention"),
        pytest.param("workflow_dispatch", None, PER_COMMIT, True, id="dispatch"),
        pytest.param("workflow_dispatch", "Fix (#1)", PER_COMMIT, True, id="dispatch-msg"),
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
        pytest.param("startsWith(github.missing, '')", True, id="null-reads-as-empty"),
        pytest.param("contains(github.files, 'PACKAGE.json')", True, id="contains-list"),
        pytest.param("contains(github.files, 'package')", False, id="contains-list-exact"),
        pytest.param("contains('package.json', 'AGE.j')", True, id="contains-substring"),
        pytest.param("!github.empty", False, id="empty-array-is-true"),
    ],
)
def test_evaluator_follows_github_semantics(expression: str, expected: object) -> None:
    assert evaluate(expression, {"github": {"files": ["package.json"], "empty": []}}) == expected


@pytest.mark.parametrize(
    "expression",
    [
        "fromJSON('[]')",
        "1 == 1",
        "'a' <= 'b'",
        "('a'",
        "github.sha github.sha",
        "github.missing == false",
        "'' == github.missing",
        "format('{0}', false)",
        "startsWith(false, 'f')",
        "format('{{0}}', 'x')",
        "format('a{b}')",
        "format('a}b')",
        "format('{1}', 'a')",
    ],
)
def test_evaluator_rejects_what_it_does_not_understand(expression: str) -> None:
    with pytest.raises(ValueError, match=r"."):
        evaluate(expression, {"github": {}})


# Matches dotted, bracketed and toJSON() forms alike.
OMITTED_PUSH_FIELDS = re.compile(
    r"\b(?:head_commit|commits)\b[^\n]*?\b(?:added|removed|modified)\b"
)


def test_no_workflow_reads_commit_file_lists_the_actions_payload_omits() -> None:
    """Actions push payloads carry no per-commit added/removed/modified lists.

    https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#push
    """
    readers = [
        path.relative_to(ROOT).as_posix()
        for path in sorted((ROOT / ".github").rglob("*.y*ml"))
        if OMITTED_PUSH_FIELDS.search(path.read_text(encoding="utf-8"))
    ]
    assert readers == []


def test_release_pull_request_body_carries_the_release_marker() -> None:
    """The edited-title fallback above depends on this generated body line."""
    workflow = (ROOT / ".github/workflows/release-prepare.yml").read_text(encoding="utf-8")
    assert 'echo "- [ ] Squash-merge with the default \\`release: ${VERSION}\\` title."' in workflow
