"""Evaluate the Unity Tests workflow's gate expressions and executable gates in Python."""

from __future__ import annotations

import base64
import json
import os
import re
import shutil
import subprocess
import sys
from collections.abc import Mapping
from pathlib import Path
from typing import TYPE_CHECKING, cast

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unity"))
import frozen_files
import resolve_test_matrix as resolver
from check_runner import resolve_bash
from github_expression import evaluate, truthy

if TYPE_CHECKING:
    from collections.abc import Callable, Iterator

    from github_expression import Value

ROOT = Path(__file__).resolve().parents[2]
WORKFLOW_FILE = ROOT / ".github/workflows/unity-tests.yml"
PARITY_FIXTURE = ROOT / "scripts/tests/fixtures/unity-acceptance-workflow-parity.json"
MEASUREMENTS = {"intmap", "all", "borrowed", "wproto"}
VERSIONS = ("2021.3.45f1", "2022.3.45f1", "6000.5.2f1", "6000.6.0f1")
ATTACHMENT_FIELDS = (
    ("UH_NATIVE_DIAGNOSTICS", "native-diagnostics", "true"),
    ("UH_NATIVE_MODE", "test-mode", "standalone"),
    ("UH_NATIVE_ACCEPTANCE", "acceptance", "none"),
    ("UH_NATIVE_DIRECT_CONTROL", "native-build-direct-control", "false"),
    ("UH_NATIVE_STANDARD_HEAP", "native-debugger-standard-heap", "false"),
)
READBACK_ORIGINAL_JOB_PREDICATES = {
    "matrix-config": (
        "(github.event_name != 'pull_request' ||\n"
        "          github.event.pull_request.head.repo.full_name == github.repository) &&\n"
        "        (github.event_name != 'push' || github.ref_protected)"
    ),
    "runner-preflight": (
        "github.event.pull_request.user.login != 'dependabot[bot]' && "
        "(github.event_name != 'pull_request' || "
        "github.event.pull_request.head.repo.full_name == github.repository)"
    ),
    "unity-tests": (
        "!cancelled() &&\n"
        "        (github.event_name != 'pull_request' ||\n"
        "          github.event.pull_request.head.repo.full_name == github.repository) &&\n"
        "        (github.event_name != 'push' || github.ref_protected) &&\n"
        "        needs.matrix-config.result == 'success' &&\n"
        "        needs.runner-preflight.result == 'success' &&\n"
        "        needs.matrix-config.outputs.test-modes != '[]' &&\n"
        "        needs.matrix-config.outputs.superseded != 'true'"
    ),
    "unity-tests-single-threaded": (
        "!cancelled() &&\n"
        "        (github.event_name == 'workflow_dispatch' || "
        "(github.event_name == 'push' && github.ref_protected)) &&\n"
        "        (github.event_name != 'pull_request' ||\n"
        "          github.event.pull_request.head.repo.full_name == github.repository) &&\n"
        "        (github.event_name != 'push' || github.ref_protected) &&\n"
        "        needs.matrix-config.outputs.combine-variants != 'true' &&\n"
        "        needs.matrix-config.result == 'success' &&\n"
        "        needs.runner-preflight.result == 'success' &&\n"
        "        needs.matrix-config.outputs.superseded != 'true'"
    ),
    "unity-tests-aggregate": "always()",
    "unity-tests-single-threaded-aggregate": "always()",
    "unity-ci-success": "always()",
}


def workflow_source() -> str:
    return WORKFLOW_FILE.read_text(encoding="utf-8").replace("\r\n", "\n")


def require_match(pattern: str, text: str, message: str) -> re.Match[str]:
    match = re.search(pattern, text, re.MULTILINE)
    assert match is not None, message
    return match


def workflow_job(source: str, name: str) -> str:
    match = re.search(
        rf"^  {re.escape(name)}:\n([\s\S]*?)(?=^  [\w-]+:\n|\Z)", source, re.MULTILINE
    )
    assert match is not None, f"Job {name} must exist"
    return match[1]


def split_steps(block: str) -> list[str]:
    return re.split(r"(?=^      - name:)", block, flags=re.MULTILINE)


def named_step(steps: list[str], name: str) -> str:
    matches = [step for step in steps if step.startswith(f"      - name: {name}\n")]
    assert len(matches) == 1, f"Exactly one {name} step required"
    return matches[0]


def identified_step(steps: list[str], step_id: str) -> str:
    pattern = re.compile(rf"^        id: {re.escape(step_id)}$", re.MULTILINE)
    matches = [step for step in steps if pattern.search(step)]
    assert len(matches) == 1, f"Exactly one {step_id} step required"
    return matches[0]


def input_option(source: str, name: str, message: str) -> str:
    match = re.search(
        rf"^      {re.escape(name)}:\n((?:        [^\n]*\n|\n)+)", source, re.MULTILINE
    )
    assert match is not None, message
    return match[1]


def expression_context(context: Mapping[str, object]) -> dict[str, object]:
    adjusted = dict(context)
    existing = adjusted.get("inputs")
    inputs = dict(cast("Mapping[str, object]", existing)) if isinstance(existing, Mapping) else {}
    inputs.setdefault("native-readback-build-receipt-sha256", "")
    adjusted["inputs"] = inputs
    return adjusted


def expression(text: str) -> Callable[[Mapping[str, object]], Value]:
    match = re.search(r"\$\{\{\s*([\s\S]*?)\s*\}\}", text)
    body = match[1] if match is not None else text.strip()
    assert body, "GitHub expression required"

    def run(context: Mapping[str, object]) -> Value:
        return evaluate(body, expression_context(context))

    return run


def predicate(step: str) -> Callable[[Mapping[str, object]], Value]:
    match = require_match(
        r"^        if: ([^\n]*(?:\n          [^\n]*)*)",
        step,
        "Explicit acceptance predicate required",
    )
    line = re.sub(r"^(?:>-?|\|-?)\s*", "", match[1]).strip()
    assert line, "Explicit acceptance predicate required"
    assert re.search(r"always\(\)|cancelled\(\)", line), (
        "Prior failed steps must not silently suppress required evidence"
    )
    return expression(line)


def job_gate(block: str) -> Callable[[Mapping[str, object]], Value]:
    match = require_match(
        r"^    if: (?:>-\n\s*)?\$\{\{([\s\S]*?)\}\}",
        block,
        "Job gate expression required",
    )
    return expression(match[1])


def folded_scalar(block: str, key: str, indentation: int) -> str:
    header = " " * indentation + key + ": >-\n"
    start = block.find(header)
    assert start >= 0, f"{key} uses a folded scalar"
    prefix = " " * (indentation + 2)
    lines = block[start + len(header) :].split("\n")
    content: list[str] = []
    for line in lines:
        if not line.startswith(prefix):
            break
        assert len(line) > len(prefix), "Folded scalar has no blank lines"
        assert line[len(prefix)] != " ", "Folded scalar has no extra-indented lines"
        content.append(line[len(prefix) :])
    assert len(content) > 1, "Folded scalar requires several lines"
    return " ".join(content)


def render_github_value(value: Value) -> str:
    if isinstance(value, str):
        return value
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, int):
        return str(value)
    if value is None:
        return "undefined"
    return ",".join(value)


def render_group(template: str, context: Mapping[str, object]) -> str:
    return re.sub(
        r"\$\{\{([\s\S]*?)\}\}",
        lambda match: render_github_value(expression(match[1])(context)),
        template,
    )


def js_bool(value: bool) -> str:
    return "true" if value else "false"


def json_text(value: object) -> str:
    return json.dumps(value, sort_keys=True, separators=(",", ":"))


class AnySteps(Mapping[str, object]):
    def __init__(self, checkout_outcome: str, status: str) -> None:
        self._checkout_outcome = checkout_outcome
        self._status = status

    def __getitem__(self, key: str) -> object:
        outcome = self._checkout_outcome if key == "checkout" else self._status
        return {
            "outcome": outcome,
            "outputs": {
                "st_editmode": self._status,
                "st_playmode": self._status,
                "st_standalone": self._status,
            },
        }

    def __iter__(self) -> Iterator[str]:
        return iter(())

    def __len__(self) -> int:
        return 0


def fixture_cases() -> list[dict[str, object]]:
    data = cast(
        "dict[str, object]",
        json.loads(PARITY_FIXTURE.read_text(encoding="utf-8")),
    )
    cases = data.get("cases")
    assert isinstance(cases, list)
    return cast("list[dict[str, object]]", cases)


def normalized_result(value: Value) -> object:
    return list(value) if isinstance(value, tuple) else value


def test_evaluator_matches_frozen_javascript_decisions() -> None:
    cases = fixture_cases()
    assert len(cases) == 147, "Parity corpus must retain all 147 frozen JavaScript decisions"
    for case in cases:
        source = case["expression"]
        context = case["context"]
        expected = case["result"]
        assert isinstance(source, str), "Parity case expression must be text"
        assert isinstance(context, Mapping), "Parity case context must be a mapping"
        actual = normalized_result(expression(source)(cast("Mapping[str, object]", context)))
        assert json_text(actual) == json_text(expected), (
            f"Python evaluator diverged from the old JavaScript harness: {source}: "
            f"{json_text(cast('Mapping[str, object]', context))}"
        )


