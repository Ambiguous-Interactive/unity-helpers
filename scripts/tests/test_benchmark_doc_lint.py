"""Exercise the generated region and hand-entered benchmark checks together."""

from __future__ import annotations

import os
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from benchmark_doc_lint import check_feature_docs

GUIDE = "docs/features/relational-components/relational-components.md"
OTHER = "docs/features/utilities/nested/other.md"
START = "<!-- BENCHMARK_TABLE_START: relational-assignment-throughput -->"
END = "<!-- BENCHMARK_TABLE_END: relational-assignment-throughput -->"
TABLE = "| Lookup | Ops/s |\n| --- | ---: |\n| Warm | 1,234 |\n\nMeasured in 2 ms."
REGION = f"{START}\n\n{TABLE}\n\n{END}"


def page(root: Path, relative: str, text: str) -> Path:
    path = root / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(text.encode())
    return path


@pytest.mark.parametrize("newline", ["\n", "\r\n"])
def test_sync_changes_only_stale_content_and_leaves_current_file_untouched(
    tmp_path: Path, newline: str
) -> None:
    before, after = "# Guide\r\n\n", "\n\n## Notes\r\nUnicode · Ω"
    stale = f"{before}{START}{newline}stale{newline}{END}{after}"
    guide = page(tmp_path, GUIDE, stale)
    with pytest.raises(ValueError, match=rf"{GUIDE}:3: .*stale"):
        check_feature_docs(tmp_path, TABLE)
    assert guide.read_bytes() == stale.encode()

    check_feature_docs(tmp_path, TABLE, write=True)
    assert guide.read_bytes() == (before + REGION.replace("\n", newline) + after).encode()
    os.utime(guide, (100, 100))
    modified = guide.stat().st_mtime_ns
    check_feature_docs(tmp_path, TABLE)
    check_feature_docs(tmp_path, TABLE, write=True)
    assert guide.stat().st_mtime_ns == modified


@pytest.mark.parametrize(
    "text",
    [
        "# No markers",
        f"Lead <div hidden>\n\n{REGION}\n\n</div>",
        f"Previous <template>\n\n{REGION}\n\n</template>",
        f"<div hidden>\n\n{REGION}\n\n</div>",
        f"<template>\n\n{REGION}\n\n</template>",
        f"<table><tr><td hidden><table><tr><td>0</td></tr></table>\n\n{REGION}\n\n</td></tr></table>",
        f"<section style='display: none'>\n\n{REGION}\n\n</section>",
        START,
        END,
        f"{END}\n{START}",
        f"{REGION}\n{REGION}",
        f"{START}\n{REGION}\n{END}",
        REGION.replace("relational-assignment-throughput", "unknown"),
        f"Paragraph {REGION}",
        f"{REGION} trailing prose",
        f"```markdown\n{REGION}\n```",
        f"~~~text\n{REGION}\n~~~",
        f"<!-- hidden\n{REGION}",
        f"{START}\n```text\n{END}\n```",
    ],
)
def test_sync_requires_one_visible_standalone_marker_pair(tmp_path: Path, text: str) -> None:
    guide = page(tmp_path, GUIDE, text)
    with pytest.raises(ValueError, match=rf"{GUIDE}:\d+: .*marker"):
        check_feature_docs(tmp_path, TABLE, write=True)
    assert guide.read_bytes() == text.encode()


@pytest.mark.parametrize("directory", ["", "docs/features", "docs/features/other"])
def test_missing_required_guide_fails(tmp_path: Path, directory: str) -> None:
    if directory:
        page(tmp_path, f"{directory}/other.md", "Text.")
    with pytest.raises(ValueError, match="docs/features"):
        check_feature_docs(tmp_path, TABLE)


@pytest.mark.parametrize(
    "table",
    [
        "",
        "No results",
        "| Lookup | Ops/s |\n| --- | ---: |",
        "| Lookup | Ops/s |\n| --- | ---: |\n| Scenario 12 | n/a |",
    ],
)
def test_empty_renderer_output_cannot_replace_a_table(tmp_path: Path, table: str) -> None:
    guide = page(tmp_path, GUIDE, REGION)
    with pytest.raises(ValueError, match="numeric"):
        check_feature_docs(tmp_path, table, write=True)
    assert guide.read_bytes() == REGION.encode()


