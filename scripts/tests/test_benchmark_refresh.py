from __future__ import annotations

import json
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

import pytest
import yaml

SCRIPT_DIRECTORY = Path(__file__).resolve().parents[1] / "unity"
sys.path.insert(0, str(SCRIPT_DIRECTORY.parent))
sys.path.insert(0, str(SCRIPT_DIRECTORY))
sys.path.insert(0, str(SCRIPT_DIRECTORY.parent / "ci"))

import benchmark_results  # noqa: E402
from evaluate_perf_refresh import evaluate_refresh, inventory  # noqa: E402
from github_expression import evaluate, text  # noqa: E402

EDIT = "results-6000.6.7f1-editmode.xml"
PLAY = "results-6000.6.7f1-playmode.xml"
EXTRA = "results-extra-playmode.xml"
TIMING = """
<test-run>
  <test-case fullname="Benchmark.Fixture" result="Passed">
    <output><![CDATA[Sort took 12.34 ms]]></output>
  </test-case>
</test-run>
"""
NO_TIMING = '<test-run><test-case fullname="Benchmark.Fixture" result="Passed" /></test-run>'


@pytest.mark.parametrize(
    ("report", "guide", "comparison", "expected_count"),
    [
        ("failure", "skipped", "skipped", 2),
        ("success", "failure", "skipped", 3),
        ("success", "success", "failure", 4),
        ("success", "success", "success", 8),
    ],
)
def test_recovery_excludes_stale_files_after_generation_failure(
    report: str, guide: str, comparison: str, expected_count: int
) -> None:
    workflow = SCRIPT_DIRECTORY.parents[1] / ".github/workflows/unity-benchmarks.yml"
    job = yaml.safe_load(workflow.read_text(encoding="utf-8"))["jobs"]["commit-perf-results"]
    upload = next(s for s in job["steps"] if s["name"] == "Retain generated results for recovery")
    context = {
        "env": {**job["env"], "BENCHMARK_RESULT_FILE": PLAY},
        "steps": {
            "assemble": {"outputs": {"complete-matrix": "true"}},
            "publish_measurements": {"outcome": report},
            "sync_tables": {"outcome": guide},
            "perf_deltas": {"outcome": comparison},
        },
    }
    assert evaluate(upload["if"], context) is True
    assert evaluate(upload["if"], {**context, "cancelled": True}) is False
    assert evaluate(upload["if"], {**context, "steps": {}}) is False
    paths = re.sub(
        r"\$\{\{[^}]+\}\}",
        lambda match: text(evaluate(match[0], context)),
        upload["with"]["path"],
    )
    outputs = [
        f"perf-results/{PLAY}",
        f"perf-results/{PLAY}.meta",
        "Tests/PerformanceEvidence/baseline-tests-performance.md",
        "docs/features/relational-components/relational-components.md",
        "perf-results/perf-deltas.json",
        "perf-results/perf-deltas.json.meta",
        "perf-results/perf-deltas.md",
        "perf-results/perf-deltas.md.meta",
    ]
    assert sorted(filter(None, paths.splitlines())) == sorted(outputs[:expected_count])


@pytest.mark.parametrize(
    ("status", "allowed", "expected", "actual", "complete", "invalid", "reasons"),
    [
        ("success", True, [EDIT, PLAY], [PLAY, EDIT], True, False, []),
        (
            "failure",
            True,
            [EDIT],
            [EDIT],
            False,
            False,
            ["benchmark aggregate result is failure"],
        ),
        (
            "success",
            False,
            [EDIT],
            [EDIT],
            False,
            False,
            ["this pinned dispatch is diagnostic-only and cannot replace the canonical baseline"],
        ),
        (
            "success",
            True,
            [EDIT],
            [PLAY],
            False,
            True,
            [
                f"result identities differ (missing: {EDIT}; unexpected: {PLAY})",
                "results with no metrics: none",
            ],
        ),
        (
            "success",
            True,
            [EDIT, EDIT],
            [EDIT],
            False,
            True,
            ["result identities differ (missing: none; unexpected: none)"],
        ),
        (
            "success",
            True,
            [],
            [],
            False,
            True,
            ["the expected result matrix is empty"],
        ),
    ],
)
def test_matrix_decision(
    status: str,
    allowed: bool,
    expected: list[str],
    actual: list[str],
    complete: bool,
    invalid: bool,
    reasons: list[str],
) -> None:
    decision = evaluate_refresh(status, allowed, expected, actual, dict.fromkeys(actual, 1))
    assert decision["complete"] is complete
    assert decision["invalidSuccessfulMatrix"] is invalid
    assert decision["reasons"] == reasons
    assert decision["expectedFiles"] == sorted(expected)
    assert decision["actualFiles"] == sorted(actual)


