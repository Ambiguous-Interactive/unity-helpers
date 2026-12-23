"""Replay frozen JavaScript decisions and exercise the matrix command's file contract."""

from __future__ import annotations

import hashlib
import json
import os
import re
import subprocess
import sys
from functools import partial
from itertools import product
from pathlib import Path
from typing import TYPE_CHECKING

import pytest

if TYPE_CHECKING:
    from collections.abc import Callable

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unity"))
import resolve_test_matrix as resolver
from check_runner import resolve_bash

ROOT = Path(__file__).resolve().parents[2]
CLI = ROOT / "scripts/unity/resolve_test_matrix.py"
CANONICAL = ["2021.3.45f1", "2022.3.45f1", "6000.5.2f1", "6000.6.0f1"]
MATRIX_ENV = {
    "INPUT_UNITY_VERSION": "",
    "INPUT_TEST_MODE": "",
    "INPUT_ACCEPTANCE": "",
    "INPUT_UNITY_COVERAGE": "",
    "GITHUB_EVENT_NAME": "",
    "AGENT_CHECK_BASE": "",
    "GITHUB_OUTPUT": "",
    "GITHUB_STEP_SUMMARY": "",
}
FIXTURE_HASH = "ead79f7d484dbd20db0b6635267c3946a74a0a2835655d7a73c9dd23497050b5"
FAILURE = "[resolve-test-matrix] "


def record(operation: Callable[[], object], lines: list[str]) -> None:
    try:
        payload = {"result": operation()}
    except ValueError as error:
        payload = {"error": str(error)}
    lines.append(json.dumps(payload, separators=(",", ":"), ensure_ascii=False))


def test_frozen_javascript_results() -> None:
    versions: tuple[object, ...] = (
        CANONICAL,
        [CANONICAL[0], CANONICAL[3]],
        [CANONICAL[3]],
        [CANONICAL[1]],
        [],
        [CANONICAL[3], CANONICAL[3]],
        [" " + CANONICAL[3]],
        [3, None],
        {},
        None,
        ["\u03b1.\u03b2", CANONICAL[3]],
    )
    requests = (
        "",
        *CANONICAL,
        "  6000.6.0f1 ",
        "\ufeff6000.6.0f1\u00a0",
        "6000.7.24f1",
        "\u03b1.\u03b2",
    )
    modes = (
        "",
        "all",
        "editmode",
        "playmode",
        "standalone",
        " browser ",
        " PLAYMODE ",
        " playmode ",
    )
    acceptance = (
        "",
        "none",
        "nullableconsumer",
        "wproto",
        "intmap",
        "sentinel",
        "serialization",
        "unknown",
        "\t wproto ",
    )
    changed_files: tuple[list[str], ...] = (
        [],
        ["README.md"],
        ["docs/guides/first-launch.md"],
        ["Runtime/Calculation.cs"],
        ["Editor/Calculation.cs"],
        ["Runtime/Serialization/WProto.cs"],
        ["unknown.xyz"],
        ["Tests/Runtime/Calculation.cs"],
        ["docs/note.md", "Runtime/Core/Pool.cs"],
    )
    lines: list[str] = []
    for candidates in versions:
        for version, mode, requested in product(requests, modes, acceptance):
            record(
                partial(resolver.resolve_test_matrix, candidates, version, mode, requested),
                lines,
            )
        record(partial(resolver.latest_version, candidates), lines)
        record(partial(resolver.resolve_compatibility_matrix, candidates), lines)
    for files in changed_files:
        record(partial(resolver.resolve_pull_request_matrix, CANONICAL, files), lines)
    assert len(lines) == 7_159
    assert hashlib.sha256(("\n".join(lines) + "\n").encode("utf-8")).hexdigest() == FIXTURE_HASH