def assert_measurement_job(job: str) -> None:
    steps = split_steps(job)
    assert "    runs-on: [self-hosted, Windows, RAM-64GB, fast]\n" in job
    assert "      - runner-preflight\n" in steps[0]
    assert "      - matrix-config\n" in steps[0]
    assert "      fail-fast: false\n" in steps[0]
    assert re.findall(r"^          - (\S+)$", steps[0], re.MULTILINE) == list(VERSIONS)
    assert (
        "        exclude: ${{ fromJSON(needs.matrix-config.outputs.measurement-exclusions) }}"
        in steps[0]
    )
    assert steps[1] == named_step(steps, "Require current PR head before setup")
    assert steps[2] == identified_step(steps, "ensure_unity_editor")
    assert (
        steps[3].rstrip()
        == """      - name: Require ELI-MACHINE for benchmarks
        shell: powershell
        run: |
          $machine = [Environment]::MachineName
          if ($machine -ne 'ELI-MACHINE') {
            throw "Unity benchmarks require ELI-MACHINE. This host is '$machine'."
          }"""
    )
    assert "continue-on-error:" not in "".join(steps[:4])
    for name in ("Checkout", "Validate Unity license secrets", "Acquire organization Unity lock"):
        setup = named_step(steps, name)
        assert "        if:" not in setup
        assert "continue-on-error:" not in setup
    assert job.count("holder-id-suffix: ${{ matrix.unity-version }}-measured\n") == 2
    assert "          evidence-suffix: measured\n" in identified_step(steps, "return_unity_license")
    assert "          ACQUIRED: ${{ steps.unity_lock.outputs.acquired }}" in identified_step(
        steps, "require_unity_lock"
    )
    assert "steps.unity_lock.outputs.acquired == 'true'" in identified_step(steps, "run_acceptance")
    cleanup = named_step(steps, "Require confirmed Unity cleanup")
    assert cleanup == steps[-1]
    assert "        if: always()" in cleanup
    assert "continue-on-error:" not in cleanup


def test_measurement_job_rejects_runner_and_lock_drift() -> None:
    source = workflow_source()
    job = workflow_job(source, "unity-measurements")
    assert_measurement_job(job)
    for before, after in (
        ("RAM-64GB, fast", "RAM-64GB"),
        ("      - runner-preflight", "      - other-job"),
        ("measurement-exclusions", "unity-exclusions"),
        ("[Environment]::MachineName", "$env:RUNNER_NAME"),
        ("-ne 'ELI-MACHINE'", "-eq 'ELI-MACHINE'"),
        ("        shell: powershell", "        continue-on-error: true\n        shell: powershell"),
        ("      - name: Checkout", "      - name: Checkout\n        if: always()"),
        (
            "      - name: Acquire organization Unity lock",
            "      - name: Acquire organization Unity lock\n        if: always()",
        ),
        (
            "holder-id-suffix: ${{ matrix.unity-version }}-measured",
            "holder-id-suffix: ${{ matrix.unity-version }}",
        ),
        ("steps.unity_lock.outputs.acquired == 'true'", "true"),
        ("        if: always()", "        if: success()"),
    ):
        assert before in job
        with pytest.raises(AssertionError):
            assert_measurement_job(job.replace(before, after))
    for name in ("unity-tests", "unity-tests-single-threaded"):
        ordinary = workflow_job(source, name)
        assert "    runs-on: [self-hosted, Windows, RAM-64GB]\n" in ordinary
        assert "ELI-MACHINE" not in ordinary
    compatibility = (WORKFLOW_FILE.parent / "unity-compatibility.yml").read_text(encoding="utf-8")
    assert "  unity-measurements:" not in compatibility
    assert "ELI-MACHINE" not in compatibility


def test_redaction_keeps_wproto_source_inventory_frozen(tmp_path: Path) -> None:
    steps = split_steps(workflow_job(workflow_source(), "unity-measurements"))
    for step_id in (
        "run_acceptance",
        "verify_acceptance",
        "redact_acceptance",
        "reverify_wproto_acceptance",
    ):
        assert '          PYTHONDONTWRITEBYTECODE: "1"' in identified_step(steps, step_id)

    # A clean runner has no bytecode cache. Redaction imports a sibling module in the
    # same tree the verifier compares to the original declaration after redaction.
    for root in frozen_files.SOURCE_ROOTS:
        (tmp_path / root).mkdir(parents=True, exist_ok=True)
    redactor = "scripts/unity/redact_unity_artifacts.py"
    for name in (*frozen_files.EXPLICIT_SOURCES, redactor, "scripts/unity/credential_patterns.py"):
        (tmp_path / name).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / name, tmp_path / name)
    output = tmp_path / ".artifacts" / "unity.log"
    output.parent.mkdir()
    output.write_text("SC-FAKE-FAKE-FAKE-FAKE-FAKE", encoding="utf-8")
    before = frozen_files.source_files(tmp_path)
    subprocess.run(
        [sys.executable, redactor, str(output.parent)],
        env={**os.environ, "PYTHONDONTWRITEBYTECODE": "1"},
        cwd=tmp_path,
        check=True,
        timeout=20,
    )
    assert output.read_text(encoding="utf-8") == "<redacted:unity-serial>"
    assert frozen_files.source_files(tmp_path) == before


def test_measurement_routing_and_qualification_agree() -> None:
    source = workflow_source()
    job = workflow_job(source, "unity-measurements")
    queue = job_gate(job)
    assert (
        "measurement-exclusions: ${{ steps.resolve.outputs.measurement-exclusions }}"
        in workflow_job(source, "matrix-config")
    )
    aggregate = workflow_job(source, "unity-measurements-aggregate")
    assert "    if: ${{ always() }}" in aggregate
    assert "      - unity-measurements\n" in aggregate
    assert "      - matrix-config\n" in aggregate
    assert "      - runner-preflight\n" in aggregate
    assert (
        aggregate.split("        run: |\n")[1]
        == workflow_job(source, "unity-tests-single-threaded-aggregate").split("        run: |\n")[
            1
        ]
    )
    final = workflow_job(source, "unity-ci-success")
    assert "      - unity-measurements\n" in final
    labels = expression(
        folded_scalar(workflow_job(source, "runner-preflight"), "required-label-sets", 10)
    )
    selected = expression(folded_scalar(aggregate, "LANE_SELECTED", 10))
    required = expression(folded_scalar(final, "MEASUREMENTS_SELECTED", 10))
    final_gate = job_gate(final)
    for event in ("workflow_dispatch", "push", "pull_request"):
        for acceptance in (
            "none",
            "sentinel",
            "serialization",
            "nullableconsumer",
            *sorted(MEASUREMENTS),
        ):
            for readback in ("", "123"):
                inputs = {
                    "acceptance": acceptance,
                    "native-readback-run-id": readback,
                    "native-readback-runner": "original",
                }
                expected = (
                    event == "workflow_dispatch" and not readback and acceptance in MEASUREMENTS
                )
                label = (
                    "original"
                    if event == "workflow_dispatch" and readback
                    else "fast"
                    if expected
                    else ""
                )
                context: dict[str, object] = {"github": {"event_name": event}, "inputs": inputs}
                assert labels(context) == json.dumps(
                    [["self-hosted", "Windows", "RAM-64GB", *([label] if label else [])]],
                    separators=(",", ":"),
                )
                assert (truthy(final_gate(context)) and truthy(required(context))) == expected
                for matrix, runner, cancelled, superseded, exclusions in (
                    ("success", "success", False, "false", "[]"),
                    ("success", "success", False, "false", ""),
                    ("skipped", "success", False, "false", "[]"),
                    ("success", "failure", False, "false", "[]"),
                    ("success", "success", True, "false", "[]"),
                    ("success", "success", False, "true", "[]"),
                ):
                    context["cancelled"] = cancelled
                    context["needs"] = {
                        "matrix-config": {
                            "result": matrix,
                            "outputs": {
                                "measurement-exclusions": exclusions,
                                "superseded": superseded,
                            },
                        },
                        "runner-preflight": {"result": runner},
                    }
                    assert selected(context) == required(context) == expected
                    assert queue(context) == (
                        expected
                        and exclusions != ""
                        and not cancelled
                        and superseded == "false"
                        and matrix == runner == "success"
                    )