def test_decision_uses_original_utf16_order_and_missing_metric_rule() -> None:
    supplementary = "results-\U00010000.xml"
    private_use = "results-\ue000.xml"
    decision = evaluate_refresh(
        "success",
        True,
        [private_use, supplementary],
        [private_use, supplementary],
        {private_use: 2},
    )
    assert decision["actualFiles"] == [supplementary, private_use]
    assert decision["zeroMetricFiles"] == [supplementary]
    assert decision["filesWithMetrics"] == 1
    assert decision["reasons"] == [f"results with no metrics: {supplementary}"]


def test_inventory_matches_result_names_without_recursing(tmp_path: Path) -> None:
    candidate = tmp_path / "candidate"
    assert inventory(str(candidate)) == []
    candidate.mkdir()
    for name in (EDIT.upper(), "notes.xml", "results-data.txt"):
        (candidate / name).write_text(TIMING, encoding="utf-8")
    ignored = candidate / EXTRA
    ignored.mkdir()
    (ignored / PLAY).write_text(TIMING, encoding="utf-8")
    assert inventory(str(candidate)) == [EDIT.upper()]


def test_inventory_excludes_symbolic_link(tmp_path: Path) -> None:
    data = tmp_path / "actual.xml"
    data.write_text(TIMING, encoding="utf-8")
    try:
        (tmp_path / PLAY).symlink_to(data)
    except OSError as error:
        pytest.skip(f"symbolic-link creation unavailable: {error}")
    assert inventory(str(tmp_path)) == []


def run_script(candidate: Path, report: Path, expected: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [
            sys.executable,
            str(SCRIPT_DIRECTORY / "evaluate_perf_refresh.py"),
            "--benchmark-result",
            "success",
            "--allow-baseline-refresh",
            "true",
            "--expected-files",
            expected,
            "--candidate-dir",
            str(candidate),
            "--output",
            str(report),
        ],
        capture_output=True,
        text=True,
        check=False,
        timeout=30,
    )


@pytest.mark.parametrize("play_output", [TIMING, NO_TIMING])
def test_cli_counts_metrics_per_result_file(tmp_path: Path, play_output: str) -> None:
    assert shutil.which("node"), "The performance tools contract requires Node."
    candidate = tmp_path / "results with spaces"
    candidate.mkdir()
    (candidate / EDIT).write_text(TIMING, encoding="utf-8")
    (candidate / PLAY).write_text(play_output, encoding="utf-8")
    report = tmp_path / "decision.json"
    result = run_script(candidate, report, json.dumps([PLAY, EDIT]))
    assert (result.returncode, result.stdout, result.stderr) == (0, "", "")
    complete = play_output == TIMING
    assert json.loads(report.read_text(encoding="utf-8")) == {
        "complete": complete,
        "invalidSuccessfulMatrix": not complete,
        "reasons": [] if complete else [f"results with no metrics: {PLAY}"],
        "expectedFiles": [EDIT, PLAY],
        "actualFiles": [EDIT, PLAY],
        "expectedCount": 2,
        "actualCount": 2,
        "filesWithMetrics": 2 if complete else 1,
        "missingFiles": [],
        "unexpectedFiles": [],
        "zeroMetricFiles": [] if complete else [PLAY],
    }


def test_cli_rejects_empty_successful_matrix(tmp_path: Path) -> None:
    report = tmp_path / "decision.json"
    result = run_script(tmp_path, report, "[]")
    assert (result.returncode, result.stdout, result.stderr) == (0, "", "")
    decision = json.loads(report.read_text(encoding="utf-8"))
    assert decision["complete"] is False
    assert decision["invalidSuccessfulMatrix"] is True
    assert decision["reasons"] == ["the expected result matrix is empty"]


@pytest.mark.parametrize("expected", ["null", "{}", "[7]", '["unterminated'])
def test_cli_rejects_invalid_expectation_without_overwriting_decision(
    tmp_path: Path, expected: str
) -> None:
    report = tmp_path / "decision.json"
    report.write_text("original", encoding="utf-8")
    result = run_script(tmp_path, report, expected)
    assert (result.returncode, result.stdout) == (1, "")
    assert result.stderr
    assert report.read_bytes() == b"original"