@pytest.mark.parametrize(
    "acceptance",
    [
        "none",
        "sentinel",
        "serialization",
        "nullableconsumer",
        "intmap",
        "all",
        "borrowed",
        "wproto",
    ],
)
@pytest.mark.parametrize("version", ["", *CANONICAL])
def test_manual_measurements_keep_ordinary_qualification(acceptance: str, version: str) -> None:
    environment = {
        "GITHUB_EVENT_NAME": "workflow_dispatch",
        "INPUT_UNITY_VERSION": version,
        "INPUT_TEST_MODE": "editmode",
        "INPUT_ACCEPTANCE": acceptance,
    }
    endpoints = {CANONICAL[0], CANONICAL[-1]}
    if acceptance in {"nullableconsumer", "wproto"} and version and version not in endpoints:
        with pytest.raises(ValueError, match="requires its pinned floor or latest"):
            resolver.select_matrix(CANONICAL, environment, ROOT)
        return

    matrix = resolver.select_matrix(CANONICAL, environment, ROOT)
    ordinary = [version] if version else CANONICAL
    assert matrix["unity-versions"] == ordinary
    assert matrix["unity-exclusions"] == [
        {"unity-version": candidate} for candidate in CANONICAL if candidate not in ordinary
    ]
    assert matrix["test-modes"] == (
        ["editmode"] if acceptance == "none" else ["editmode", "standalone"]
    )
    if acceptance in {"intmap", "all", "borrowed", "wproto"}:
        measured = set(ordinary)
        if acceptance == "wproto":
            measured &= endpoints
        assert matrix.get("measurement-exclusions") == [
            {"unity-version": candidate} for candidate in CANONICAL if candidate not in measured
        ]
    else:
        assert "measurement-exclusions" not in matrix


def test_measurement_selection_rejects_empty_and_unknown_campaigns() -> None:
    environment = {"GITHUB_EVENT_NAME": "workflow_dispatch", "INPUT_ACCEPTANCE": "wproto"}
    with pytest.raises(ValueError, match="no eligible"):
        resolver.select_matrix(CANONICAL[1:-1], environment, ROOT)
    with pytest.raises(ValueError, match="Unsupported Unity acceptance"):
        resolver.select_matrix(CANONICAL, {**environment, "INPUT_ACCEPTANCE": "unlisted"}, ROOT)


def run_cli(environment: dict[str, str], directory: Path) -> subprocess.CompletedProcess[bytes]:
    return subprocess.run(
        [sys.executable, str(CLI)],
        cwd=directory,
        env={**os.environ, **MATRIX_ENV, **environment},
        check=False,
        capture_output=True,
        timeout=20,
    )


@pytest.mark.parametrize(
    ("event", "coverage", "test_mode", "expected_modes"),
    [
        ("push", "", "editmode", ["editmode", "playmode", "standalone"]),
        (
            "workflow_dispatch",
            "compatibility",
            "standalone",
            ["editmode", "playmode", "standalone"],
        ),
        ("workflow_dispatch", "", "playmode", ["playmode"]),
    ],
)
def test_cli_appends_ordered_lf_matrix_and_summary(
    tmp_path: Path,
    event: str,
    coverage: str,
    test_mode: str,
    expected_modes: list[str],
) -> None:
    out, summary = tmp_path / "matrix output", tmp_path / "step summary"
    out.write_bytes(b"previous=kept\n")
    summary.write_bytes(b"# Retained\n\n")
    versions: list[str] = json.loads((ROOT / ".github/unity-versions.json").read_bytes())["all"]
    assert len(versions) >= 2
    expected = (
        versions[:-1]
        if coverage == "compatibility"
        else versions[-1:]
        if event == "push"
        else versions
    )
    result = run_cli(
        {
            "GITHUB_EVENT_NAME": event,
            "INPUT_UNITY_COVERAGE": coverage,
            "INPUT_TEST_MODE": test_mode,
            "GITHUB_OUTPUT": str(out),
            "GITHUB_STEP_SUMMARY": str(summary),
        },
        tmp_path,
    )
    assert (result.returncode, result.stdout, result.stderr) == (0, b"", b"")
    exclusions = [
        {"unity-version": candidate} for candidate in versions if candidate not in expected
    ]
    selected = {
        "unity-versions": expected,
        "unity-exclusions": exclusions,
        "test-modes": expected_modes,
    }
    assert out.read_bytes() == b"previous=kept\n" + "".join(
        key + "=" + json.dumps(value, separators=(",", ":")) + "\n"
        for key, value in selected.items()
    ).encode("utf-8")
    assert summary.read_bytes() == (
        "# Retained\n\n### Selected Unity coverage\n\n"
        + json.dumps(selected, separators=(",", ":"))
        + "\n\nSINGLE_THREADED follows the selected modes. Package export smoke runs on the release editor leg. "
        "Unselected versions and modes are not validated by this run. Older editors run in Unity "
        "Compatibility; default manual dispatch retains full qualification.\n"
    ).encode("utf-8")