@pytest.mark.parametrize("other", [REGION.encode(), b"Measured 4 ms.", b"\xff"])
def test_another_invalid_page_prevents_sync(tmp_path: Path, other: bytes) -> None:
    stale = f"{START}\n{END}"
    guide = page(tmp_path, GUIDE, stale)
    page(tmp_path, OTHER, "").write_bytes(other)
    with pytest.raises(ValueError, match=OTHER):
        check_feature_docs(tmp_path, TABLE, write=True)
    assert guide.read_bytes() == stale.encode()


@pytest.mark.parametrize(
    "claim",
    [
        "Rebuild takes 1.2 seconds.",
        "<p>Rebuild took 5 ms.</p>",
        "<!-- ignored --> Sort took 4 ms.",
        "The benchmark measured a duration of 2 seconds.",
        "Calls take 3 msecs.",
        "Measured **100** `ms`.",
        "Latency was lower by 12%.",
        "The benchmark showed a 30% reduction in latency.",
        "The benchmark showed a 30% reduction in measured latency.",
        "We saw a 20% reduction in median lookup latency.",
        "A 30% reduction in load time to reach the title screen.",
        "At half time scale we measured a 30% reduction in latency.",
        "A 30% reduction in time offset the higher startup cost.",
        "Using 50% of the former time offsets the setup cost.",
        "Changes that use 50% of the original time offset the higher startup cost.",
        "Use 2x the time to complete the benchmark.",
        "Use 50% of the former time. Check the time offset.",
        "Use a 30% reduction in measured load time offset by extra allocations as the baseline.",
        "Use a 30% reduction in median lookup time offset by larger tables as the baseline.",
        "A 20% decrease in time offsets an initial delay.",
        "A 15% reduction in time scales with input size.",
        "Using 50% of the original time scales linearly with input size.",
        "A 30% reduction in load time offset the higher startup cost.",
        "A 30% reduction in elapsed time scales with input size.",
        "A 30% reduction in measured time offset the initial penalty.",
        "A 30% reduction in median time scales linearly with input size.",
        "<p>A <strong>17 percent</strong> reduction in lookup time.</p>",
        "We observed a **10%** latency reduction.",
        "A 25% increase in throughput.",
        "Throughput improved by 10%.",
        "Time reduced by 13%.",
        "Ops/s: 1234",
        "A 50% speed increase.",
        "The build completed after 3 seconds.",
        "The test ran for 12 ms.",
        "Each frame takes about 6 milliseconds.",
        "Completed in 1.2 s per operation.",
        "Lookups cost ~1\u20133ms per image.",
        "Warm cache: **12** ns.",
        "One call measured 178.4 µs.",
        "A read takes .4 μs.",
        "A write took 4us/op.",
        "Sort time: 98 microseconds.",
        "The budget is 4 ms, but sorting took 12 ms.",
        "Lookup sustains 42,000 ops/s.",
        "The new path handles 1.5M assignments per second.",
        "Rates reach 10 MB/sec.",
        "Throughput hit 500k/s.",
        "Lookups reached 2.34x and 2.90x Dictionary throughput.",
        "Construction took 24\u201329% longer.",
        "Lookup medians take 1.56\u20132.00 times current main.",
        "Construction took about 24\u201329% longer.",
        "Lookup medians take 1.56\u20132.00 times current `main`.",
        "Loop takes 0.5x baseline time.",
        "A random draw measured at **2.49x** on Mono.",
        "The controls take about 1\u20133% of the former time.",
        "It runs 3 times faster.",
        "The lookup is 3-fold faster.",
        "Run time dropped by 75%.",
        "The speed improvement is 3x.",
        "Lookup (ms): 123.",
        "<table><tr><th>Time (ms)</th></tr><tr><td>120</td></tr></table>",
        "<table><tr><th>Latency</th></tr><tr><th>Mean</th></tr><tr><td>120</td></tr></table>",
        "<table><tr><th>Rel/Manual</th></tr><tr><th>Ratio</th></tr><tr><td>0.09</td></tr></table>",
        "<table><tr><th>Rel/Manual</tr><tr><td>0.09x</tr></table>",
        "<table><thead><tr><th>Rel/Manual</thead><tbody><tr><td>0.09x</tbody></table>",
        "See <table><tr><th>Lookup<th>Rel/Manual<tr><td>Warm<td>`0.09x`</table>",
        "It is [1.5x faster](https://example.org).",
        "It is **2\u00d7** as fast.",
        "This is 12% faster.",
        "The rewrite gives a 2x speedup.",
        "A speed-up of 4.5x.",
        "Speedup: **2\u00d7**.",
        "The capture is 13.4x the cost of the log.",
        "Queries run 10-100x\nfaster.",
        "Lookups are `1.5x` faster.",
        "Lookup took `3 ms`.",
        "`Run(10s) mean(12 ms)`",
        "`Run(10s) took 5.1 ms`",
        "`Lookup took 5.1 ms`",
        "`Math.Max(1, Math.Round(2.5))` took 5 ms.",
        "<code>Run(10s) mean(12 ms)</code>",
        "<pre>median(12ms)</pre>",
        "<pre>Lookup took 12 ms.</pre>",
    ],
)
def test_hand_entered_claim_in_nested_guide_reports_its_line(tmp_path: Path, claim: str) -> None:
    page(tmp_path, GUIDE, REGION)
    page(tmp_path, OTHER, f"# Guide\n\n```text\nLine\n```\n\nContext.\n{claim}")
    with pytest.raises(ValueError, match=rf"{OTHER}:8: .*benchmark"):
        check_feature_docs(tmp_path, TABLE)