def test_acceptance_workflow_controls() -> None:
    source = workflow_source()
    direct_option = input_option(
        source, "native-build-direct-control", "Manual Direct build control input must exist"
    )
    assert require_match(r"^        default: false$", direct_option, "Direct default")
    assert require_match(r"^        type: boolean$", direct_option, "Direct type")
    heap_option = input_option(
        source, "native-debugger-standard-heap", "Manual standard heap control input must exist"
    )
    assert require_match(r"^        default: false$", heap_option, "Heap default")
    assert require_match(r"^        type: boolean$", heap_option, "Heap type")
    option = input_option(source, "acceptance", "Manual acceptance input must exist")
    assert require_match(r"^        required: false$", option, "Acceptance required")
    assert require_match(r'^        default: "none"$', option, "Acceptance default")
    assert require_match(r"^        type: choice$", option, "Acceptance type")
    assert re.findall(r"^          - (\w+)$", option, re.MULTILINE) == [
        "none",
        "sentinel",
        "intmap",
        "serialization",
        "nullableconsumer",
        "borrowed",
        "wproto",
        "all",
    ], "Manual acceptance choices must stay pinned"
    normal = workflow_job(source, "unity-tests")
    ordinary_steps = split_steps(normal)
    ordinary_run = identified_step(ordinary_steps, "run_acceptance")
    ordinary_gate = named_step(ordinary_steps, "Require requested native acceptance")
    ordinary_predicates = [
        predicate(ordinary_run),
        predicate(identified_step(ordinary_steps, "verify_acceptance")),
        predicate(identified_step(ordinary_steps, "redact_acceptance")),
        predicate(identified_step(ordinary_steps, "upload_acceptance")),
        predicate(ordinary_gate),
    ]
    job = workflow_job(source, "unity-measurements")
    steps = split_steps(job)
    run = identified_step(steps, "run_acceptance")
    acceptance_node = identified_step(steps, "acceptance_node")
    assert steps.index(acceptance_node) < steps.index(run)
    assert re.search(r"uses: actions/setup-node@[0-9a-f]{40}(?=\s|$)", acceptance_node)
    assert re.search(r'node-version: "22\.23\.4"', acceptance_node)
    assert re.search(r"continue-on-error: true", acceptance_node) is None
    assert "timeout-minutes: ${{ inputs.acceptance == 'wproto' && 150 || 120 }}" in run
    diagnostics = input_option(source, "intmap-diagnostics", "Manual diagnostic input must exist")
    assert require_match(r"^        default: false$", diagnostics, "Diagnostics default")
    assert require_match(r"^        type: boolean$", diagnostics, "Diagnostics type")
    diagnostic_match = require_match(
        r"^          UH_PERF_DIAGNOSTICS: (.+)$",
        run,
        "Diagnostic mode must be scoped to the additional player",
    )
    assert source.count("UH_PERF_DIAGNOSTICS:") == 1
    diagnostic_mode = expression(diagnostic_match[1])
    diagnostic_controls = 0
    for event in ("pull_request", "push", "workflow_dispatch"):
        for acceptance in (
            "none",
            "sentinel",
            "intmap",
            "serialization",
            "nullableconsumer",
            "borrowed",
            "wproto",
            "all",
        ):
            for requested in (None, False, True):
                context: dict[str, object] = {
                    "github": {"event_name": event},
                    "inputs": {"acceptance": acceptance, "intmap-diagnostics": requested},
                }
                diagnostic_expected = (
                    "1"
                    if event == "workflow_dispatch" and acceptance == "intmap" and requested is True
                    else ""
                )
                assert diagnostic_mode(context) == diagnostic_expected, (
                    f"diagnostic mode {event}/{acceptance}/{requested}"
                )
                diagnostic_controls += 1
    verify = identified_step(steps, "verify_acceptance")
    redact = identified_step(steps, "redact_acceptance")
    reverify = identified_step(steps, "reverify_wproto_acceptance")
    upload = identified_step(steps, "upload_acceptance")
    upload_match = require_match(
        r"^          path: \|\n((?:            [^\n]*\n)+)",
        upload,
        "Acceptance upload requires its directory and conditional summary exclusion",
    )
    upload_paths = [line.strip() for line in upload_match[1].strip().split("\n")]
    assert len(upload_paths) == 2, (
        "Acceptance upload requires its directory and conditional summary exclusion"
    )
    assert upload_paths[0] == ".artifacts/unity/${{ matrix.unity-version }}-acceptance"
    summary_exclusion = expression(upload_paths[1])
    gate = named_step(steps, "Require requested native acceptance")
    selected_steps = [run, verify, redact, reverify, upload, gate]
    predicates = [predicate(step) for step in selected_steps]
    assert "if:" not in acceptance_node
    assert steps.index(acceptance_node) < steps.index(identified_step(steps, "unity_lock"))
    controls = diagnostic_controls
    for event in ("pull_request", "push", "schedule", "workflow_dispatch"):
        for acceptance in (
            "",
            "none",
            "sentinel",
            "intmap",
            "serialization",
            "nullableconsumer",
            "borrowed",
            "wproto",
            "all",
        ):
            excluded = (
                resolver.select_matrix(
                    list(VERSIONS),
                    {"GITHUB_EVENT_NAME": event, "INPUT_ACCEPTANCE": acceptance},
                    ROOT,
                ).get("measurement-exclusions")
                if event == "workflow_dispatch"
                else None
            )
            for unity_version in VERSIONS:
                measured = excluded is not None and {"unity-version": unity_version} not in excluded
                for cancelled in (False, True):
                    for acquired in ("true", "false", ""):
                        for redaction in ("success", "failure", "skipped"):
                            for reverification in (
                                "success",
                                "failure",
                                "skipped",
                                "cancelled",
                                "",
                            ):
                                context = {
                                    "github": {"event_name": event},
                                    "inputs": {"acceptance": acceptance},
                                    "matrix": {"unity-version": unity_version},
                                    "cancelled": cancelled,
                                    "success": False,
                                    "steps": {
                                        "checkout": {"outcome": "success"},
                                        "acceptance_node": {"outcome": "success"},
                                        "unity_lock": {"outputs": {"acquired": acquired}},
                                        "redact_acceptance": {"outcome": redaction},
                                        "reverify_wproto_acceptance": {"outcome": reverification},
                                    },
                                }
                                requested = (
                                    event == "workflow_dispatch"
                                    and acceptance
                                    in {
                                        "sentinel",
                                        "intmap",
                                        "serialization",
                                        "nullableconsumer",
                                        "borrowed",
                                        "wproto",
                                        "all",
                                    }
                                    and (
                                        acceptance not in {"nullableconsumer", "wproto"}
                                        or unity_version in {"2021.3.45f1", "6000.6.0f1"}
                                    )
                                )
                                acceptance_expected = [
                                    requested and not cancelled and acquired == "true",
                                    requested and not cancelled,
                                    requested,
                                    requested
                                    and acceptance == "wproto"
                                    and not cancelled
                                    and redaction == "success",
                                    requested and redaction == "success",
                                    requested and not cancelled,
                                ]
                                assert measured == (requested and acceptance in MEASUREMENTS)
                                for index, test in zip(
                                    (0, 1, 2, 4, 5), ordinary_predicates, strict=True
                                ):
                                    assert truthy(test(context)) == (
                                        acceptance_expected[index] and not measured
                                    ), (
                                        f"Wrong ordinary acceptance predicate {index}: {json_text(context)}"
                                    )
                                for outcome in ("failure", "skipped", "cancelled"):
                                    failed_setup = {
                                        **context,
                                        "steps": {
                                            **cast(
                                                "dict[str, object]",
                                                context["steps"],
                                            ),
                                            "acceptance_node": {"outcome": outcome},
                                        },
                                    }
                                    assert not truthy(predicates[0](failed_setup)), (
                                        f"failed setup run predicate: {json_text(failed_setup)}"
                                    )
                                names = ["run", "verify", "redact", "reverify", "upload", "gate"]
                                for index, test in enumerate(predicates):
                                    assert (measured and truthy(test(context))) == (
                                        acceptance_expected[index] and acceptance in MEASUREMENTS
                                    ), f"Wrong predicate for {names[index]}: {json_text(context)}"
                                acceptance_summary = summary_exclusion(context)
                                assert acceptance_summary == (
                                    "!**/corpus-summary.json"
                                    if acceptance == "wproto" and reverification != "success"
                                    else ""
                                ), f"Wrong rejected-capture summary exclusion: {json_text(context)}"
                                controls += len(predicates) + len(ordinary_predicates) + 5
    assert require_match(
        r"^          provisioning-profile: StandaloneWindowsIl2Cpp$",
        named_step(steps, "Require manually installed Unity editor"),
        "Explicit provisioning profile required",
    )
    controls += 1
    assert re.search(
        r"INPUT_ACCEPTANCE: \$\{\{ inputs\.acceptance \}\}",
        source,
    ), "Dispatch acceptance must feed the Unity matrix resolver"
    assert resolver.resolve_test_matrix(["2022.3.45f1"], "", "all", "none")["test-modes"] == [
        "editmode",
        "playmode",
        "standalone",
    ]
    assert resolver.resolve_test_matrix(["2022.3.45f1"], "", "editmode", "sentinel")[
        "test-modes"
    ] == ["editmode", "standalone"]
    assert resolver.resolve_test_matrix(["2022.3.45f1"], "", "playmode", "intmap")[
        "test-modes"
    ] == ["playmode", "standalone"]
    controls += 3
    assert job.index(identified_step(steps, "unity_lock")) < job.index(run), (
        "Acceptance requires the existing lease"
    )
    assert (
        normal.index(identified_step(ordinary_steps, "unity_lock"))
        < normal.index(identified_step(ordinary_steps, "run_standalone"))
        < normal.index(ordinary_run)
        < normal.index(identified_step(ordinary_steps, "return_unity_license"))
    ), "Ordinary acceptance must retain standard correctness attempts and share the lease"
    assert normal.count(".github/actions/acquire-build-lock@") == 1
    assert "run_standalone" not in job
    assert "timeout-minutes: 120" in ordinary_run
    assert job.index(run) < job.index(identified_step(steps, "return_unity_license")), (
        "Acceptance must finish before returning its license"
    )
    assert job.count(".github/actions/acquire-build-lock@") == 1, "No second lease acquisition"
    for lane in (ordinary_steps, steps):
        execute = identified_step(lane, "run_acceptance")
        check = identified_step(lane, "verify_acceptance")
        sanitize = identified_step(lane, "redact_acceptance")
        publish = identified_step(lane, "upload_acceptance")
        assert 'UH_CENTRAL_LICENSE_RETURN: "true"' in execute
        assert "UNITY_EDITOR_PATH: ${{ steps.ensure_unity_editor.outputs.editor-path }}" in execute
        assert "UH_ACCEPTANCE: ${{ inputs.acceptance }}" in execute
        assert "UH_ACCEPTANCE: ${{ inputs.acceptance }}" in check
        assert execute.count("./scripts/unity/run-acceptance.ps1") == 1
        assert "./scripts/unity/verify-acceptance.ps1" in check
        assert "name: unity-${{ matrix.unity-version }}-acceptance" in publish
        assert ".artifacts/unity/${{ matrix.unity-version }}-acceptance" in publish
        assert "if-no-files-found: error" in publish
        assert lane.index(check) < lane.index(sanitize) < lane.index(publish)
        for evidence_step in (execute, check, sanitize, publish):
            assert "continue-on-error: true" in evidence_step
        assert "continue-on-error:" not in named_step(lane, "Require requested native acceptance")
    assert job.index(redact) < job.index(reverify) < job.index(upload)
    assert "./scripts/unity/verify-acceptance.ps1" in reverify
    assert "-Acceptance 'wproto'" in reverify
    assert re.search(r"timeout-minutes: 5", reverify)
    node_setup = named_step(ordinary_steps, "Setup Node.js for release package staging")
    stage_package = named_step(ordinary_steps, "Stage release package payload")
    assert ordinary_steps.index(node_setup) < ordinary_steps.index(stage_package)
    assert "uses: actions/setup-node@" in node_setup
    for step in (node_setup, stage_package):
        assert (
            "if: ${{ !cancelled() && matrix.unity-version == needs.matrix-config.outputs.release-unity-version }}"
            in step
        )
    for phase, step_id in (
        ("RUN", "run_acceptance"),
        ("VERIFY", "verify_acceptance"),
        ("REDACT", "redact_acceptance"),
        ("REVERIFY", "reverify_wproto_acceptance"),
        ("UPLOAD", "upload_acceptance"),
    ):
        binding = f"ACCEPTANCE_{phase}: ${{{{ steps.{step_id}.outcome }}}}"
        assert binding in gate, f"Gate must inspect raw {phase} outcome"
        if phase != "REVERIFY":
            assert binding in ordinary_gate
    assert gate.rstrip().endswith(ordinary_gate.split("        run: |\n")[1].rstrip())
    body_match = require_match(
        r"^        run: \|\n((?:          [^\n]*\n|\n)+)",
        gate,
        "Executable outcome gate required",
    )
    body = re.sub(r"^ {10}", "", body_match[1], flags=re.MULTILINE)
    gate_cases: list[dict[str, object]] = [
        {
            "acceptance": "intmap",
            "reverification": "skipped",
            "outcomes": ["success", "success", "success", "success"],
            "reject": False,
        }
    ]
    gate_cases.extend(
        {
            "acceptance": "wproto",
            "reverification": reverification,
            "outcomes": ["success", "success", "success", "success"],
            "reject": reverification != "success",
        }
        for reverification in ("success", "failure", "cancelled", "skipped", "", "unknown")
    )
    for stage in range(4):
        for failure in ("failure", "cancelled", "skipped", "", "unknown"):
            outcomes = ["success", "success", "success", "success"]
            outcomes[stage] = failure
            gate_cases.append(
                {
                    "acceptance": "intmap",
                    "reverification": "skipped",
                    "outcomes": outcomes,
                    "reject": True,
                }
            )
    shell = shutil.which("pwsh")
    assert shell is not None, "The acceptance outcome gate requires pwsh"
    gate_script = (
        "$ErrorActionPreference = 'Stop'\n"
        "$gate = [scriptblock]::Create([Text.Encoding]::UTF8.GetString("
        "[Convert]::FromBase64String($env:ACCEPTANCE_GATE_BODY)))\n"
        "foreach ($case in ($env:ACCEPTANCE_GATE_CASES | ConvertFrom-Json)) {\n"
        "    [Environment]::SetEnvironmentVariable('UH_ACCEPTANCE', $case.acceptance, 'Process')\n"
        "    [Environment]::SetEnvironmentVariable("
        "'ACCEPTANCE_REVERIFY', $case.reverification, 'Process')\n"
        "    $stages = @('RUN', 'VERIFY', 'REDACT', 'UPLOAD')\n"
        "    for ($index = 0; $index -lt $stages.Count; $index++) {\n"
        "        [Environment]::SetEnvironmentVariable("
        "'ACCEPTANCE_' + $stages[$index], $case.outcomes[$index], 'Process')\n"
        "    }\n"
        "    $rejected = $false\n"
        "    try { & $gate } catch { $rejected = $true }\n"
        "    if ($rejected -ne $case.reject) { throw "
        "\"Wrong acceptance gate verdict: $($case.outcomes -join ',')\" }\n"
        "}\n"
    )
    environment = {
        **os.environ,
        "ACCEPTANCE_GATE_BODY": base64.b64encode(body.encode("utf-8")).decode("ascii"),
        "ACCEPTANCE_GATE_CASES": json.dumps(gate_cases, separators=(",", ":")),
    }
    result = subprocess.run(
        [shell, "-NoProfile", "-NonInteractive", "-Command", gate_script],
        env=environment,
        capture_output=True,
        text=True,
        check=False,
        timeout=120,
    )
    assert result.returncode == 0, result.stdout + result.stderr
    controls += len(gate_cases)
    workflow_directory = ROOT / ".github/workflows"
    diagnostic_subjects = 0
    declared_diagnostics = 0
    for path in sorted(workflow_directory.iterdir()):
        if re.search(r"\.ya?ml$", path.name) is None:
            continue
        file_source = path.read_text(encoding="utf-8").replace("\r\n", "\n")
        declared_diagnostics += len(
            re.findall(
                r"^        uses: \./\.github/actions/"
                r"(dump-unity-log-tail|redact-unity-artifacts)$",
                file_source,
                re.MULTILINE,
            )
        )
        jobs = re.finditer(
            r"^  ([\w-]+):\n([\s\S]*?)(?=^  [\w-]+:\n|\Z)",
            file_source,
            re.MULTILINE,
        )
        for job_match in jobs:
            job_name = job_match[1]
            job_steps = split_steps(job_match[2])
            checkouts = [
                step
                for step in job_steps
                if re.search(r"^        uses: actions/checkout@", step, re.MULTILINE)
            ]
            for step in job_steps:
                action_match = re.search(
                    r"^        uses: \./\.github/actions/"
                    r"(dump-unity-log-tail|redact-unity-artifacts)$",
                    step,
                    re.MULTILINE,
                )
                if action_match is None:
                    continue
                action = action_match[1]
                condition_match = re.search(
                    r"^        if: ([^\n]*(?:\n          [^\n]*)*)",
                    step,
                    re.MULTILINE,
                )
                assert condition_match is not None, (
                    f"{path.name}/{job_name} diagnostic predicate missing"
                )
                condition = re.sub(r"^(?:>-?|\|-?)\s*", "", condition_match[1]).strip()
                assert condition, f"{path.name}/{job_name} diagnostic predicate missing"
                evaluate_condition = expression(condition)
                for checkout_outcome in ("skipped", "failure", "cancelled", "success"):
                    for status in ("success", "failure", "cancelled"):
                        context = {
                            "github": {"event_name": "workflow_dispatch"},
                            "inputs": {
                                "acceptance": "all"
                                if job_name == "unity-measurements"
                                else "sentinel",
                                "latest-mode-scheduling": "combined",
                            },
                            "needs": {
                                "matrix-config": {
                                    "outputs": {
                                        "test-modes": '["editmode","playmode","standalone"]',
                                        "combine-variants": "true",
                                        "release-unity-version": "6000.6.0f1",
                                    }
                                }
                            },
                            "matrix": {"unity-version": "6000.6.0f1"},
                            "success": status == "success",
                            "failure": status == "failure",
                            "cancelled": status == "cancelled",
                            "steps": AnySteps(checkout_outcome, status),
                        }
                        optional_acceptance = (
                            re.search(r"^        id: redact_acceptance$", step, re.MULTILINE)
                            is not None
                        )
                        acceptance_available = (
                            re.search(r"^      acceptance:$", file_source, re.MULTILINE) is not None
                        )
                        action_expected = (
                            checkout_outcome == "success"
                            and (not optional_acceptance or acceptance_available)
                            and (action == "redact-unity-artifacts" or status != "success")
                        )
                        assert truthy(evaluate_condition(context)) == action_expected, (
                            f"{path.name}/{job_name}/{action}: "
                            f"checkout={checkout_outcome}, job={status}"
                        )
                        controls += 1
                assert len(checkouts) == 1, f"{path.name}/{job_name} needs one current-job checkout"
                assert re.search(r"^        id: checkout$", checkouts[0], re.MULTILINE)
                assert job_steps.index(checkouts[0]) < job_steps.index(step)
                diagnostic_subjects += 1
    assert diagnostic_subjects == declared_diagnostics, (
        "Every declared diagnostic action must be exercised"
    )
    assert diagnostic_subjects == 36, "The sweep pins all 36 diagnostic/redaction subjects"
    assert controls == 207895, (
        "Optional acceptance workflow controls must preserve 207895 decisions"
    )
    print(f"{diagnostic_subjects} local action checkout dependencies checked.")
    print(
        f"{controls} optional acceptance workflow predicate, provisioning and outcome controls "
        "passed."
    )


