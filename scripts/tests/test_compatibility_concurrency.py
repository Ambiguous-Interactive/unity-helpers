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


def concurrency() -> dict[str, object]:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/unity-compatibility.yml").read_text(encoding="utf-8")
    )
    return cast("dict[str, object]", workflow["concurrency"])


def context(event: str, message: str | None) -> dict[str, object]:
    # Mirrors the Actions push payload, whose commit objects carry no added/removed/modified.
    head = None if message is None else {"id": SHA, "message": message}
    return {"github": {"event_name": event, "sha": SHA, "event": {"head_commit": head}}}


PER_COMMIT = f"unity-compatibility-{SHA}"
SHARED = "unity-compatibility-main"
# This repository squash-merges with the PR title and body; release-prepare.yml writes this line.
SQUASH_BODY = "\n\n## Checklist\n\n- [ ] Squash-merge with the default `release: 3.7.3` title."


@pytest.mark.parametrize(
    ("event", "message", "group"),
    [
        pytest.param("push", "Fix a drawer (#1450)", SHARED, id="merge"),
        pytest.param("push", None, SHARED, id="push-no-head-commit"),
        pytest.param("push", "Bump npm tooling (#1451)", SHARED, id="package-only"),
        pytest.param("push", "release: 3.7.3 (#1452)" + SQUASH_BODY, PER_COMMIT, id="rel"),
        pytest.param("push", "Release: 3.7.3 (#1452)", PER_COMMIT, id="rel-case"),
        pytest.param("push", "Ship 3.7.3 (#1452)" + SQUASH_BODY, PER_COMMIT, id="title-edit"),
        pytest.param("push", "Note the release: notes (#1)", PER_COMMIT, id="mention"),
        pytest.param("workflow_dispatch", None, PER_COMMIT, id="dispatch"),
        pytest.param("workflow_dispatch", "Fix (#1)", PER_COMMIT, id="dispatch-msg"),
    ],
)
def test_merges_coalesce_while_releases_and_dispatches_keep_their_commit(
    event: str, message: str | None, group: str
) -> None:
    assert evaluate(str(concurrency()["group"]), context(event, message)) == group


def test_no_run_cancels_an_active_licensed_run() -> None:
    assert concurrency()["cancel-in-progress"] is False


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
        pytest.param(
            'fromJSON(\'["editmode","standalone"]\')',
            ("editmode", "standalone"),
            id="from-json-list",
        ),
        pytest.param("fromJSON('[]')", (), id="from-json-empty-list"),
        pytest.param(
            "contains(fromJSON('[\"editmode\"]'), 'EDITMODE')", True, id="from-json-contains"
        ),
        pytest.param("toJSON('source-runner')", '"source-runner"', id="to-json-string"),
        pytest.param("toJSON(github.files)", '["package.json"]', id="to-json-list"),
        pytest.param(
            "fromJSON(format('[\"Windows\",{0}]', toJSON('source-runner')))",
            ("Windows", "source-runner"),
            id="from-json-composes-with-format",
        ),
        pytest.param("1 == 1", True, id="integer-equality"),
        pytest.param("150 && 1 || 120", 1, id="integer-operands"),
        pytest.param("false && 150 || 120", 120, id="integer-fallback"),
        pytest.param(
            "github.missing == 'true'", False, id="missing-compared-with-non-numeric-string"
        ),
        pytest.param("github.missing == '0'", True, id="missing-compared-with-numeric-zero"),
        pytest.param("github.missing == ''", True, id="missing-compared-with-empty-string"),
        pytest.param("null == ''", True, id="null-compared-with-empty-string"),
        pytest.param("github.missing != ''", False, id="missing-not-equal-empty-string"),
        pytest.param("null == ' 0 '", True, id="null-compared-with-padded-zero"),
        pytest.param("null == '\t0\n'", True, id="null-compared-with-whitespace-zero"),
        pytest.param("null == ' 1 '", False, id="null-compared-with-padded-one"),
        pytest.param("null == '  '", True, id="null-compared-with-whitespace-only"),
        pytest.param("null == '+0'", True, id="null-compared-with-plus-zero"),
        pytest.param("null == '00'", True, id="null-compared-with-leading-zero"),
        pytest.param("null == '0x0'", True, id="null-compared-with-hex-zero"),
        pytest.param("null == '0o0'", True, id="null-compared-with-octal-zero"),
        pytest.param("null == '.0'", True, id="null-compared-with-leading-decimal-zero"),
        pytest.param("null == '+1'", False, id="null-compared-with-plus-one"),
        pytest.param("null == '01'", False, id="null-compared-with-leading-zero-one"),
        pytest.param("null == '0x1'", False, id="null-compared-with-hex-one"),
        pytest.param("null == '0o1'", False, id="null-compared-with-octal-one"),
        pytest.param("9007199254740991 == 9007199254740991", True, id="max-safe-integer"),
        pytest.param("toJSON(null)", "null", id="to-json-null"),
        pytest.param("always()", True, id="always"),
    ],
)
def test_evaluator_follows_github_semantics(expression: str, expected: object) -> None:
    assert evaluate(expression, {"github": {"files": ["package.json"], "empty": []}}) == expected