@pytest.mark.parametrize(
    ("environment", "error"),
    [
        (
            {"INPUT_UNITY_VERSION": "9999.1.1f1"},
            "Unsupported Unity version: 9999.1.1f1",
        ),
        ({"INPUT_TEST_MODE": "browser"}, "Unsupported Unity test mode: browser"),
        (
            {"GITHUB_EVENT_NAME": "pull_request"},
            "PR matrix selection requires the immutable PR base SHA",
        ),
        (
            {"GITHUB_EVENT_NAME": "pull_request", "AGENT_CHECK_BASE": "0" * 40},
            "Affected inventory failed:",
        ),
        (
            {"GITHUB_OUTPUT": ""},
            "GITHUB_OUTPUT is required to publish the Unity test matrix.",
        ),
    ],
)
def test_invalid_matrix_keeps_both_output_files(
    tmp_path: Path, environment: dict[str, str], error: str
) -> None:
    out, summary = tmp_path / "output", tmp_path / "summary"
    for path in (out, summary):
        path.write_bytes(b"retained\n")
    result = run_cli(
        {"GITHUB_OUTPUT": str(out), "GITHUB_STEP_SUMMARY": str(summary), **environment},
        tmp_path,
    )
    assert result.returncode == 1
    assert result.stdout == b""
    assert result.stderr.decode("utf-8").startswith(FAILURE + error)
    assert out.read_bytes() == summary.read_bytes() == b"retained\n"


def test_summary_failure_retains_already_published_matrix(tmp_path: Path) -> None:
    out, summary = tmp_path / "output", tmp_path / "summary-directory"
    summary.mkdir()
    result = run_cli({"GITHUB_OUTPUT": str(out), "GITHUB_STEP_SUMMARY": str(summary)}, tmp_path)
    assert result.returncode == 1
    assert result.stderr.decode("utf-8").startswith(FAILURE)
    assert out.read_bytes().startswith(b"unity-versions=")
    assert out.read_bytes().endswith(b'test-modes=["editmode","playmode","standalone"]\n')


def test_both_matrix_steps_run_the_provisioned_locked_command() -> None:
    for filename in ("unity-tests.yml", "unity-compatibility.yml"):
        workflow = (ROOT / ".github/workflows" / filename).read_text(encoding="utf-8")
        resolve = workflow.index("      - name: Resolve dispatch overrides")
        step = workflow[resolve:].split("\n      - name: ")[0]
        assert "AGENT_CHECK_BASE: ${{ github.event.pull_request.base.sha }}" in step
        assert (
            "run: uv run --quiet --project scripts/python~ --locked --no-dev "
            "python scripts/unity/resolve_test_matrix.py"
        ) in step
        assert workflow.index("Setup Python tooling for matrix validation") < resolve


def pull_request_matrix(files: list[str], root: Path = ROOT) -> resolver.Matrix:
    return resolver.resolve_pull_request_matrix(CANONICAL, files, root=root)