def test_wproto_only_workflow_controls() -> None:
    source = workflow_source()
    job = workflow_job(source, "unity-tests")
    steps = split_steps(job)
    only_run = identified_step(steps, "run_proto_only")
    only_verify = identified_step(steps, "verify_proto_only")
    only_redact = identified_step(steps, "redact_proto_only")
    only_upload = identified_step(steps, "upload_proto_only")
    only_gate = named_step(steps, "Require WProto-only Standalone acceptance")
    only_predicates = [
        predicate(step) for step in (only_run, only_verify, only_redact, only_upload, only_gate)
    ]
    only_controls = 0
    for modes in (
        ["editmode"],
        ["playmode"],
        ["standalone"],
        ["editmode", "playmode", "standalone"],
    ):
        for cancelled in (False, True):
            for acquired in ("true", "false"):
                for head in ("success", "failure"):
                    for run_outcome in ("success", "failure", "skipped", "cancelled"):
                        for redaction in ("success", "failure"):
                            context: dict[str, object] = {
                                "cancelled": cancelled,
                                "needs": {
                                    "matrix-config": {
                                        "outputs": {
                                            "test-modes": json.dumps(modes, separators=(",", ":"))
                                        }
                                    }
                                },
                                "steps": {
                                    "checkout": {"outcome": "success"},
                                    "unity_lock": {"outputs": {"acquired": acquired}},
                                    "proto_only_head": {"outcome": head},
                                    "run_proto_only": {"outcome": run_outcome},
                                    "redact_proto_only": {"outcome": redaction},
                                },
                            }
                            requested = "standalone" in modes
                            expected = [
                                requested
                                and not cancelled
                                and acquired == "true"
                                and head == "success",
                                requested and not cancelled and run_outcome != "skipped",
                                requested,
                                requested and redaction == "success",
                                requested and not cancelled,
                            ]
                            actual = [truthy(test(context)) for test in only_predicates]
                            assert actual == expected, (
                                f"Wrong WProto-only predicate: {json_text(context)}"
                            )
                            only_controls += 1
    assert re.search(r"-ProjectScope 'proto-only'", only_run)
    assert re.search(r"-AdditionalScriptingDefines WALLSTOP_PROTO_ONLY", only_run)
    assert re.search(r"-AssemblyNames 'WallstopStudios\.UnityHelpers\.Tests\.ProtoOnly'", only_run)
    assert re.search(r"-ReleasePlayerBuild", only_run)
    assert re.search(r"-ManagedStrippingLevel 'High'", only_run)
    assert re.search(r"-Il2CppCompilerConfiguration 'Release'", only_run)
    assert re.search(
        r"required-test-name: WallstopStudios\.UnityHelpers\.Tests\.Serialization\."
        r"WProtoOnlyModeTests\.MissingFormatterCannotReachTheLegacyBackend",
        only_verify,
    )
    assert re.search(r"if-no-files-found: error", only_upload)
    assert re.search(
        r"run: uv run --quiet --project scripts/python~ --locked --no-dev "
        r"python scripts/unity/assert_test_mode_outcomes\.py",
        only_gate,
    )
    for mode in ("EDITMODE", "PLAYMODE"):
        for stage in ("RUN", "VERIFY", "REDACT", "UPLOAD"):
            assert re.search(rf'^          {mode}_{stage}: "skipped"$', only_gate, re.MULTILINE)
    for stage, step_id in (
        ("RUN", "run_proto_only"),
        ("VERIFY", "verify_proto_only"),
        ("REDACT", "redact_proto_only"),
        ("UPLOAD", "upload_proto_only"),
    ):
        assert re.search(
            rf"^          STANDALONE_{stage}: \$\{{\{{ steps\.{step_id}\.outcome \}}\}}$",
            only_gate,
            re.MULTILINE,
        )
    assert only_controls == 256
    print(f"{only_controls} WProto-only player workflow controls passed.")