def run_workflow_step(
    root: Path, action: str, **overrides: str
) -> subprocess.CompletedProcess[str]:
    env = dict(
        os.environ,
        RUNNER_TEMP=str(root),
        GITHUB_OUTPUT=str(root / "outputs"),
        GITHUB_RUN_ATTEMPT="2",
        GITHUB_SHA="a" * 40,
        STAGED_RESULTS_ID="123",
        BENCHMARK_RESULT_FILE=PLAY,
        EXPECTED_RESULT_FILES=json.dumps([PLAY]),
        EXPECTED_RESULT_COUNT="1",
        BENCHMARKS_RESULT="success",
        ALLOW_BASELINE_REFRESH="true",
    )
    env.update(overrides)
    return subprocess.run(
        [sys.executable, str(SCRIPT_DIRECTORY.parent / "ci/benchmark_results.py"), action],
        cwd=root,
        env=env,
        text=True,
        capture_output=True,
        timeout=30,
        check=False,
    )


@pytest.mark.parametrize(
    ("key", "value"),
    [
        ("ALLOW_BASELINE_REFRESH", ""),
        ("ALLOW_BASELINE_REFRESH", "invalid"),
        ("EXPECTED_RESULT_COUNT", "2"),
        ("EXPECTED_RESULT_FILES", json.dumps([EXTRA])),
        ("BENCHMARKS_RESULT", ""),
        ("STAGED_RESULTS_ID", ""),
    ],
)
def test_malformed_workflow_outputs_cannot_silently_lose_results(
    tmp_path: Path, key: str, value: str
) -> None:
    candidate = tmp_path / "perf-download"
    candidate.mkdir()
    (candidate / PLAY).write_text(TIMING, encoding="utf-8")
    result = run_workflow_step(tmp_path, "assemble", **{key: value})
    assert result.returncode != 0
    assert key in result.stderr
    assert not (tmp_path / "outputs").exists()
    assert not (tmp_path / "perf-results").exists()


@pytest.mark.parametrize(
    ("status", "allow", "xml", "expect_error"),
    [
        ("success", "false", TIMING, False),
        ("success", "true", NO_TIMING, True),
        ("success", "true", "", True),
        ("failure", "true", TIMING, False),
        ("skipped", "true", "", False),
        ("cancelled", "true", "", False),
    ],
)
def test_workflow_holds_back_incomplete_or_diagnostic_results(
    tmp_path: Path, status: str, allow: str, xml: str, expect_error: bool
) -> None:
    if xml:
        candidate = tmp_path / "perf-download"
        candidate.mkdir()
        (candidate / PLAY).write_text(xml, encoding="utf-8")
    result = run_workflow_step(
        tmp_path, "assemble", BENCHMARKS_RESULT=status, ALLOW_BASELINE_REFRESH=allow
    )
    assert result.returncode == int(expect_error), result.stderr
    assert (tmp_path / "outputs").read_bytes() == b"complete-matrix=false\n"
    assert not (tmp_path / "perf-results").exists()


@pytest.mark.parametrize("source", [None, b"", b"<test-run/>\r\n"])
def test_stage_identifies_the_original_measurement(tmp_path: Path, source: bytes | None) -> None:
    measurements = tmp_path / ".artifacts/unity/benchmarks/6000.6.7f1-playmode"
    measurements.mkdir(parents=True)
    if source is not None:
        (measurements / "results.xml").write_bytes(source)
    result = run_workflow_step(tmp_path, "stage")
    outputs = tmp_path / "outputs"
    if source:
        assert result.returncode == 0, result.stderr
        assert (tmp_path / "perf-staging" / PLAY).read_bytes() == source
        assert (
            outputs.read_bytes()
            == b"measurement-attempt=2\nmeasurement-commit=" + b"a" * 40 + b"\n"
        )
    else:
        assert result.returncode != 0
        assert "results.xml" in result.stderr
        assert not outputs.exists()
        assert not (tmp_path / "perf-staging" / PLAY).exists()