@pytest.mark.parametrize(
    ("files", "required"),
    [
        pytest.param([".llm/context.md", ".llm/skills/maintain-plan.md"], "false", id="llm-only"),
        pytest.param([".llm/skills/removed-skill.md"], "false", id="deleted-llm-file"),
        pytest.param([".agents/skills/create-test/SKILL.md"], "false", id="agent-skill-stub"),
        pytest.param([".claude/settings.json"], "false", id="claude-settings"),
        pytest.param([".devcontainer/devcontainer.json"], "false", id="devcontainer"),
        pytest.param([".github/ISSUE_TEMPLATE/bug_report.yml"], "false", id="issue-template"),
        pytest.param([".github/pull_request_template.md"], "false", id="github-markdown"),
        pytest.param([".github/workflows/local-gates.yml"], "false", id="non-unity-workflow"),
        pytest.param(["AGENTS.md", "CLAUDE.md"], "false", id="root-markdown-with-meta"),
        pytest.param([".llm/context.md", "AGENTS.md"], "false", id="guidance-and-root-markdown"),
        pytest.param(
            ["Tests/InternalDocs/documentation-image-manifest.md"],
            "true",
            id="internal-docs-manifest-read-by-tests",
        ),
        pytest.param(["docs/index.md"], "true", id="docs-markdown"),
        pytest.param([".llm/context.md", "docs/index.md"], "true", id="guidance-and-docs"),
        pytest.param(["scripts/lint_jsonutility.py"], "true", id="non-unity-script"),
        pytest.param(["scripts/tests/test_agent_check.py"], "true", id="script-test"),
        pytest.param(["scripts/unity/resolve_test_matrix.py"], "true", id="unity-script"),
        pytest.param(["scripts/python~/pyproject.toml"], "true", id="unity-python-project"),
        pytest.param([".github/workflows/unity-tests.yml"], "true", id="unity-workflow"),
        pytest.param([".github/workflows/unity-new.yml"], "true", id="new-unity-workflow"),
        pytest.param([".github/workflows/nested/local.yml"], "true", id="nested-workflow-path"),
        pytest.param([".github/actions/setup-python-tools/action.yml"], "true", id="unity-action"),
        pytest.param([".github/unity-versions.json"], "true", id="github-configuration"),
        pytest.param(["README.md"], "true", id="smoke-staged-readme"),
        pytest.param(["CHANGELOG.md"], "true", id="smoke-staged-changelog"),
        pytest.param(["NEW-PAGE.md"], "true", id="root-markdown-without-meta"),
        pytest.param(["AGENTS.md.meta"], "true", id="root-markdown-meta"),
        pytest.param(
            ["docs/index.md", "Runtime/Core/Helper/ElapsedTime.cs"],
            "true",
            id="docs-and-runtime",
        ),
        pytest.param(["Runtime/Core/Helper/ElapsedTime.cs.meta"], "true", id="runtime-meta"),
        pytest.param(["Samples~/README.md"], "true", id="sample-markdown"),
        pytest.param(["unknown.xyz"], "true", id="unknown"),
        pytest.param([], "true", id="empty"),
    ],
)
def test_pull_request_skips_unity_only_for_allowlisted_files(
    files: list[str], required: str
) -> None:
    matrix = pull_request_matrix(files)
    assert matrix.get("unity-required") == required
    classification = matrix.get("unity-inputs", [])
    assert [file for file, _ in classification] == sorted(files)
    assert matrix.get("unity-inputs-count") == len(files)
    if required == "false":
        assert matrix["test-modes"] == []
        assert matrix.get("coverage") == "none"
        assert str(matrix.get("reason")).startswith("no Unity-consumable file changed: ")
        assert resolver.UNITY_INPUT not in {label for _, label in classification}
    else:
        assert matrix["test-modes"]
        assert matrix.get("coverage") != "none"
        assert not files or resolver.UNITY_INPUT in {label for _, label in classification}