@pytest.mark.parametrize("source", [None, "both", "acceptance", "standalone", "unknown"])
@pytest.mark.parametrize("build_hash", ["", "a" * 64])
@pytest.mark.parametrize("run_id", ["", "39132725629"])
def test_historical_readback_sources(source: str | None, build_hash: str, run_id: str) -> None:
    workflow = workflow_source()
    option = input_option(workflow, "native-readback-source", "Select the original artifact host")
    assert 'default: "both"' in option
    assert "required: false" in option
    assert "type: choice" in option
    assert re.findall(r"^          - (\w+)$", option, re.MULTILINE) == [
        "both",
        "acceptance",
        "standalone",
    ]
    preflight = workflow_job(workflow, "runner-preflight")
    validate = named_step(
        split_steps(preflight), "Require the original runner for historical readback"
    )
    historical = workflow_job(workflow, "native-historical-readback")
    steps = split_steps(historical)
    machine = "DAD-MACHINE" if source == "standalone" else "ELI-MACHINE"
    runner = "original-" + machine
    inputs = {
        "native-readback-run-id": run_id,
        "native-readback-runner": runner,
        "native-readback-machine": machine,
        "native-readback-build-receipt-sha256": build_hash,
    }
    if source is not None:
        inputs["native-readback-source"] = source
    context: dict[str, object] = {
        "github": {"event_name": "workflow_dispatch"},
        "inputs": inputs,
        "cancelled": False,
        "steps": {
            name: {"outcome": "success"}
            for name in (
                "readback_selection",
                "readback_acceptance_input",
                "readback_standalone_input",
                "readback_host_idle",
            )
        },
    }
    requested = source or "both"
    valid = requested == "both" or (
        requested in {"acceptance", "standalone"} and bool(run_id) and not build_hash
    )
    guard = require_match(r"^        if: (.+)$", validate, "Expected readback guard")
    if truthy(expression(guard[1])(context)):
        program = re.sub(r"^ {10}", "", validate.split("        run: |\n")[1], flags=re.MULTILINE)
        bindings = re.findall(r"^          (\w+): (\$\{\{.+\}\})$", validate, re.MULTILINE)
        result = subprocess.run(
            [resolve_bash(), "-e", "-u", "-c", program],
            env={
                **os.environ,
                **{name: str(expression(value)(context)) for name, value in bindings},
            },
            check=False,
            capture_output=True,
            text=True,
            timeout=20,
        )
        assert (result.returncode == 0) == valid, result.stdout + result.stderr
    else:
        assert valid
    if not valid or not run_id:
        return
    runs_on = expression(
        require_match(r"^    runs-on: (.+)$", historical, "Missing original runner")[1]
    )
    assert runs_on(context) == ("self-hosted", "Windows", "RAM-64GB", runner)
    selector = identified_step(steps, "readback_selection")
    source_binding = require_match(
        r"^          UH_READBACK_SOURCE: (.+)$", selector, "Select artifacts by source"
    )
    assert expression(source_binding[1])(context) == requested
    assert "-ArtifactSource $env:UH_READBACK_SOURCE" in selector
    for kind, name in (
        ("acceptance", "Read historical acceptance process evidence"),
        ("standalone", "Read historical standalone process and package sources"),
    ):
        download = identified_step(steps, f"readback_{kind}_input")
        collect = named_step(steps, name)
        selected = requested in {"both", kind}
        assert truthy(predicate(download)(context)) == (
            selected and (not build_hash or kind == "standalone")
        )
        assert truthy(predicate(collect)(context)) == (selected and not build_hash)
    build = named_step(steps, "Read exact historical native Build evidence")
    assert truthy(predicate(build)(context)) == bool(build_hash)


