"""Stage one PlayMode report and prepare a reviewable benchmark refresh."""

from __future__ import annotations

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path
from xml.etree.ElementTree import ParseError

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unity"))
from evaluate_perf_refresh import count_metrics, evaluate_refresh, inventory
from generate_meta import generate_metadata
from nunit_results import RELATIONAL_BENCHMARK, passed_playmode_output

SCRIPTS = Path(__file__).resolve().parents[1]
RESULTS = Path("perf-results")
DOWNLOAD = Path("perf-download")
DOCUMENT = "Tests/PerformanceEvidence/baseline-tests-performance.md"


def output(key: str, value: str) -> None:
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8", newline="\n") as stream:
        print(f"{key}={value}", file=stream)


def required(key: str, pattern: str) -> str:
    value = os.environ.get(key, "")
    if not re.fullmatch(pattern, value):
        raise ValueError(f"Missing or invalid workflow output {key}")
    return value


def result_file() -> str:
    return required("BENCHMARK_RESULT_FILE", r"results-[0-9]+\.[0-9]+\.[0-9]+f[0-9]+-playmode\.xml")


def require_file(path: Path) -> None:
    if path.resolve() != path.absolute() or not path.is_file() or not path.stat().st_size:
        raise ValueError(f"Expected a nonempty file without links at {path}")


def stage() -> None:
    name = result_file()
    attempt = required("GITHUB_RUN_ATTEMPT", "[1-9][0-9]*")
    commit = required("GITHUB_SHA", "[0-9a-f]{40}")
    profile = name.removeprefix("results-").removesuffix(".xml")
    source = Path(".artifacts/unity/benchmarks") / profile / "results.xml"
    require_file(source)
    target = Path("perf-staging") / name
    target.parent.mkdir()
    with source.open("rb") as reader, target.open("xb") as writer:
        shutil.copyfileobj(reader, writer)
    output("measurement-attempt", attempt)
    output("measurement-commit", commit)


def node(tool: str, *args: str) -> str:
    executable = shutil.which("node")
    if not executable:
        raise ValueError("The benchmark tools require Node.js.")
    script = SCRIPTS / "unity" / "lib" / tool
    return subprocess.run(  # noqa: S603 - fixed repository tools with separate arguments.
        [executable, str(script), *args], stdout=subprocess.PIPE, encoding="utf-8", check=True
    ).stdout


def ensure_metadata(asset: Path) -> None:
    require_file(asset)
    metadata = Path(f"{asset}.meta")
    if not metadata.exists():
        generate_metadata(asset)
    require_file(metadata)
    if not metadata.read_bytes().strip():
        raise ValueError(f"Blank Unity metadata in {metadata}")


def assemble(temp: Path) -> None:
    name = result_file()
    status = required("BENCHMARKS_RESULT", "success|failure|cancelled|skipped")
    # An absent job output must never become a successful diagnostic-only dispatch.
    allowed = required("ALLOW_BASELINE_REFRESH", "true|false") == "true"
    required("EXPECTED_RESULT_COUNT", "1")
    if json.loads(os.environ.get("EXPECTED_RESULT_FILES", "null")) != [name]:
        raise ValueError("EXPECTED_RESULT_FILES must contain exactly the selected PlayMode report")
    if status == "success":
        required("STAGED_RESULTS_ID", "[1-9][0-9]*")
    if DOWNLOAD.is_symlink() or RESULTS.is_symlink():
        raise ValueError("Benchmark inputs and outputs cannot use linked directories.")
    files = inventory(str(DOWNLOAD))
    decision = evaluate_refresh(status, allowed, [name], files, count_metrics(str(DOWNLOAD), files))
    with (temp / "perf-refresh-decision.json").open("x", encoding="utf-8") as stream:
        json.dump(decision, stream)
    if not decision["complete"]:
        output("complete-matrix", "false")
        for reason in decision["reasons"]:
            print(f"::warning::{reason}")
        if status == "success" and (
            decision["invalidSuccessfulMatrix"] or not decision["filesWithMetrics"]
        ):
            raise ValueError(
                "Successful benchmark run has an invalid result identity or missing metrics."
            )
        return
    passed_playmode_output(
        DOWNLOAD / name,
        RELATIONAL_BENCHMARK,
        expected_commit=required("BENCHMARK_COMMIT", "[0-9a-f]{40}"),
    )
    node("benchmark-publication.js")
    ensure_metadata(RESULTS / name)
    output("complete-matrix", "true")


def publish(temp: Path) -> None:
    current = temp / "perf-current.json"
    current.unlink(missing_ok=True)
    report = RESULTS / result_file()
    require_file(report)
    require_file(Path(DOCUMENT))
    node("extract-perf-metrics.js", str(report), "--output", str(current))
    summary = node(
        "publish-benchmark-docs.js",
        "--decision",
        str(temp / "perf-refresh-decision.json"),
        "--current",
        str(current),
        "--document",
        DOCUMENT,
        "--run-url",
        os.environ["BENCHMARK_RUN_URL"],
        "--run-attempt",
        os.environ["BENCHMARK_RUN_ATTEMPT"],
        "--commit",
        os.environ["BENCHMARK_COMMIT"],
        "--ref",
        os.environ["BENCHMARK_PUBLICATION_REF"],
    )
    if json.loads(summary).get("published") is not True:
        raise ValueError("Benchmark measurements were not published.")
    print(summary.strip())


def compare(temp: Path) -> None:
    current = temp / "perf-current.json"
    if RESULTS.is_symlink():
        raise ValueError("Refusing to replace comparisons in a linked directory.")
    markdown = RESULTS / "perf-deltas.md"
    report = RESULTS / "perf-deltas.json"
    complete = False
    try:
        for path in (markdown, report):
            path.unlink(missing_ok=True)
        summary = node(
            "render-perf-deltas.js",
            "--current",
            str(current),
            "--baseline",
            str(RESULTS / "baseline.json"),
            "--out-md",
            str(markdown),
            "--out-json",
            str(report),
            "--require-complete-baseline",
        )
        print(summary.strip())
        flags = re.findall(r"^regressed=(true|false)$", summary, re.MULTILINE)
        if len(flags) != 1:
            raise ValueError("Expected exactly one regression flag in the comparison output.")
        regressed = flags[0]
        for path in (markdown, report):
            ensure_metadata(path)
        output("regressed", regressed)
        if regressed == "true":
            print("::warning::Significant performance regression. See perf-results/perf-deltas.md.")
        complete = True
    finally:
        # Keep current measurements reviewable without a stale comparison or orphaned metadata.
        if not complete:
            for path in (markdown, report):
                for stale in (path, Path(f"{path}.meta")):
                    try:
                        stale.unlink(missing_ok=True)
                    except OSError as error:
                        print(f"Could not remove {stale}: {error}", file=sys.stderr)
        current.unlink(missing_ok=True)


def main() -> int:
    commands = {"assemble": assemble, "publish": publish, "compare": compare}
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["stage", *commands])
    args = parser.parse_args()
    try:
        if args.action == "stage":
            stage()
        else:
            commands[args.action](Path(os.environ["RUNNER_TEMP"]))
    except (KeyError, OSError, ParseError, ValueError, subprocess.CalledProcessError) as error:
        print(f"Benchmark results: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