def write(root: Path, name: str, text: str = "content\n") -> None:
    path = root / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def test_workflows_a_unity_workflow_calls_are_never_skippable(tmp_path: Path) -> None:
    write(
        tmp_path,
        ".github/workflows/unity-tests.yml",
        "jobs:\n  shared:\n    uses: ./.github/workflows/shared-setup.yml\n",
    )
    for name in ("shared-setup.yml", "other.yml"):
        write(tmp_path, f".github/workflows/{name}")
    files = [".github/workflows/other.yml", ".github/workflows/shared-setup.yml"]
    assert pull_request_matrix(files, tmp_path).get("unity-inputs") == [
        [files[0], "non-Unity workflow"],
        [files[1], resolver.UNITY_INPUT],
    ]


def test_unavailable_unity_workflows_run_unity(tmp_path: Path) -> None:
    write(tmp_path, ".llm/context.md")
    matrix = pull_request_matrix([".llm/context.md"], tmp_path)
    assert matrix.get("unity-required") == "true"
    assert matrix["test-modes"] == ["editmode", "playmode"]
    assert "; Unity inputs unavailable: No Unity workflow" in str(matrix.get("reason"))
    assert matrix.get("unity-inputs") == [[".llm/context.md", resolver.UNITY_INPUT]]


@pytest.mark.parametrize(
    ("extra", "required"),
    [
        pytest.param(0, "false", id="at-limit-skips"),
        pytest.param(1, "true", id="over-limit-runs"),
    ],
)
def test_only_a_fully_listed_change_set_can_skip(extra: int, required: str) -> None:
    files = [
        f".llm/generated/{index:04}.md" for index in range(resolver.UNITY_INPUTS_LIMIT + extra)
    ]
    matrix = pull_request_matrix(files)
    assert matrix.get("unity-required") == required
    assert matrix.get("unity-inputs-count") == len(files)
    assert len(matrix.get("unity-inputs", [])) == resolver.UNITY_INPUTS_LIMIT


@pytest.mark.parametrize(
    ("call", "missing"),
    [
        pytest.param("uses: ./.github/workflows/shared.yml", False, id="nested-call"),
        pytest.param("uses: ./.github/workflows/shared.yml", True, id="unreadable-call"),
        pytest.param('uses: "./.github/workflows/shared.yml"', False, id="double-quoted"),
        pytest.param("'uses': './.github/workflows/shared.yml'", False, id="single-quoted"),
        pytest.param('"uses": "./.github/workflows/shared.yml"', False, id="quoted-key"),
    ],
)
def test_transitively_called_workflows_are_never_skippable(
    tmp_path: Path, call: str, missing: bool
) -> None:
    write(tmp_path, ".github/workflows/unity-tests.yml", f"jobs:\n  shared:\n    {call}\n")
    write(
        tmp_path,
        ".github/workflows/shared.yml",
        "jobs:\n  nested:\n    uses: ./.github/workflows/nested.yml\n"
        "  again:\n    uses: ./.github/workflows/unity-tests.yml\n",
    )
    if not missing:
        write(tmp_path, ".github/workflows/nested.yml")
    write(tmp_path, ".github/workflows/other.yml")
    files = [".github/workflows/nested.yml", ".github/workflows/other.yml"]
    labels = [label for _, label in pull_request_matrix(files, tmp_path).get("unity-inputs", [])]
    expected_other = resolver.UNITY_INPUT if missing else "non-Unity workflow"
    assert labels == [resolver.UNITY_INPUT, expected_other]


@pytest.mark.parametrize("event", ["push", "workflow_dispatch", "schedule", "merge_group"])
def test_non_pull_request_events_never_carry_a_skip(event: str) -> None:
    matrix = resolver.select_matrix(CANONICAL, {**MATRIX_ENV, "GITHUB_EVENT_NAME": event}, ROOT)
    assert "unity-required" not in matrix
    assert matrix["test-modes"] == ["editmode", "playmode", "standalone"]