def test_historical_readback_controls() -> None:
    source = workflow_source()
    historical_job = workflow_job(source, "native-historical-readback")
    assert re.search(r"^    needs: runner-preflight$", historical_job, re.MULTILINE)
    runs_on_match = require_match(
        r"^    runs-on: (.+)$", historical_job, "Historical readback runner expression required"
    )
    historical_runs_on = expression(runs_on_match[1])
    for build_hash in ("", "a" * 64):
        assert historical_runs_on(
            {
                "inputs": {
                    "native-readback-build-receipt-sha256": build_hash,
                    "native-readback-runner": "source-runner",
                }
            }
        ) == ("self-hosted", "Windows", "RAM-64GB", "source-runner")
    assert re.search(r"^      actions: read$", historical_job, re.MULTILINE)
    assert re.search(r"^      contents: read$", historical_job, re.MULTILINE)
    assert (
        re.search(
            r"UNITY_SERIAL|UNITY_EMAIL|UNITY_PASSWORD|ensure-unity-editor|run-ci-tests\.ps1|"
            r"run-acceptance\.ps1|-EditorPath|-ProjectPath|CompareLoaderSnaps",
            historical_job,
        )
        is None
    )
    readback_option = input_option(
        source, "native-readback-run-id", "Manual readback run ID input must exist"
    )
    assert re.search(r'^        default: ""$', readback_option, re.MULTILINE)
    assert re.search(r"^        type: string$", readback_option, re.MULTILINE)
    permissions_slice = source[: source.index("\npermissions:")]
    assert len(re.findall(r"^      [\w-]+:\n", permissions_slice, re.MULTILINE)) <= 25
    job_controls = 0
    for event in ("push", "pull_request", "workflow_dispatch"):
        for request in ("", "39132725629"):
            for cancelled in (False, True):
                for fork in (False, True):
                    for protected_ref in (False, True):
                        for result in ("success", "failure", "skipped"):
                            context: dict[str, object] = {
                                "github": {
                                    "event_name": event,
                                    "repository": "Org/Repo",
                                    "ref_protected": protected_ref,
                                    "ref": "refs/heads/feature",
                                    "sha": "abc",
                                    "run_id": "100",
                                    "workflow": "Unity Tests",
                                    "event": {
                                        "pull_request": {
                                            "number": 42,
                                            "head": {
                                                "repo": {
                                                    "full_name": "Other/Repo"
                                                    if fork
                                                    else "Org/Repo"
                                                }
                                            },
                                            "user": {"login": "developer"},
                                        }
                                    },
                                },
                                "inputs": {"native-readback-run-id": request},
                                "cancelled": cancelled,
                                "steps": {},
                                "needs": {
                                    "matrix-config": {
                                        "result": result,
                                        "outputs": {
                                            "test-modes": '["standalone"]',
                                            "superseded": "false",
                                        },
                                    },
                                    "runner-preflight": {"result": result},
                                },
                            }
                            requested = event == "workflow_dispatch" and request != ""
                            for name, previous in READBACK_ORIGINAL_JOB_PREDICATES.items():
                                block = workflow_job(source, name)
                                expected = truthy(expression(previous)(context)) and (
                                    name == "runner-preflight"
                                    or name == "unity-tests-single-threaded-aggregate"
                                    or not requested
                                )
                                assert truthy(job_gate(block)(context)) == expected, (
                                    f"{name} preserves its prior predicate outside explicit "
                                    "readback"
                                )
                            assert truthy(job_gate(historical_job)(context)) == (
                                requested and not cancelled and result == "success"
                            )
                            job_controls += 1
    concurrency_group = folded_scalar(source, "group", 2)
    group_inputs: dict[str, object] = {"native-readback-run-id": ""}
    group_context: dict[str, object] = {
        "github": {
            "event_name": "workflow_dispatch",
            "sha": "abc",
            "ref": "refs/heads/feature",
            "run_id": "100",
            "event": {"pull_request": {}},
        },
        "inputs": group_inputs,
    }
    ordinary_group = render_group(concurrency_group, group_context)
    assert ordinary_group == "unity-tests-refs/heads/feature"
    group_inputs["native-readback-run-id"] = "39132725629"
    first_readback_group = render_group(concurrency_group, group_context)
    assert first_readback_group == "unity-tests-native-readback-refs/heads/feature-100"
    cast("dict[str, object]", group_context["github"])["run_id"] = "101"
    assert (
        render_group(concurrency_group, group_context)
        == "unity-tests-native-readback-refs/heads/feature-101"
    )
    assert first_readback_group != ordinary_group
    historical_steps = split_steps(historical_job)

    def historical_step(name: str) -> str:
        matches = [step for step in historical_steps if step.startswith(f"      - name: {name}\n")]
        assert len(matches) == 1, f"Exactly one historical step {name} required"
        return matches[0]

    for name, artifact_id in (
        ("Download original latest acceptance evidence", "acceptance-id"),
        ("Download original latest standalone evidence", "standalone-id"),
    ):
        step = historical_step(name)
        assert re.search(r"uses: actions/download-artifact@[0-9a-f]{40}(?=\s|$)", step)
        assert re.search(r"repository: \$\{\{ github\.repository \}\}", step)
        assert re.search(r"run-id: \$\{\{ inputs\.native-readback-run-id \}\}", step)
        assert f"artifact-ids: ${{{{ steps.readback_selection.outputs.{artifact_id} }}}}" in step
        assert re.search(r"^          (?:name|pattern):", step, re.MULTILINE) is None
        assert truthy(
            predicate(step)(
                {"cancelled": False, "steps": {"readback_selection": {"outcome": "success"}}}
            )
        )
        assert not truthy(
            predicate(step)(
                {"cancelled": False, "steps": {"readback_selection": {"outcome": "failure"}}}
            )
        )
    upload_historical = historical_step("Upload historical readback diagnostics")
    for outcome in ("success", "failure", "skipped", "cancelled"):
        for redaction in ("success", "failure", "skipped"):
            assert truthy(
                predicate(upload_historical)(
                    {
                        "steps": {
                            "redact_native_readback": {"outcome": redaction},
                            "readback_standalone_input": {"outcome": outcome},
                        }
                    }
                )
            ) == (redaction == "success")
    assert re.search(r"path: \.artifacts/native-readback/output", upload_historical)
    assert re.search(
        r"-TestFrameworkLogPath '\.artifacts/native-readback/input/standalone/unity\.log'",
        historical_step("Read historical standalone process and package sources"),
    )
    assert re.search(
        r"-SourceRunId \$env:UH_READBACK_RUN_ID -Repository \$env:UH_READBACK_REPOSITORY",
        historical_step("Resolve exact historical artifact identities"),
    )
    preflight_block = workflow_job(source, "runner-preflight")
    required_labels_match = require_match(
        r"^          required-label-sets: ([^\n]*(?:\n            [^\n]*)*)",
        preflight_block,
        "Preflight required-label-sets expression required",
    )
    required_labels = expression(re.sub(r"^>-\s*", "", required_labels_match[1]))
    for event in ("push", "pull_request", "workflow_dispatch"):
        for request in ("", "39132725629"):
            for build_hash in ("", "a" * 64):
                labels_value = required_labels(
                    {
                        "github": {"event_name": event},
                        "inputs": {
                            "native-readback-run-id": request,
                            "native-readback-runner": "source-runner",
                            "native-readback-build-receipt-sha256": build_hash,
                        },
                    }
                )
                assert isinstance(labels_value, str)
                labels = json.loads(labels_value)
                assert labels == [
                    [
                        "self-hosted",
                        "Windows",
                        "RAM-64GB",
                        *(
                            ["source-runner"]
                            if event == "workflow_dispatch" and request != ""
                            else []
                        ),
                    ]
                ]
                job_controls += 1
    historical_selection = historical_step("Validate historical readback selection")
    assert re.search(
        r"UH_READBACK_MACHINE: \$\{\{ inputs\.native-readback-machine \}\}", historical_job
    )
    assert (
        "if ([Environment]::MachineName -ine $env:UH_READBACK_MACHINE) "
        "{ throw 'Historical readback requires the original machine.' }"
    ) in historical_selection
    assert re.search(r"Require the original runner for historical readback", preflight_block)
    assert re.search(
        r"READBACK_RUNNER: \$\{\{ inputs\.native-readback-runner \}\}", preflight_block
    )
    assert re.search(
        r"READBACK_MACHINE: \$\{\{ inputs\.native-readback-machine \}\}", preflight_block
    )
    measured_host = named_step(
        split_steps(workflow_job(source, "unity-measurements")),
        "Require ELI-MACHINE for benchmarks",
    )
    assert (
        re.search(r"\b(?:DAD|ELI)-MACHINE\b", source.replace(measured_host, "", 1), re.IGNORECASE)
        is None
    )
    for build_hash in ("", "a" * 64):
        for name, allowed in (
            ("Download original latest acceptance evidence", build_hash == ""),
            ("Download original latest standalone evidence", True),
        ):
            assert (
                truthy(
                    predicate(historical_step(name))(
                        {
                            "cancelled": False,
                            "inputs": {"native-readback-build-receipt-sha256": build_hash},
                            "steps": {"readback_selection": {"outcome": "success"}},
                        }
                    )
                )
                == allowed
            )
            job_controls += 1
    preflight_group = folded_scalar(preflight_block, "group", 6)
    preflight_context: dict[str, object] = {
        "github": {
            "event_name": "workflow_dispatch",
            "sha": "abc",
            "ref": "refs/heads/feature",
            "run_id": "101",
            "workflow": "Unity Tests",
            "event": {"pull_request": {}},
        },
        "inputs": {"native-readback-run-id": ""},
    }
    normal_preflight_group = render_group(preflight_group, preflight_context)
    assert normal_preflight_group == "Unity Tests-runner-preflight-refs/heads/feature"
    cast("dict[str, object]", preflight_context["inputs"])["native-readback-run-id"] = "39132725629"
    assert (
        render_group(preflight_group, preflight_context)
        == "Unity Tests-runner-preflight-native-readback-refs/heads/feature-101"
    )
    for event in ("push", "pull_request", "workflow_dispatch"):
        for request in ("", "39132725629"):
            context = {
                "github": {
                    "event_name": event,
                    "workflow": "Unity Tests",
                    "sha": "source-sha",
                    "ref": "refs/heads/feature",
                    "run_id": "456",
                    "event": {"pull_request": {"number": 42} if event == "pull_request" else {}},
                },
                "inputs": {"native-readback-run-id": request},
            }
            readback = event == "workflow_dispatch" and request != ""
            base = (
                "source-sha"
                if event == "push"
                else "42"
                if event == "pull_request"
                else "refs/heads/feature"
            )
            preflight_base = "source-sha" if event == "push" else "refs/heads/feature"
            assert render_group(concurrency_group, context) == (
                "unity-tests-native-readback-refs/heads/feature-456"
                if readback
                else "unity-tests-" + base
            )
            assert render_group(preflight_group, context) == (
                "Unity Tests-runner-preflight-native-readback-refs/heads/feature-456"
                if readback
                else "Unity Tests-runner-preflight-" + preflight_base
            )
    readback_context: dict[str, object] = {
        "github": {
            "event_name": "workflow_dispatch",
            "workflow": "Unity Tests",
            "sha": "source-sha",
            "ref": "refs/heads/feature",
            "run_id": "456",
            "event": {"pull_request": {}},
        },
        "inputs": {"native-readback-run-id": "39132725629"},
    }
    collision_context: dict[str, object] = {
        "github": {
            "event_name": "workflow_dispatch",
            "workflow": "Unity Tests",
            "sha": "source-sha",
            "ref": "refs/heads/feature-native-readback-456",
            "run_id": "456",
            "event": {"pull_request": {}},
        },
        "inputs": {"native-readback-run-id": ""},
    }
    readback_top = render_group(concurrency_group, readback_context)
    readback_preflight = render_group(preflight_group, readback_context)
    assert readback_top == "unity-tests-native-readback-refs/heads/feature-456"
    assert (
        readback_preflight == "Unity Tests-runner-preflight-native-readback-refs/heads/feature-456"
    )
    collision_top = render_group(concurrency_group, collision_context)
    collision_preflight = render_group(preflight_group, collision_context)
    assert collision_top == "unity-tests-refs/heads/feature-native-readback-456"
    assert (
        collision_preflight == "Unity Tests-runner-preflight-refs/heads/feature-native-readback-456"
    )
    assert collision_top != readback_top
    assert collision_preflight != readback_preflight
    assert re.search(r"continue-on-error:", historical_job) is None
    for name, input_id, build in (
        ("Read historical acceptance process evidence", "readback_acceptance_input", False),
        (
            "Read historical standalone process and package sources",
            "readback_standalone_input",
            False,
        ),
        ("Read exact historical native Build evidence", "readback_standalone_input", True),
    ):
        step = historical_step(name)
        assert "-ExpectedMachine $env:UH_READBACK_MACHINE" in step
        if build:
            assert "-ExpectedReceiptSha256 $env:UH_BUILD_RECEIPT_SHA256" in step
            assert (
                "-BuildReceiptPath "
                "'.artifacts/native-readback/input/standalone/build-only-diagnostics/"
                "wproto/native-build-diagnostics/receipt.json'"
            ) in step
        for build_hash in ("", "a" * 64):
            for cancelled in (False, True):
                for download in ("success", "failure", "skipped", "cancelled"):
                    for idle in ("success", "failure", "skipped"):
                        condition = predicate(step)
                        assert truthy(
                            condition(
                                {
                                    "cancelled": cancelled,
                                    "inputs": {"native-readback-build-receipt-sha256": build_hash},
                                    "steps": {
                                        input_id: {"outcome": download},
                                        "readback_host_idle": {"outcome": idle},
                                    },
                                }
                            )
                        ) == (
                            not cancelled
                            and download == "success"
                            and idle == "success"
                            and build == (build_hash != "")
                        )
                        job_controls += 1
    assert job_controls == 304
    print(f"{job_controls} historical readback job predicate controls passed.")