@pytest.mark.parametrize(
    "header",
    [
        "Elapsed",
        "**Mean** (ms)",
        "Latency",
        "Lookup latency (timeout: 500 ms)",
        "Time [ms] (frame budget: 16 ms)",
        "Speed-up",
        "Throughput",
        "Ops/s",
        "Time",
        "Median [ms]",
        "`ms`",
        "Duration",
        "`Rel`/`Manual`",
        "<code>Time (ms)</code>",
        "<code>Time(ms)</code>",
        "<code>Cost(ms)</code>",
        "`Cost(ms)`",
        "<code>Lookup2D(ms)</code>",
        "`P95Cost(ns)`",
    ],
)
def test_unitless_data_in_measurement_columns_fails(tmp_path: Path, header: str) -> None:
    page(tmp_path, GUIDE, f"{REGION}\n\nName | {header}\n:-- | --:\nWarm | **1,234**")
    with pytest.raises(ValueError, match=rf"{GUIDE}:13: .*benchmark"):
        check_feature_docs(tmp_path, TABLE)


@pytest.mark.parametrize("kind", ["markdown", "html", "inline"])
def test_settings_annotations_do_not_hide_measured_cells(tmp_path: Path, kind: str) -> None:
    stale = f"{START}\n{END}"
    guide = page(tmp_path, GUIDE, stale)
    if kind == "markdown":
        table = "Lookup | {}\n:-- | --:\nWarm | 12.5"
    else:
        prefix = "See " if kind == "inline" else ""
        table = f"{prefix}<table><tr><th>{{}}</th></tr><tr><td>12.5</td></tr></table>"
    for label in (
        "Lookup latency (timeout: 500 ms)",
        "Mean (ms) (timeout [ms]: 5)",
        "Mean (timeout: 5 ms) [ms]",
        "Time [budget: 16 ms]",
        "Latency (time scale: 0.5)",
        "Latency at time scale 0.5",
        "Mean [ms] at time scale 0.5",
    ):
        page(tmp_path, OTHER, table.format(label))
        with pytest.raises(ValueError, match=rf"{OTHER}:\d+: .*benchmark cell"):
            check_feature_docs(tmp_path, TABLE, write=True)
        assert guide.read_bytes() == stale.encode()
    page(tmp_path, GUIDE, REGION)
    for label in (
        "Timeout (ms)",
        "Frame budget (ms)",
        "Time budget (ms)",
        "Size (timeout: 5 ms)",
        "Size (timeout [ms]: 5)",
        "Time step (ms)",
        "Time offset [s]",
    ):
        page(tmp_path, OTHER, table.format(label))
        check_feature_docs(tmp_path, TABLE)