@pytest.mark.parametrize(
    ("key", "value"),
    [
        ("BENCHMARK_RESULT_FILE", f"../{PLAY}"),
        ("BENCHMARK_RESULT_FILE", EDIT),
        ("GITHUB_RUN_ATTEMPT", "0"),
        ("GITHUB_RUN_ATTEMPT", "1\nname=value"),
        ("GITHUB_SHA", "bad"),
    ],
)
def test_stage_rejects_invalid_measurement_identity(tmp_path: Path, key: str, value: str) -> None:
    result = run_workflow_step(tmp_path, "stage", **{key: value})
    assert result.returncode == 1
    assert key in result.stderr
    assert not (tmp_path / "outputs").exists()
    assert not (tmp_path / "perf-staging").exists()


def test_stage_refuses_to_relabel_previous_measurements(tmp_path: Path) -> None:
    measurements = tmp_path / ".artifacts/unity/benchmarks/6000.6.7f1-playmode"
    measurements.mkdir(parents=True)
    (measurements / "results.xml").write_text(TIMING, encoding="utf-8")
    prior = tmp_path / "perf-staging" / PLAY
    prior.parent.mkdir()
    prior.write_bytes(b"previous run")
    result = run_workflow_step(tmp_path, "stage")
    assert result.returncode == 1
    assert prior.read_bytes() == b"previous run"
    assert not (tmp_path / "outputs").exists()


def test_publish_cannot_reuse_metrics_without_the_assembled_report(tmp_path: Path) -> None:
    current = tmp_path / "perf-current.json"
    current.write_bytes(b'[{"median":0.001}]')
    result = run_workflow_step(tmp_path, "publish")
    assert result.returncode == 1
    assert PLAY in result.stderr
    assert not current.exists()


@pytest.mark.parametrize("status", ["", "regressed=false\nregressed=true\n", "regressed=unknown"])
def test_ambiguous_comparison_removes_partial_outputs(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, status: str
) -> None:
    monkeypatch.chdir(tmp_path)
    monkeypatch.setenv("GITHUB_OUTPUT", str(tmp_path / "outputs"))
    results = tmp_path / "perf-results"
    results.mkdir()
    current = tmp_path / "perf-current.json"
    current.write_text("[]", encoding="utf-8")

    def incomplete_renderer(tool: str, *args: str) -> str:
        assert tool == "render-perf-deltas.js"
        for flag in ("--out-json", "--out-md"):
            path = Path(args[args.index(flag) + 1])
            path.write_bytes(b"partial report")
            Path(f"{path}.meta").write_bytes(b"metadata")
        return status

    monkeypatch.setattr(benchmark_results, "node", incomplete_renderer)
    with pytest.raises(ValueError, match="exactly one regression flag"):
        benchmark_results.compare(tmp_path)
    assert not current.exists()
    assert not (tmp_path / "outputs").exists()
    assert not list(results.iterdir())


def test_comparison_cannot_delete_reports_through_linked_directory(tmp_path: Path) -> None:
    outside = tmp_path / "other-results"
    outside.mkdir()
    report = outside / "perf-deltas.md"
    report.write_bytes(b"keep")
    try:
        (tmp_path / "perf-results").symlink_to(outside, target_is_directory=True)
    except OSError as error:
        pytest.skip(f"symbolic-link creation unavailable: {error}")
    result = run_workflow_step(tmp_path, "compare")
    assert result.returncode == 1
    assert report.read_bytes() == b"keep"


def link_directory(link: Path, destination: Path) -> None:
    link.parent.mkdir(parents=True, exist_ok=True)
    destination.mkdir()
    try:
        link.symlink_to(destination, target_is_directory=True)
    except OSError as error:
        pytest.skip(f"symbolic-link creation unavailable: {error}")


def test_stage_will_not_follow_a_linked_unity_profile(tmp_path: Path) -> None:
    outside = tmp_path / "elsewhere"
    link_directory(tmp_path / ".artifacts/unity/benchmarks/6000.6.7f1-playmode", outside)
    (outside / "results.xml").write_text(TIMING, encoding="utf-8")
    result = run_workflow_step(tmp_path, "stage")
    assert result.returncode == 1
    assert "results.xml" in result.stderr
    assert not (tmp_path / "outputs").exists()
    assert not (tmp_path / "perf-staging").exists()