def test_native_build_diagnostic_controls() -> None:
    source = workflow_source()
    job = workflow_job(source, "unity-tests")
    steps = split_steps(job)
    acceptance_node = identified_step(steps, "acceptance_node")
    native_build = identified_step(steps, "native_build_capture")
    native_build_python = identified_step(steps, "native_build_python")
    assert steps.index(acceptance_node) < steps.index(native_build_python)
    assert steps.index(native_build_python) < steps.index(native_build)
    assert steps.index(identified_step(steps, "run_standalone")) < steps.index(native_build)
    assert re.search(r"-StandaloneBuildCapture \$env:UH_NATIVE_BUILD_CAPTURE_MODE", native_build)
    assert re.search(r"-StandaloneBuildCaptureBackend 'IL2CPP'", native_build)
    assert re.search(
        r"UH_NATIVE_DEBUGGER_STANDARD_HEAP: "
        r"\$\{\{ inputs\.native-debugger-standard-heap \}\}",
        native_build,
    )
    assert re.search(
        r"-StandaloneBuildDebuggerStandardHeap:"
        r"\(\$env:UH_NATIVE_DEBUGGER_STANDARD_HEAP -eq 'true'\)",
        native_build,
    )
    assert re.search(r"-Acceptance 'wproto' -UnityVersion '6000\.6\.0f1'", native_build)
    assert re.search(
        r"ArtifactsPath '\.artifacts/unity/6000\.6\.0f1-standalone/build-only-diagnostics'",
        native_build,
    )
    assert 'UH_CENTRAL_LICENSE_RETURN: "true"' in native_build
    assert re.search(r"continue-on-error|CompareLoaderSnaps", native_build) is None
    assert (
        "Standalone native diagnostics require acceptance=none; no timing campaign may run"
    ) in source
    capture_when = predicate(native_build)
    python_when = predicate(native_build_python)
    native_build_controls = 0
    for event in ("workflow_dispatch", "push", "pull_request"):
        for mode in ("standalone", "editmode", "playmode", "all"):
            for acceptance in ("none", "wproto", "all"):
                for version in (
                    "2021.3.45f1",
                    "2022.3.45f1",
                    "6000.5.2f1",
                    "6000.6.0f1",
                ):
                    for requested in (None, False, True):
                        for cancelled in (False, True):
                            for acquired in ("false", "true"):
                                for standalone in ("skipped", "failure", "success"):
                                    for python_setup in ("skipped", "failure", "success"):
                                        for node_setup in ("skipped", "failure", "success"):
                                            context: dict[str, object] = {
                                                "github": {"event_name": event},
                                                "inputs": {
                                                    "native-diagnostics": requested,
                                                    "test-mode": mode,
                                                    "acceptance": acceptance,
                                                },
                                                "matrix": {"unity-version": version},
                                                "cancelled": cancelled,
                                                "steps": {
                                                    "unity_lock": {
                                                        "outputs": {"acquired": acquired}
                                                    },
                                                    "run_standalone": {"outcome": standalone},
                                                    "native_build_python": {
                                                        "outcome": python_setup
                                                    },
                                                    "acceptance_node": {"outcome": node_setup},
                                                },
                                            }
                                            selected = (
                                                event == "workflow_dispatch"
                                                and requested is True
                                                and mode == "standalone"
                                                and acceptance == "none"
                                                and version == "6000.6.0f1"
                                                and not cancelled
                                                and acquired == "true"
                                                and standalone == "success"
                                            )
                                            assert truthy(python_when(context)) == selected, (
                                                f"Python build setup predicate: "
                                                f"{json_text(context)}"
                                            )
                                            assert truthy(capture_when(context)) == (
                                                selected
                                                and python_setup == "success"
                                                and node_setup == "success"
                                            ), f"Capture build predicate: {json_text(context)}"
                                            native_build_controls += 2
    assert native_build_controls == 93312
    print(
        f"{native_build_controls} build-only native diagnostic predicate and wiring controls "
        "passed."
    )


def test_matrix_config_controls() -> None:
    source = workflow_source()
    job = workflow_job(source, "unity-tests")
    native_build = identified_step(split_steps(job), "native_build_capture")
    matrix_config = workflow_job(source, "matrix-config")
    combination = require_match(
        r"^      combine-variants: >-\n((?:        [^\n]+\n)+)",
        matrix_config,
        "matrix-config must publish the shared scheduling decision",
    )
    combine_variants = expression(combination[1].strip())
    for event in ("pull_request", "push", "workflow_dispatch"):
        for lane in ("split", "combined"):
            for versions in (None, "[]", '["2021.3.45f1"]', '["6000.6.0f1"]'):
                for modes in (
                    "",
                    "[]",
                    '["editmode","playmode"]',
                    '["editmode","playmode","standalone"]',
                ):
                    actual = truthy(
                        combine_variants(
                            {
                                "github": {"event_name": event},
                                "inputs": {"latest-mode-scheduling": lane},
                                "steps": {
                                    "resolve": {
                                        "outputs": {
                                            "unity-versions": versions,
                                            "test-modes": modes,
                                        }
                                    }
                                },
                            }
                        )
                    )
                    assert actual == (
                        versions == '["6000.6.0f1"]'
                        and modes != ""
                        and modes != "[]"
                        and (
                            event == "pull_request"
                            or (event == "workflow_dispatch" and lane == "combined")
                        )
                    )
    direct_selection = next(
        (
            step
            for step in split_steps(matrix_config)
            if step.startswith("      - name: Validate Standalone Direct control selection\n")
        ),
        None,
    )
    assert direct_selection is not None, "Hosted Direct selection must precede licensed jobs"
    assert re.search(
        r"run: uv run --project scripts/python~ --locked --no-dev "
        r"python scripts/unity/native_build_selection\.py direct",
        direct_selection,
    )
    setup_python_index = matrix_config.find("uses: ./.github/actions/setup-python-tools")
    assert setup_python_index >= 0, "Python tooling setup must exist in matrix-config"
    assert setup_python_index < matrix_config.index(direct_selection), (
        "Python tooling setup must precede Direct selection"
    )
    assert re.search(
        r"UH_NATIVE_DIAGNOSTICS: \$\{\{ inputs\.native-diagnostics \}\}", direct_selection
    )
    assert re.search(r"UH_NATIVE_MODE: \$\{\{ inputs\.test-mode \}\}", direct_selection)
    assert re.search(r"UH_NATIVE_ACCEPTANCE: \$\{\{ inputs\.acceptance \}\}", direct_selection)
    for event in ("workflow_dispatch", "pull_request", "push", "schedule"):
        for direct in (False, True):
            for cancelled in (False, True):
                assert truthy(
                    predicate(direct_selection)(
                        {
                            "cancelled": cancelled,
                            "github": {"event_name": event},
                            "inputs": {"native-build-direct-control": direct},
                        }
                    )
                ) == (not cancelled and event == "workflow_dispatch" and direct)
    capture_mode_match = require_match(
        r"^          UH_NATIVE_BUILD_CAPTURE_MODE: (.+)$",
        native_build,
        "Native build capture mode expression required",
    )
    capture_mode = expression(capture_mode_match[1])
    for direct_control in (None, False, True):
        assert capture_mode({"inputs": {"native-build-direct-control": direct_control}}) == (
            "Direct" if direct_control is True else "Debugger"
        )
    heap_selection = next(
        (
            step
            for step in split_steps(matrix_config)
            if step.startswith("      - name: Validate Standalone debugger heap selection\n")
        ),
        None,
    )
    assert heap_selection is not None
    assert re.search(
        r"run: uv run --project scripts/python~ --locked --no-dev "
        r"python scripts/unity/native_build_selection\.py heap",
        heap_selection,
    )
    for field, input_name in (
        ("UH_NATIVE_DIAGNOSTICS", "native-diagnostics"),
        ("UH_NATIVE_MODE", "test-mode"),
        ("UH_NATIVE_ACCEPTANCE", "acceptance"),
        ("UH_NATIVE_DIRECT_CONTROL", "native-build-direct-control"),
    ):
        assert f"{field}: ${{{{ inputs.{input_name} }}}}" in heap_selection
    for event in ("workflow_dispatch", "pull_request", "push", "schedule"):
        for heap in (False, True):
            for cancelled in (False, True):
                assert truthy(
                    predicate(heap_selection)(
                        {
                            "cancelled": cancelled,
                            "github": {"event_name": event},
                            "inputs": {"native-debugger-standard-heap": heap},
                        }
                    )
                ) == (not cancelled and event == "workflow_dispatch" and heap)
    attach_option = input_option(
        source,
        "native-build-attach-control",
        "Manual attachment control input must exist",
    )
    assert re.search(r"^        default: false$", attach_option, re.MULTILINE)
    assert re.search(r"^        type: boolean$", attach_option, re.MULTILINE)
    attach_selection = next(
        (
            step
            for step in split_steps(matrix_config)
            if step.startswith("      - name: Validate Standalone debugger attachment selection\n")
        ),
        None,
    )
    assert attach_selection is not None
    for field, input_name, _ in ATTACHMENT_FIELDS:
        assert f"{field}: ${{{{ inputs.{input_name} }}}}" in attach_selection
    assert re.search(
        r"run: uv run --project scripts/python~ --locked --no-dev "
        r"python scripts/unity/native_build_selection\.py attach",
        attach_selection,
    )
    assert re.search(
        r"UH_NATIVE_ATTACH_CONTROL: \$\{\{ inputs\.native-build-attach-control \}\}",
        native_build,
    )
    assert re.search(
        r"-StandaloneBuildAttachToDirect:\(\$env:UH_NATIVE_ATTACH_CONTROL -eq 'true'\)",
        native_build,
    )
    for event in ("workflow_dispatch", "pull_request", "push", "schedule"):
        for attach in (False, True):
            for cancelled in (False, True):
                for startup in (False, True):
                    assert truthy(
                        predicate(attach_selection)(
                            {
                                "cancelled": cancelled,
                                "github": {"event_name": event},
                                "inputs": {
                                    "native-build-attach-control": attach,
                                    "native-build-attach-after-startup": startup,
                                    "native-build-attach-after-shutdown": False,
                                },
                            }
                        )
                    ) == (not cancelled and event == "workflow_dispatch" and (attach or startup))
    startup_option = input_option(
        source,
        "native-build-attach-after-startup",
        "Manual startup-delayed attachment input must exist",
    )
    assert re.search(r"^        default: false$", startup_option, re.MULTILINE)
    assert re.search(r"^        type: boolean$", startup_option, re.MULTILINE)
    for field, input_name in (
        ("UH_NATIVE_ATTACH_CONTROL", "native-build-attach-control"),
        ("UH_NATIVE_ATTACH_AFTER_STARTUP", "native-build-attach-after-startup"),
    ):
        assert f"{field}: ${{{{ inputs.{input_name} }}}}" in attach_selection
    assert re.search(
        r"UH_NATIVE_ATTACH_AFTER_STARTUP: "
        r"\$\{\{ inputs\.native-build-attach-after-startup \}\}",
        native_build,
    )
    assert re.search(
        r"-StandaloneBuildAttachAfterStartup:"
        r"\(\$env:UH_NATIVE_ATTACH_AFTER_STARTUP -eq 'true'\)",
        native_build,
    )
    shutdown_option = input_option(
        source,
        "native-build-attach-after-shutdown",
        "Manual shutdown-delayed attachment input must exist",
    )
    assert re.search(r"^        default: false$", shutdown_option, re.MULTILINE)
    assert re.search(r"^        type: boolean$", shutdown_option, re.MULTILINE)
    assert (
        "UH_NATIVE_ATTACH_AFTER_SHUTDOWN: ${{ inputs.native-build-attach-after-shutdown }}"
    ) in attach_selection
    assert (
        "UH_NATIVE_ATTACH_AFTER_SHUTDOWN: ${{ inputs.native-build-attach-after-shutdown }}"
    ) in native_build
    assert (
        "-StandaloneBuildAttachAfterShutdown:($env:UH_NATIVE_ATTACH_AFTER_SHUTDOWN -eq 'true')"
    ) in native_build
    for event in ("workflow_dispatch", "push", "pull_request"):
        for cancelled in (True, False):
            for attach in (True, False):
                for startup in (True, False):
                    for shutdown in (True, False):
                        assert truthy(
                            predicate(attach_selection)(
                                {
                                    "cancelled": cancelled,
                                    "github": {"event_name": event},
                                    "inputs": {
                                        "native-build-attach-control": attach,
                                        "native-build-attach-after-startup": startup,
                                        "native-build-attach-after-shutdown": shutdown,
                                    },
                                }
                            )
                        ) == (
                            not cancelled
                            and event == "workflow_dispatch"
                            and (attach or startup or shutdown)
                        )