@pytest.mark.parametrize(
    ("header", "value"),
    [
        ("Rel/Manual", "0.09x"),
        ("Relational / Manual", "0.09"),
        ("Manual/Rel", "11.1"),
        ("Manual / Relational", "11.1\u00d7"),
        ("Performance ratio", "0.09"),
    ],
)
@pytest.mark.parametrize("kind", ["markdown", "html", "inline"])
def test_handwritten_ratio_prevents_refresh(
    tmp_path: Path, header: str, value: str, kind: str
) -> None:
    stale = f"{START}\n{END}"
    guide = page(tmp_path, GUIDE, stale)
    if kind == "markdown":
        table = f"Lookup | `{header}`\n:-- | --:\nWarm | **{value}**"
    else:
        prefix = "See " if kind == "inline" else ""
        table = (
            f"{prefix}<table><tr><th>{header}</th></tr>"
            f"<tr><td><strong>{value}</strong></td></tr></table>"
        )
    page(tmp_path, OTHER, table)
    with pytest.raises(ValueError, match=rf"{OTHER}:\d+: .*benchmark"):
        check_feature_docs(tmp_path, TABLE, write=True)
    assert guide.read_bytes() == stale.encode()


@pytest.mark.parametrize("prefix", ["", "See "])
@pytest.mark.parametrize("tag", ["code", "pre"])
def test_html_measurement_columns_distinguish_code_samples_from_values(
    tmp_path: Path, prefix: str, tag: str
) -> None:
    page(tmp_path, GUIDE, REGION)
    table = (
        f"{prefix}<table><tr><th>Time (ms)</th></tr><tr><td><{tag}>{{}}</{tag}></td></tr></table>"
    )
    for example in (
        "TimeSpan.FromSeconds(2)",
        "TimeSpan.FromSeconds(\n  2\n)",
        "TimeSpan.FromSeconds(<span>2</span>)",
        "Run(10s)",
        "var timeout = TimeSpan.FromSeconds(2);",
        "Task.Delay(TimeSpan.FromSeconds(2));",
        "Math.Max(1, Math.Round(2.5))",
        "var ms = Max(1, 2);",
        "Task.FromResult&lt;int&gt;(2)",
        "TimeSpan.FromSeconds(1).Add(TimeSpan.FromSeconds(2))",
    ):
        page(tmp_path, OTHER, table.format(example))
        check_feature_docs(tmp_path, TABLE)
    for measurement in (
        "12.5",
        " 12.5 ",
        "12 ms",
        "&lt;1 ms",
        "≈1.2 ms",
        "mean: 5.1",
        "Latency(12.5 ms)",
        "Throughput(500 ops/s)",
        "Speedup(1.5x)",
        "Run(10s) mean(12 ms)",
        "Median(12.5)",
        "Max(12 ms)",
        "p95(12)",
        "Run(10s) took 5.1 ms",
        "12.5 <span>Task.Delay(2)</span>",
    ):
        page(tmp_path, OTHER, table.format(measurement))
        with pytest.raises(ValueError, match=rf"{OTHER}:1: .*benchmark"):
            check_feature_docs(tmp_path, TABLE)


def test_inline_timing_column_allows_source_expressions(tmp_path: Path) -> None:
    page(tmp_path, GUIDE, REGION)
    page(
        tmp_path,
        OTHER,
        "| Time (ms) |\n| --- |\n"
        "| `var ms = Max(1, 2);` |\n"
        "| `var task = Task.FromResult<int>(2);` |\n"
        "| `new List<int>(4)` |\n"
        "| `var count = 42;` |",
    )
    check_feature_docs(tmp_path, TABLE)


@pytest.mark.parametrize(
    "setting",
    ["time scale", "time scales", "time-scale", "Time.timeScale", "time window", "time offset"],
)
def test_gameplay_time_settings_are_not_elapsed_measurements(tmp_path: Path, setting: str) -> None:
    page(tmp_path, GUIDE, REGION)
    for example in (
        f"The slow-motion effect applies a 30% reduction in {setting}.",
        f"<p>Use 50% of the original {setting}.</p>",
        f"Use 2x the {setting}.",
        f"Use 25% more {setting}.",
        f"Use 25% less {setting} for this effect.",
        f"Use 50% of the former {setting} that you configured.",
        f"Use 2x the {setting} only when paused.",
        f"| {setting} |\n| --- |\n| 0.5 |",
        f"<table><tr><th>{setting}</th></tr><tr><td>0.5</td></tr></table>",
    ):
        page(tmp_path, OTHER, example)
        check_feature_docs(tmp_path, TABLE)
    page(tmp_path, OTHER, f"A 30% reduction in {setting} led to a 15% reduction in elapsed time.")
    with pytest.raises(ValueError, match="15% reduction in elapsed time"):
        check_feature_docs(tmp_path, TABLE)