def test_skip_decision_publishes_outputs_and_summary(tmp_path: Path) -> None:
    out, summary = tmp_path / "output", tmp_path / "summary"
    matrix = pull_request_matrix([".llm/context.md"])
    resolver.publish_matrix(
        matrix, {"GITHUB_OUTPUT": str(out), "GITHUB_STEP_SUMMARY": str(summary)}
    )
    lines = out.read_text(encoding="utf-8").splitlines()
    assert "test-modes=[]" in lines
    assert "unity-required=false" in lines
    assert "unity-inputs-count=1" in lines
    assert 'unity-inputs=[[".llm/context.md","agent guidance (.llm)"]]' in lines
    assert summary.read_text(encoding="utf-8").endswith(resolver.SKIPPED_SUMMARY)


def test_no_path_a_unity_workflow_or_its_actions_runs_is_skippable() -> None:
    workflows = sorted((ROOT / ".github/workflows").glob("unity-*.yml"))
    assert workflows
    sources = [path.read_text(encoding="utf-8") for path in workflows]
    actions = {
        action
        for text in sources
        for action in re.findall(r"uses: \./(\.github/actions/[\w.-]+)", text)
    }
    assert ".github/actions/print-self-hosted-runner-diagnostics" in actions
    sources += [(ROOT / action / "action.yml").read_text(encoding="utf-8") for action in actions]
    code = [re.sub(r"(?m)^[ \t]*#.*$", "", text) for text in sources]
    named = {
        match.removeprefix("./")
        for text in code
        for match in re.findall(
            r"(?:\./)?(?:scripts|docs|\.github|\.llm|\.agents|\.claude|"
            r"\.devcontainer)/[\w./~-]+\.\w+",
            text,
        )
    }
    existing = sorted(name for name in named if (ROOT / name).is_file())
    assert {
        "scripts/lint_unity_test_modules.py",
        "scripts/unity/lib/native-global-flags.ps1",
        "scripts/unity/resolve_test_matrix.py",
    } <= set(existing)
    for name in existing:
        assert pull_request_matrix([name]).get("unity-required") == "true", name


def test_unity_sources_read_no_allowlisted_tree() -> None:
    hidden = re.compile(r"[\"/](?:\.llm|\.agents|\.claude|\.devcontainer|\.github)[/\"]")
    readers = [
        str(path.relative_to(ROOT))
        for tree in ("Runtime", "Editor", "Tests")
        for path in sorted((ROOT / tree).rglob("*.cs"))
        if any(
            hidden.search(line) and "///" not in line and "see " not in line
            for line in path.read_text(encoding="utf-8").splitlines()
        )
    ]
    assert readers == []


def workflow_job(name: str) -> str:
    workflow = (ROOT / ".github/workflows/unity-tests.yml").read_text(encoding="utf-8")
    block = re.search(rf"(?ms)^  {name}:\n(.*?)(?=^  [\w-]+:\n|\Z)", workflow)
    assert block, name
    return block[1]


def gate_program(job: str, step: str | None = None) -> str:
    block = workflow_job(job)
    if step is not None:
        block = block[block.index(f"      - name: {step}\n") :]
    body = re.search(r"(?m)^        run: \|\n((?:(?: {10}[^\n]*)?\n)+)", block)
    assert body
    return re.sub(r"(?m)^ {10}", "", body[1])


SKIP_EXPRESSION = (
    "          UNITY_SKIPPED: ${{ github.event_name == 'pull_request' && "
    "needs.matrix-config.result == 'success' && "
    "needs.matrix-config.outputs.unity-skip == 'true' }}\n"
)