def test_historical_aggregate_controls() -> None:
    source = workflow_source()
    bash = resolve_bash()
    historical_aggregate_controls = 0
    for name in ("unity-tests-aggregate", "unity-tests-single-threaded-aggregate"):
        block = workflow_job(source, name)
        assert "HISTORICAL_READBACK" not in block
        condition_match = require_match(r"^    if: (.+)$", block, f"{name} must exist")
        condition = expression(condition_match[1])
        for event in ("push", "pull_request", "workflow_dispatch"):
            for request in ("", "123"):
                for outcome in ("success", "failure", "cancelled", "skipped"):
                    assert truthy(
                        condition(
                            {
                                "github": {"event_name": event},
                                "inputs": {"native-readback-run-id": request},
                                "needs": {
                                    "unity-tests": {"result": outcome},
                                    "matrix-config": {"outputs": {"combine-variants": "false"}},
                                },
                            }
                        )
                    ) == (
                        name == "unity-tests-single-threaded-aggregate"
                        or event != "workflow_dispatch"
                        or request == ""
                    )
                    historical_aggregate_controls += 1
        program_match = require_match(
            r"^        run: \|\n([\s\S]+)$", block, f"{name} needs an executable result gate"
        )
        program = re.sub(r"^ {10}", "", program_match[1], flags=re.MULTILINE)
        outcomes = ("success", "failure", "cancelled", "skipped")
        split_aggregate = name == "unity-tests-single-threaded-aggregate"
        lane_cases: list[tuple[str, str, str, bool, bool]] = (
            [
                ("workflow_dispatch", "", "false", True, True),
                ("workflow_dispatch", "", "true", True, False),
                ("workflow_dispatch", "123", "false", True, False),
                ("push", "", "false", True, True),
                ("push", "", "true", True, False),
                ("push", "", "false", False, False),
                ("pull_request", "", "false", True, False),
            ]
            if split_aggregate
            else [("", "", "", True, True)]
        )
        env_without_unity_skipped = {
            key: value for key, value in os.environ.items() if key != "UNITY_SKIPPED"
        }
        lane_match = re.search(
            r"^          LANE_SELECTED: >-\n((?: {12}[^\n]+\n)+)", block, re.MULTILINE
        )
        if split_aggregate:
            assert lane_match is not None, "Split aggregate must select its lane"
        evaluate_lane = expression(lane_match[1]) if lane_match is not None else None
        for event, request, combined, ref_protected, expected_selection in lane_cases:
            lane_context: dict[str, object] = {
                "github": {"event_name": event, "ref_protected": ref_protected},
                "inputs": {"native-readback-run-id": request},
                "needs": {"matrix-config": {"outputs": {"combine-variants": combined}}},
            }
            lane_value: Value = evaluate_lane(lane_context) if evaluate_lane is not None else True
            lane_selected = truthy(lane_value)
            assert lane_selected == expected_selection, (
                f"{name} lane selection for {event} protected={ref_protected} combined={combined}"
            )
            for fork, dependabot in ((False, False), (True, False), (False, True)):
                for preflight in outcomes:
                    for licensed in outcomes:
                        for unity_skipped in (False, True):
                            if fork or dependabot:
                                accepted = preflight == "skipped" and licensed == "skipped"
                            elif unity_skipped and not split_aggregate:
                                accepted = preflight == "success" and licensed == "skipped"
                            else:
                                accepted = preflight == "success" and licensed == (
                                    "success" if expected_selection else "skipped"
                                )
                            result = subprocess.run(
                                [bash, "-c", program],
                                env={
                                    **env_without_unity_skipped,
                                    "FORK_PR": js_bool(fork),
                                    "DEPENDABOT_PR": js_bool(dependabot),
                                    "RUNNER_PREFLIGHT_RESULT": preflight,
                                    "UNITY_TESTS_RESULT": licensed,
                                    "LANE_SELECTED": js_bool(lane_selected),
                                    "UNITY_SKIPPED": js_bool(unity_skipped),
                                },
                                capture_output=True,
                                text=True,
                                check=False,
                                timeout=20,
                            )
                            assert (result.returncode == 0) == accepted, (
                                f"{name}: "
                                f"{json.dumps({'event': event, 'request': request, 'combined': combined, 'fork': fork, 'dependabot': dependabot, 'preflight': preflight, 'licensed': licensed, 'unity_skipped': unity_skipped})}: "
                                f"{result.stderr}"
                            )
                            historical_aggregate_controls += 1
    assert historical_aggregate_controls == 816
    print(
        f"{historical_aggregate_controls} diagnostic exclusion and executed qualification "
        "result controls passed."
    )


def test_resolver_skip_job_gate_controls() -> None:
    source = workflow_source()
    unity_skip_controls = 0
    for name in ("unity-tests",):
        block = workflow_job(source, name)
        gate = job_gate(block)
        for event in ("pull_request", "push", "workflow_dispatch"):
            for skip in ("true", "false", "", None):
                context: dict[str, object] = {
                    "github": {
                        "event_name": event,
                        "repository": "Org/Repo",
                        "ref_protected": True,
                        "event": {
                            "pull_request": {
                                "head": {"repo": {"full_name": "Org/Repo"}},
                                "user": {"login": "developer"},
                            }
                        },
                    },
                    "inputs": {"native-readback-run-id": ""},
                    "cancelled": False,
                    "steps": {},
                    "needs": {
                        "matrix-config": {
                            "result": "success",
                            "outputs": {
                                "test-modes": '["editmode","playmode"]',
                                "superseded": "false",
                                "unity-skip": skip,
                            },
                        },
                        "runner-preflight": {"result": "success"},
                    },
                }
                assert truthy(gate(context)) == (
                    not (event == "pull_request" and skip == "true")
                ), (
                    f"{name} queues unless a pull request's resolver proved no Unity input: "
                    f"{event}/{skip}"
                )
                unity_skip_controls += 1
    assert unity_skip_controls == 12
    print(f"{unity_skip_controls} resolver skip job-gate controls passed.")
