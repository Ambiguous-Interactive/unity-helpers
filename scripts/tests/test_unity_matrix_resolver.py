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

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unity"))
import resolve_test_matrix as resolver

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
FIXTURE_HASH = "66b43eb58c8ff210a9d4018c66dd7a25a1d9ff283c2e07529375faa427c74f84"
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
                partial(resolver.resolve_test_matrix, candidates, version, mode, requested), lines
            )
        record(partial(resolver.latest_version, candidates), lines)
        record(partial(resolver.resolve_compatibility_matrix, candidates), lines)
    for files in changed_files:
        record(partial(resolver.resolve_pull_request_matrix, CANONICAL, files), lines)
    assert len(lines) == 7_159
    assert hashlib.sha256(("\n".join(lines) + "\n").encode("utf-8")).hexdigest() == FIXTURE_HASH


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
        + "\n\nSINGLE_THREADED follows the selected modes. Package export smoke also runs. "
        "Unselected versions and modes are not validated by this run. Older editors run in Unity "
        "Compatibility; default manual dispatch retains full qualification.\n"
    ).encode("utf-8")


@pytest.mark.parametrize(
    ("environment", "error"),
    [
        ({"INPUT_UNITY_VERSION": "9999.1.1f1"}, "Unsupported Unity version: 9999.1.1f1"),
        ({"INPUT_TEST_MODE": "browser"}, "Unsupported Unity test mode: browser"),
        (
            {"GITHUB_EVENT_NAME": "pull_request"},
            "PR matrix selection requires the immutable PR base SHA",
        ),
        (
            {"GITHUB_EVENT_NAME": "pull_request", "AGENT_CHECK_BASE": "0" * 40},
            "Affected inventory failed:",
        ),
        ({"GITHUB_OUTPUT": ""}, "GITHUB_OUTPUT is required to publish the Unity test matrix."),
    ],
)
def test_invalid_matrix_keeps_both_output_files(
    tmp_path: Path, environment: dict[str, str], error: str
) -> None:
    out, summary = tmp_path / "output", tmp_path / "summary"
    for path in (out, summary):
        path.write_bytes(b"retained\n")
    result = run_cli(
        {"GITHUB_OUTPUT": str(out), "GITHUB_STEP_SUMMARY": str(summary), **environment}, tmp_path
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
        pytest.param(["docs/index.md"], "false", id="docs-only"),
        pytest.param([".llm/context.md", ".llm/skills/maintain-plan.md"], "false", id="llm-only"),
        pytest.param([".agents/skills/create-test/SKILL.md"], "false", id="agent-skill-stub"),
        pytest.param([".devcontainer/devcontainer.json"], "false", id="devcontainer"),
        pytest.param([".github/workflows/local-gates.yml"], "false", id="non-unity-workflow"),
        pytest.param(["scripts/lint_jsonutility.py"], "false", id="non-unity-script"),
        pytest.param(["AGENTS.md", "docs/index.md"], "false", id="root-agent-markdown"),
        pytest.param([".llm/skills/removed-skill.md"], "false", id="deleted-hidden-file"),
        pytest.param(
            ["docs/index.md", "Runtime/Core/Helper/ElapsedTime.cs"],
            "true",
            id="docs-and-runtime",
        ),
        pytest.param(["scripts/unity/resolve_test_matrix.py"], "true", id="unity-script"),
        pytest.param(["scripts/unity/new-helper.py"], "true", id="new-unity-script"),
        pytest.param(["scripts/python~/pyproject.toml"], "true", id="unity-python-project"),
        pytest.param([".github/workflows/unity-tests.yml"], "true", id="unity-workflow"),
        pytest.param([".github/workflows/unity-new.yml"], "true", id="new-unity-workflow"),
        pytest.param([".github/actions/setup-python-tools/action.yml"], "true", id="unity-action"),
        pytest.param(["scripts/agent_check.py"], "true", id="resolver-import"),
        pytest.param([".llm/skills/honest-gates.md"], "true", id="guidance-a-unity-source-names"),
        pytest.param(
            ["scripts/tests/test-native-fault-capture.ps1"],
            "true",
            id="action-invoked-script",
        ),
        pytest.param(["scripts/lint_unity_test_modules.py"], "true", id="workflow-invoked-script"),
        pytest.param(["README.md"], "true", id="smoke-staged-readme"),
        pytest.param(["CHANGELOG.md"], "true", id="smoke-staged-changelog"),
        pytest.param(["docs/new-page-without-meta.md"], "true", id="docs-without-meta"),
        pytest.param(["docs/index.md.meta"], "true", id="docs-meta"),
        pytest.param(["docs/images/unity-helpers-banner.svg"], "true", id="docs-image"),
        pytest.param(
            ["scripts/tests/fixtures/should-pass/SingleMonoBehaviour.cs"],
            "true",
            id="imported-csharp-under-scripts",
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


@pytest.fixture
def synthetic_root(tmp_path: Path) -> Path:
    write(
        tmp_path,
        ".github/workflows/unity-tests.yml",
        "jobs:\n  a:\n    steps:\n      - uses: ./.github/actions/probe\n"
        "      # scripts/commented.ps1 is mentioned but never run\n"
        "      - run: python scripts/unity/entry.py && pwsh scripts/runner.ps1\n",
    )
    write(
        tmp_path,
        ".github/actions/probe/action.yml",
        "runs:\n  steps:\n    - run: ./scripts/probe.sh\n",
    )
    write(
        tmp_path,
        "scripts/unity/entry.py",
        "import shared\nPATH = 'docs/read-by-python.md'\n",
    )
    write(tmp_path, "scripts/shared.py", "import json\n")
    write(tmp_path, "scripts/runner.ps1", ". (Join-Path $PSScriptRoot 'helper.ps1')\n")
    write(tmp_path, "scripts/commented.ps1", "& scripts/never-followed.ps1\n")
    for name in (
        "scripts/helper.ps1",
        "scripts/probe.sh",
        "scripts/never-followed.ps1",
        "scripts/lint_other.py",
        "docs/read-by-python.md",
        "docs/page.md",
        "docs/no-meta.md",
        "AGENTS.md",
        ".llm/context.md",
    ):
        write(tmp_path, name)
    for name in (
        "scripts/helper.ps1",
        "scripts/probe.sh",
        "scripts/never-followed.ps1",
        "scripts/lint_other.py",
        "docs/read-by-python.md",
        "docs/page.md",
        "AGENTS.md",
    ):
        write(tmp_path, f"{name}.meta", "guid: 0\n")
    return tmp_path


@pytest.mark.parametrize(
    ("file", "category"),
    [
        ("scripts/unity/entry.py", None),
        ("scripts/shared.py", None),
        ("scripts/runner.ps1", None),
        ("scripts/helper.ps1", None),
        ("scripts/probe.sh", None),
        ("scripts/commented.ps1", None),
        ("docs/read-by-python.md", None),
        ("docs/no-meta.md", None),
        ("docs/missing.md", None),
        ("scripts/never-followed.ps1", "non-Unity script"),
        ("scripts/lint_other.py", "non-Unity script"),
        ("docs/page.md", "documentation (docs)"),
        ("AGENTS.md", "root markdown"),
        (".llm/context.md", "agent guidance (.llm)"),
        (".llm/deleted.md", "agent guidance (.llm)"),
    ],
)
def test_unity_inputs_follow_what_the_workflows_run(
    synthetic_root: Path, file: str, category: str | None
) -> None:
    inputs = resolver.unity_workflow_inputs(synthetic_root)
    assert resolver.unity_skip_category(file, synthetic_root, inputs) == category


def test_unavailable_unity_inputs_run_full_coverage(tmp_path: Path) -> None:
    write(tmp_path, ".llm/context.md")
    matrix = pull_request_matrix([".llm/context.md"], tmp_path)
    assert matrix.get("unity-required") == "true"
    assert matrix["test-modes"] == ["editmode", "playmode"]
    assert "; Unity inputs unavailable: No Unity workflow" in str(matrix.get("reason"))
    assert matrix.get("unity-inputs") == [[".llm/context.md", resolver.UNITY_INPUT]]


def test_unparseable_unity_python_runs_full_coverage(synthetic_root: Path) -> None:
    write(synthetic_root, "scripts/shared.py", "def broken(:\n")
    matrix = pull_request_matrix([".llm/context.md"], synthetic_root)
    assert matrix.get("unity-required") == "true"
    assert "; Unity inputs unavailable: Cannot parse" in str(matrix.get("reason"))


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
    assert 'unity-inputs=[[".llm/context.md","agent guidance (.llm)"]]' in lines
    assert summary.read_text(encoding="utf-8").endswith(resolver.SKIPPED_SUMMARY)


def unity_workflow_sources() -> dict[str, str]:
    workflows = sorted((ROOT / ".github/workflows").glob("unity-*.yml"))
    assert workflows
    sources = {path.name: path.read_text(encoding="utf-8") for path in workflows}
    actions = {
        action
        for text in list(sources.values())
        for action in re.findall(r"uses: \./(\.github/actions/[\w.-]+)", text)
    }
    assert ".github/actions/print-self-hosted-runner-diagnostics" in actions
    for action in actions:
        sources[action] = (ROOT / action / "action.yml").read_text(encoding="utf-8")
    return sources


def test_no_script_a_unity_workflow_or_its_actions_names_is_skippable() -> None:
    named = {
        match.removeprefix("./")
        for text in unity_workflow_sources().values()
        for match in re.findall(
            r"(?:\./)?scripts/[\w./~-]+\.(?:py|ps1|psm1|sh|js|cjs|mjs|json)", text
        )
    }
    existing = sorted(name for name in named if (ROOT / name).is_file())
    assert {
        "scripts/lint_unity_test_modules.py",
        "scripts/tests/test-native-fault-capture.ps1",
        "scripts/unity/resolve_test_matrix.py",
    } <= set(existing)
    inputs = resolver.unity_workflow_inputs(ROOT)
    skippable = [
        name for name in existing if resolver.unity_skip_category(name, ROOT, inputs) is not None
    ]
    assert skippable == []
    for name in existing:
        assert pull_request_matrix([name, ".llm/context.md"]).get("unity-required") == "true", name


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
    "needs.matrix-config.outputs.unity-required == 'false' }}\n"
)


def test_every_unity_gate_reads_the_same_resolver_decision() -> None:
    for job in (
        "unity-tests-aggregate",
        "unitypackage-smoke-aggregate",
        "unity-ci-success",
    ):
        assert SKIP_EXPRESSION in workflow_job(job), job
        assert "      - matrix-config\n" in workflow_job(job), job
    for job in ("unity-tests", "unitypackage-smoke"):
        assert (
            "        !(github.event_name == 'pull_request' && "
            "needs.matrix-config.outputs.unity-required == 'false') &&\n"
        ) in workflow_job(job), job
    assert "      unity-required: ${{ steps.resolve.outputs.unity-required }}\n" in workflow_job(
        "matrix-config"
    )


def run_gate(program: str, environment: dict[str, str]) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        ["bash", "-c", program],  # noqa: S607 - bash runs the workflow's own gate text.
        env={**os.environ, **environment},
        check=False,
        capture_output=True,
        encoding="utf-8",
        timeout=20,
    )