def test_every_unity_gate_reads_the_same_resolver_decision() -> None:
    for job in (
        "unity-tests-aggregate",
        "unity-ci-success",
    ):
        assert SKIP_EXPRESSION in workflow_job(job), job
        assert "      - matrix-config\n" in workflow_job(job), job
    for job in ("unity-tests",):
        assert (
            "        !(github.event_name == 'pull_request' && "
            "needs.matrix-config.outputs.unity-skip == 'true') &&\n"
        ) in workflow_job(job), job
    assert (
        "      unity-skip: ${{ steps.resolve.outputs.unity-required == 'false' }}\n"
    ) in workflow_job("matrix-config")


def run_gate(program: str, environment: dict[str, str]) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [resolve_bash(), "-c", program],  # Git Bash on Windows, never the WSL stub.
        env={**os.environ, **environment},
        check=False,
        capture_output=True,
        encoding="utf-8",
        timeout=20,
    )


@pytest.mark.parametrize("job", ["unity-tests-aggregate"])
@pytest.mark.parametrize(
    ("skipped", "preflight", "licensed", "passes"),
    [
        ("true", "success", "skipped", True),
        ("true", "success", "success", False),
        ("true", "success", "failure", False),
        ("true", "success", "cancelled", False),
        ("true", "failure", "skipped", False),
        ("false", "success", "skipped", False),
        ("", "success", "skipped", False),
        ("false", "success", "success", True),
    ],
)
def test_aggregate_accepts_a_skip_only_on_the_resolver_decision(
    job: str, skipped: str, preflight: str, licensed: str, passes: bool
) -> None:
    result = run_gate(
        gate_program(job),
        {
            "FORK_PR": "false",
            "DEPENDABOT_PR": "false",
            "UNITY_SKIPPED": skipped,
            "RUNNER_PREFLIGHT_RESULT": preflight,
            "UNITY_TESTS_RESULT": licensed,
        },
    )
    assert (result.returncode == 0) == passes, result.stdout + result.stderr
    if passes and skipped == "true":
        assert "no changed file is Unity-consumable" in result.stdout


INPUTS = json.dumps([[".llm/context.md", "agent guidance (.llm)"], ["docs/index.md", "docs"]])


@pytest.mark.parametrize(
    ("overrides", "passes"),
    [
        ({}, True),
        ({"UNITY_TESTS_RESULT": "success"}, False),
        ({"SINGLE_THREADED_RESULT": "failure"}, False),
        ({"MEASUREMENTS_RESULT": "success"}, False),
        ({"RUNNER_PREFLIGHT_RESULT": "failure"}, False),
        ({"MATRIX_CONFIG_RESULT": "failure"}, False),
        ({"UNITY_INPUTS": ""}, True),
        ({"UNITY_INPUTS": "not json"}, True),
        ({"UNITY_INPUTS_COUNT": ""}, False),
        ({"UNITY_INPUTS_COUNT": "0"}, False),
        ({"UNITY_INPUTS_COUNT": "two"}, False),
        ({"UNITY_SKIPPED": "false"}, False),
        ({"UNITY_SKIPPED": ""}, False),
    ],
)
def test_unity_ci_success_reports_an_explicit_skip(
    tmp_path: Path, overrides: dict[str, str], passes: bool
) -> None:
    summary = tmp_path / "summary.md"
    environment = {
        "EVENT_NAME": "pull_request",
        "PR_HEAD_REPOSITORY": "Org/Repo",
        "CURRENT_REPOSITORY": "Org/Repo",
        "REF_PROTECTED": "false",
        "DEPENDABOT_PR": "false",
        "MATRIX_CONFIG_RESULT": "success",
        "MATRIX_CONFIG_SUPERSEDED": "false",
        "LATE_SUPERSEDED": "false",
        "RUNNER_PREFLIGHT_RESULT": "success",
        "UNITY_TESTS_RESULT": "skipped",
        "SINGLE_THREADED_RESULT": "skipped",
        "MEASUREMENTS_RESULT": "skipped",
        "MEASUREMENTS_SELECTED": "false",
        "UH_COMBINED": "false",
        "UNITY_SKIPPED": "true",
        "UNITY_REASON": "no Unity-consumable file changed: agent guidance (.llm) (1); docs (1)",
        "UNITY_INPUTS": INPUTS,
        "UNITY_INPUTS_COUNT": "2",
        "GITHUB_STEP_SUMMARY": str(summary),
        **overrides,
    }
    result = run_gate(
        gate_program("unity-ci-success", "Require every expected Unity CI job result"),
        environment,
    )
    assert (result.returncode == 0) == passes, result.stdout + result.stderr
    if passes:
        text = summary.read_text(encoding="utf-8")
        assert "## Unity legs skipped" in text
        assert "Resolver decision for 2 file(s)" in text
        listing = (
            "- `.llm/context.md`: agent guidance (.llm)"
            if environment["UNITY_INPUTS"] == INPUTS
            else "Per-file classification unavailable"
        )
        assert listing in result.stdout
        assert listing in text