def publish_timing(tmp_path: Path) -> subprocess.CompletedProcess[str]:
    measurement = tmp_path / "perf-results" / PLAY
    measurement.parent.mkdir()
    measurement.write_text(TIMING, encoding="utf-8")
    (tmp_path / "perf-refresh-decision.json").write_text(
        json.dumps(evaluate_refresh("success", True, [PLAY], [PLAY], {PLAY: 1})), encoding="utf-8"
    )
    return run_workflow_step(
        tmp_path,
        "publish",
        BENCHMARK_RUN_URL="https://github.com/owner/repo/actions/runs/10",
        BENCHMARK_RUN_ATTEMPT="1",
        BENCHMARK_COMMIT="a" * 40,
        BENCHMARK_PUBLICATION_REF="main",
    )


def test_publication_cannot_write_through_an_evidence_directory_link(tmp_path: Path) -> None:
    outside = tmp_path / "elsewhere"
    link_directory(tmp_path / "Tests/PerformanceEvidence", outside)
    document = outside / "baseline-tests-performance.md"
    document.write_bytes(
        b"<!-- CURRENT_BENCHMARK_RESULTS_START -->\nold\n<!-- CURRENT_BENCHMARK_RESULTS_END -->\n"
    )
    before = document.read_bytes()
    result = publish_timing(tmp_path)
    assert result.returncode == 1
    assert document.name in result.stderr
    assert document.read_bytes() == before


def test_publish_and_compare_preserve_current_measurements(tmp_path: Path) -> None:
    document = tmp_path / benchmark_results.DOCUMENT
    document.parent.mkdir(parents=True)
    document.write_bytes(
        b"<!-- CURRENT_BENCHMARK_RESULTS_START -->\nold\n<!-- CURRENT_BENCHMARK_RESULTS_END -->\n"
    )
    published = publish_timing(tmp_path)
    assert published.returncode == 0, published.stderr
    report = document.read_text(encoding="utf-8")
    assert "https://github.com/owner/repo/actions/runs/10), attempt 1." in report
    assert "a" * 40 in report
    assert "12.34" in report
    current = tmp_path / "perf-current.json"
    metrics = json.loads(current.read_bytes())
    assert len(metrics) == 1
    assert metrics[0]["median"] == 12.34

    results = tmp_path / "perf-results"
    baseline = results / "baseline.json"
    baseline.write_bytes(b'{"metrics":[]}')
    compared = run_workflow_step(tmp_path, "compare")
    assert compared.returncode == 0, compared.stderr
    assert (tmp_path / "outputs").read_text(encoding="utf-8") == "regressed=false\n"
    comparison = json.loads((results / "perf-deltas.json").read_bytes())
    assert comparison["noBaseline"] is True
    assert comparison["newMetrics"] == metrics
    assert "Captured **1** metric" in (results / "perf-deltas.md").read_text(encoding="utf-8")
    for name in ("perf-deltas.json.meta", "perf-deltas.md.meta"):
        assert (results / name).read_bytes().strip()
    assert baseline.read_bytes() == b'{"metrics":[]}'
    assert not current.exists()


@pytest.mark.parametrize("fault", ["folder", "metadata-folder", "linked", "empty"])
def test_failed_comparison_isolates_bad_output_and_cleans_siblings(
    tmp_path: Path, fault: str
) -> None:
    results = tmp_path / "perf-results"
    results.mkdir()
    baseline = results / "baseline.json"
    baseline.write_bytes(b'{"metrics":[]}')
    current = tmp_path / "perf-current.json"
    current.write_bytes(b'[{"test":"Sort","sampleGroup":"Time","unit":"ms","median":1}]')
    for name in ("perf-deltas.json", "perf-deltas.json.meta"):
        (results / name).write_bytes(b"old")
    damaged = results / ("perf-deltas.md" if fault == "folder" else "perf-deltas.md.meta")
    if fault.endswith("folder"):
        damaged.mkdir()
        (damaged / "sentinel").write_bytes(b"keep")
    elif fault == "linked":
        try:
            damaged.symlink_to(baseline)
        except OSError as error:
            pytest.skip(f"symbolic-link creation unavailable: {error}")
    else:
        damaged.touch()
    result = run_workflow_step(tmp_path, "compare")
    assert result.returncode == 1
    failure = result.stderr.splitlines()[-1]
    assert failure.startswith("Benchmark results:")
    assert damaged.name in failure
    assert not current.exists()
    assert not (tmp_path / "outputs").exists()
    assert baseline.read_bytes() == b'{"metrics":[]}'
    if fault.endswith("folder"):
        assert (damaged / "sentinel").read_bytes() == b"keep"
        assert set(results.iterdir()) == {baseline, damaged}
    else:
        assert set(results.iterdir()) == {baseline}