def test_control_before_a_claim_reports_the_measurement(tmp_path: Path) -> None:
    page(tmp_path, GUIDE, REGION)
    for setting in (
        "Use 50% of the original time scale with this effect",
        "Use 25% less time offset this frame",
        "Use 50% of the original time offset the designer configured",
        "Check the animation. Apply 2x the time offsets a designer specified",
        "Apply a 30% reduction in time offset the designer configured",
    ):
        page(tmp_path, OTHER, f"{setting}.")
        check_feature_docs(tmp_path, TABLE)
        page(tmp_path, OTHER, f"{setting} for a 12% speedup.")
        with pytest.raises(ValueError, match="12% speedup"):
            check_feature_docs(tmp_path, TABLE)


def test_directory_access_failure_prevents_sync(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    guide = page(tmp_path, GUIDE, REGION)
    denied = page(tmp_path, OTHER, "Guide").parent
    iterdir = Path.iterdir

    def list_directory(path: Path) -> list[Path]:
        if path == denied:
            raise PermissionError(f"Cannot read {path}")
        return list(iterdir(path))

    monkeypatch.setattr(Path, "iterdir", list_directory)
    with pytest.raises(ValueError, match=r"Cannot read .*nested"):
        check_feature_docs(tmp_path, TABLE.replace("1,234", "4,321"), write=True)
    assert guide.read_bytes() == REGION.encode()


def test_examples_settings_and_unrelated_numbers_are_allowed(tmp_path: Path) -> None:
    page(tmp_path, GUIDE, REGION)
    page(tmp_path, "docs/contributing/other.md", "Lookup takes 2 ms.")
    page(
        tmp_path,
        OTHER,
        """# Quick Start (60 Seconds)

`DefaultBudgetMilliseconds` (4 ms) budget. The frame budget accepts 1\u2013100 ms.
Replacement waits 10 ms and 20 ms between attempts. Retry after a 250 ms timeout.
Apply the buff for 5 seconds, then refresh every 10s. Use 100s of agents.
Frame budget (ms): 16. Timeout (ms): 500. Delay [s] = 8.\nSet speed to 3 m/s. Cover 2 meters per second. The effect lasts 2 seconds. Set the effect duration to 5 seconds.

| Timeout (ms) | Interval (s) |
| ------------ | ------------ |
| 5 ms | 8s |


The landing keyframe has index `45` and time `3.75` seconds.
The authored clip length is `5.25` seconds.
Apply haste 3 times. Increase movement to 150% of base speed.
The shield grants a 30% reduction in damage and a 20% reduction in cooldown time.
The player earns a 30% increase in time budget and a 15% reduction in time to respawn.
The time window lasts 2 seconds.
Each input opens a 12 ms time window. Use a 5 ms time offset.
The haste buff runs 25% longer with each stack. It was observed 3 times at 10% health.
An armored enemy takes 50% baseline damage. A shielded enemy takes 0.5x baseline damage.
The widest sprite measured at 2x scale.
Grow 1.5x up to 4000. Keep a 2x buffer. Sprites at 1024\u00d71024 need more memory.
The grid costs 2.5x the anchored one. Spatial trees need 10-100x fewer checks.
Use `Wait(12 ns)` only in tests. [Details](https://example.org/12ms)
https://example.org/12ms and <https://example.org/12ms>

<!-- Timing was 8 ms. -->

~~~text
Measured 12 ms.
~~~

    var t = 3; // 3 ms

| Speed | Samples |
| --- | ---: |
| Fast | 25 |

| Size | Ratio | Scale | Rel/Manual |
| --- | --- | --- | --- |
| 1024\u00d71024 | 16:9 | 2x | N/A |

| Texture scale | Ratio | `Time.timeScale` | `Animator.speed` |
| --- | --- | --- | --- |
| Retina | 2x | 0.5 | 1 |

<table><tr><th>Dimensions</th><th>Pixel ratio</th></tr><tr><td>1024x1024</td><td>2x</td></tr></table>

<table><tr><th>Time window (ms)</th></tr><tr><td>12 ms</td></tr></table>

See <table><tr><th>Time (ms)</th></tr><tr><td>`TimeSpan.FromSeconds(2)`</td></tr></table>

| Frame budget (ms) | Timeout (s) |
| ---: | ---: |
| 4 | 30 |
""",
    )
    check_feature_docs(tmp_path, TABLE)