def test_unity_ci_success_still_requires_a_full_run_without_a_skip(
    tmp_path: Path,
) -> None:
    result = run_gate(
        gate_program("unity-ci-success", "Require every expected Unity CI job result"),
        {
            "EVENT_NAME": "pull_request",
            "PR_HEAD_REPOSITORY": "Org/Repo",
            "CURRENT_REPOSITORY": "Org/Repo",
            "REF_PROTECTED": "false",
            "DEPENDABOT_PR": "false",
            "MATRIX_CONFIG_RESULT": "success",
            "MATRIX_CONFIG_SUPERSEDED": "false",
            "LATE_SUPERSEDED": "false",
            "RUNNER_PREFLIGHT_RESULT": "success",
            "UNITY_TESTS_RESULT": "success",
            "SINGLE_THREADED_RESULT": "skipped",
            "MEASUREMENTS_RESULT": "skipped",
            "MEASUREMENTS_SELECTED": "false",
            "UH_COMBINED": "true",
            "UNITY_SKIPPED": "false",
            "UNITY_REASON": "",
            "UNITY_INPUTS": "",
            "UNITY_INPUTS_COUNT": "",
            "GITHUB_STEP_SUMMARY": str(tmp_path / "summary.md"),
        },
    )
    assert result.returncode == 0, result.stdout + result.stderr


@pytest.mark.parametrize("selected", ["true", "false", "", "unknown"])
@pytest.mark.parametrize("outcome", ["success", "failure", "cancelled", "skipped"])
def test_both_gates_require_exact_measurement_result(selected: str, outcome: str) -> None:
    expected = (selected, outcome) in {("true", "success"), ("false", "skipped")}
    aggregate = run_gate(
        gate_program("unity-measurements-aggregate"),
        {
            "FORK_PR": "false",
            "DEPENDABOT_PR": "false",
            "RUNNER_PREFLIGHT_RESULT": "success",
            "UNITY_TESTS_RESULT": outcome,
            "LANE_SELECTED": selected,
        },
    )
    assert (aggregate.returncode == 0) == expected, aggregate.stdout + aggregate.stderr
    result = run_gate(
        gate_program("unity-ci-success", "Require every expected Unity CI job result"),
        {
            "EVENT_NAME": "workflow_dispatch",
            "MATRIX_CONFIG_RESULT": "success",
            "MATRIX_CONFIG_SUPERSEDED": "false",
            "LATE_SUPERSEDED": "false",
            "RUNNER_PREFLIGHT_RESULT": "success",
            "UNITY_TESTS_RESULT": "success",
            "SINGLE_THREADED_RESULT": "success",
            "MEASUREMENTS_RESULT": outcome,
            "MEASUREMENTS_SELECTED": selected,
            "UH_COMBINED": "false",
            "UNITY_SKIPPED": "false",
        },
    )
    assert (result.returncode == 0) == expected, result.stdout + result.stderr