@pytest.mark.parametrize(
    ("expression", "context", "expected"),
    [
        pytest.param("cancelled()", {"cancelled": True}, True, id="cancelled-true"),
        pytest.param("cancelled()", {"cancelled": False}, False, id="cancelled-false"),
        pytest.param("cancelled()", {}, False, id="cancelled-missing"),
        pytest.param("success()", {"success": True}, True, id="success-true"),
        pytest.param("failure()", {"failure": True}, True, id="failure-true"),
        pytest.param("failure()", {"failure": False}, False, id="failure-false"),
        pytest.param(
            "!cancelled() && success()",
            {"cancelled": False, "success": True},
            True,
            id="status-composition",
        ),
        pytest.param(
            "format('{0}', github.event_name)",
            {"github": {"event_name": "push"}},
            "push",
            id="format-context",
        ),
    ],
)
def test_evaluator_status_helpers_read_context(
    expression: str, context: dict[str, object], expected: object
) -> None:
    assert evaluate(expression, context) == expected


def test_evaluator_short_circuits_unselected_operands() -> None:
    assert (
        evaluate(
            "github.event_name != 'pull_request' || "
            "contains(fromJSON(needs.matrix-config.outputs.test-modes), 'editmode')",
            {"github": {"event_name": "push"}},
        )
        is True
    )
    assert evaluate("false && fromJSON('[not json')", {}) is False
    assert evaluate("true || fromJSON('[not json')", {}) is True
    assert evaluate("true || startsWith(false, 'f')", {}) is True
    assert evaluate("'left' || fromJSON('[not json')", {}) == "left"
    assert evaluate("'' && fromJSON('[not json')", {}) == ""
    assert evaluate("true || github.object", {"github": {"object": {"a": 1}}}) is True
    for expression in (
        "true && fromJSON('[not json')",
        "false || fromJSON('[not json')",
        "false || startsWith(false, 'f')",
        "false || github.object",
    ):
        with pytest.raises(ValueError, match=r"."):
            evaluate(expression, {"github": {"object": {"a": 1}}})
    for expression in (
        "true || toJSON(,)",
        "true || startsWith('a')",
        "true || unknown()",
        "false && (",
    ):
        with pytest.raises(ValueError, match=r"."):
            evaluate(expression, {})


@pytest.mark.parametrize(
    "value",
    [
        pytest.param(chr(0x0661), id="arabic-indic-one"),
        pytest.param(chr(0x0660), id="arabic-indic-zero"),
        pytest.param(chr(0xFF11) + chr(0xFF12) + chr(0xFF13), id="fullwidth-digits"),
    ],
)
def test_evaluator_does_not_coerce_unicode_digits_to_zero(value: str) -> None:
    assert evaluate("github.value == null", {"github": {"value": value}}) is False
    assert evaluate("github.value != null", {"github": {"value": value}}) is True


@pytest.mark.parametrize(
    ("expression", "context"),
    [
        pytest.param("9007199254740992 == 9007199254740992", {}, id="unsafe-literal"),
        pytest.param("-9007199254740992", {}, id="unsafe-negative-literal"),
        pytest.param("fromJSON('9007199254740992')", {}, id="unsafe-from-json"),
        pytest.param(
            "github.value == null",
            {"github": {"value": 9007199254740992}},
            id="unsafe-context-integer",
        ),
    ],
)
def test_evaluator_rejects_unsafe_integer_precision(
    expression: str, context: dict[str, object]
) -> None:
    with pytest.raises(ValueError, match=r"."):
        evaluate(expression, context)


@pytest.mark.parametrize(
    "expression",
    [
        "fromJSON('[')",
        "fromJSON('{\"a\":1}')",
        "fromJSON('[1]')",
        "fromJSON('[null]')",
        "toJSON()",
        "toJSON(,)",
        "always('x')",
        "cancelled(true)",
        "success('yes')",
        "1.5 == 1.5",
        "'a' <= 'b'",
        "('a'",
        "github.sha github.sha",
        "github.missing == false",
        "false == github.missing",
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