@pytest.mark.parametrize("job", ["unity-tests-aggregate", "unitypackage-smoke-aggregate"])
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
        ({"UNITYPACKAGE_SMOKE_RESULT": "success"}, False),
        ({"UNITYPACKAGE_SMOKE_RESULT": "cancelled"}, False),
        ({"SINGLE_THREADED_RESULT": "failure"}, False),
        ({"RUNNER_PREFLIGHT_RESULT": "failure"}, False),
        ({"MATRIX_CONFIG_RESULT": "failure"}, False),
        ({"UNITY_INPUTS": ""}, False),
        ({"UNITY_INPUTS": "[]"}, False),
        ({"UNITY_INPUTS": "not json"}, False),
        ({"UNITY_INPUTS": json.dumps([["Runtime/A.cs", "Unity input"]])}, False),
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
        "UH_COMBINED": "false",
        "UNITYPACKAGE_SMOKE_RESULT": "skipped",
        "UNITY_SKIPPED": "true",
        "UNITY_REASON": "no Unity-consumable file changed: agent guidance (.llm) (1); docs (1)",
        "UNITY_INPUTS": INPUTS,
        "GITHUB_STEP_SUMMARY": str(summary),
        **overrides,
    }
    result = run_gate(
        gate_program("unity-ci-success", "Require every expected Unity CI job result"),
        environment,
    )
    assert (result.returncode == 0) == passes, result.stdout + result.stderr
    if passes:
        assert "agent guidance (.llm): .llm/context.md" in result.stdout
        text = summary.read_text(encoding="utf-8")
        assert "## Unity legs skipped" in text
        assert "- `docs/index.md`: docs" in text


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
            "UH_COMBINED": "true",
            "UNITYPACKAGE_SMOKE_RESULT": "success",
            "UNITY_SKIPPED": "false",
            "UNITY_REASON": "",
            "UNITY_INPUTS": "",
            "GITHUB_STEP_SUMMARY": str(tmp_path / "summary.md"),
        },
    )
    assert result.returncode == 0, result.stdout + result.stderr
