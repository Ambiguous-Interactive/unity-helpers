"""Exercise the documentation command against the output shape used by Unity."""

from __future__ import annotations

import os
import subprocess
import sys
from pathlib import Path

import pytest

COMMAND = Path(__file__).resolve().parents[1] / "benchmark_doc_tables.py"
RESULT = "perf-results/results-6000.6.0f1-playmode.xml"
GUIDE = "docs/features/relational-components/relational-components.md"
CASE = "WallstopStudios.UnityHelpers.Tests.Runtime.Performance.RelationalComponentBenchmarkTests.Benchmark"
START = "<!-- BENCHMARK_TABLE_START: relational-assignment-throughput -->"
END = "<!-- BENCHMARK_TABLE_END: relational-assignment-throughput -->"
ROWS = [
    f"{relation} - {shape}"
    for relation in ("Parent", "Child", "Sibling")
    for shape in ("Single", "Array", "List", "HashSet")
]


def report() -> str:
    rows = "\n".join(
        f'    <tr><td align="left">{label}</td><td align="right">1,250</td>'
        '<td align="right">5,000</td><td align="right">0.25x</td>'
        '<td align="right">10,000</td></tr>'
        for label in reversed(ROWS)
    )
    return f"""<test-run start-time="2026-12-16 10:55:31Z" end-time="2026-12-16 12:06:25Z" total="2" passed="1" failed="0" skipped="1" result="Skipped:Ignored">
<test-suite result="Skipped">
<properties><property name="platform" value="PlayMode"/></properties>
<test-case fullname="Other" result="Skipped" />
<test-case fullname="{CASE}" result="Passed" start-time="2026-12-16 11:53:09Z" end-time="2026-12-16 11:53:35Z">
<output><![CDATA[[uh-test-stream] TEST-STARTED {CASE}
### Relational Component Assignment Benchmarks
| Scenario | Relational Ops/s | Manual Ops/s | Rel/Manual | Iterations |
| --- | ---: | ---: | ---: | ---: |
{rows}
[uh-test-stream] Passed {CASE} (25.611s)
]]></output></test-case></test-suite></test-run>"""


@pytest.fixture
def guide(tmp_path: Path) -> Path:
    path = tmp_path / GUIDE
    path.parent.mkdir(parents=True)
    path.write_bytes(f"# Compare\n\n{START}\n\nold\n\n{END}\n".encode())
    (tmp_path / RESULT).parent.mkdir()
    return path


def run(root: Path, *arguments: str, error: str = "") -> None:
    result = subprocess.run(
        [sys.executable, str(COMMAND), *arguments],
        cwd=root,
        capture_output=True,
        text=True,
        check=False,
    )
    assert result.returncode == (1 if error else 0), result.stderr
    assert error in result.stderr
    assert "Traceback" not in result.stderr


def test_real_command_regenerates_in_scenario_order_and_then_leaves_bytes_alone(
    tmp_path: Path, guide: Path
) -> None:
    results = tmp_path / RESULT
    results.write_text(report(), encoding="utf-8")
    run(tmp_path, error="stale")
    run(tmp_path, "--write")
    first = guide.read_bytes()
    table = first.decode()
    assert "2026-12-16" in table
    assert "6000.6.0f1" in table
    assert table.count("1,250") == table.count("5,000") == table.count("0.25x") == 12
    assert "10,000" not in table
    assert [line.split("|")[1].strip() for line in table.splitlines() if "0.25x" in line] == ROWS
    os.utime(guide, (100, 100))
    original = guide.stat().st_mtime_ns
    run(tmp_path)
    run(tmp_path, "--write")
    assert guide.read_bytes() == first
    assert original == guide.stat().st_mtime_ns
    results.write_text(
        report().replace("1,250", "1,500").replace("0.25x", "0.30x"), encoding="utf-8"
    )
    run(tmp_path, error="stale")
    run(tmp_path, "--write")
    assert guide.read_bytes().count(b"1,500") == 12


@pytest.mark.parametrize(
    ("data", "reason"),
    [
        (None, "expected one"),
        ('<?xml version="1.0" encoding="invalid-codec"?>' + report(), "encoding"),
        (report().replace("2026-12-16 11:53:09", "2031-01-18 11:53:09"), "time"),
        (report().replace("11:53:35", "11:50:35"), "time"),
        (report().replace("</tr>", "<td>400</tr>"), "scenario"),
        (
            report().replace(
                next(line for line in report().splitlines() if "Sibling - HashSet" in line),
                "| Sibling - HashSet | 1,250 | 5,000 | 0.25x | 10,000 | 400",
            ),
            "scenario",
        ),
        (report().replace('result="Skipped:Ignored"', 'result="Failed:Error"'), "failed"),
        (report().replace("<test-suite ", '<test-suite failed="10" '), "failed"),
        (report().replace("<test-run ", '<test-run testcasecount="19" '), "testcasecount"),
        (report().replace("<test-run ", '<test-run inconclusive="1" '), "inconclusive"),
        (report().replace("</test-case>", "<failure/></test-case>"), "failed"),
        (report().replace('value="PlayMode"', 'value="EditMode"'), "PlayMode"),
        (report().replace("</tr>", "<td>300</td></tr>"), "scenario"),
        (report().replace("Parent - List", "Parent - List\n"), "scenario"),
        (report().replace("    <tr>", "\n    <tr>", 1), "scenario"),
        (
            report().replace(
                "[uh-test-stream] Passed",
                "\n| Parent - List | 100 | 200 | 0.50x | 50 |\n[uh-test-stream] Passed",
            ),
            "scenario",
        ),
        ("<test-run>", "no element found"),
        ("<!DOCTYPE test-run>" + report(), "document type"),
        (report().replace(CASE, "Other.Benchmark"), "Benchmark"),
        (report().replace('fullname="Other"', f'fullname="{CASE}"'), "Benchmark"),
        (report().replace('result="Passed"', 'result="Skipped"'), "passed"),
        (report().replace('failed="0"', 'failed="1"'), "failed"),
        (report().replace('result="Skipped"', 'result="Failed"'), "failed"),
        (report().replace('total="2"', 'total="1"'), "total"),
        (report().replace("2026-12-16", "2026-13-17"), "time"),
        (report().replace("Parent - List", "Parent - Array"), "scenario"),
        (report().replace("Parent - Single", "Unknown"), "scenario"),
        (report().replace("Manual Ops/s", "Manual (ms)"), "metric"),
        (report().replace("1,250", "1,25"), "cell"),
        (report().replace("1,250", "1,250ms"), "cell"),
        (report().replace("5,000", "0"), "cell"),
        (report().replace("0.25x", "0.72x"), "ratio"),
        (report().replace("1,250", "n/a"), "cell"),
        (report().replace("1,250", "1,250 | 0"), "cell"),
    ],
)
def test_bad_evidence_fails_without_modifying_docs(
    tmp_path: Path, guide: Path, data: str | None, reason: str
) -> None:
    if data is not None:
        (tmp_path / RESULT).write_text(data, encoding="utf-8")
    before = guide.read_bytes()
    run(tmp_path, "--write", error=reason)
    assert before == guide.read_bytes()


def test_ambiguous_evidence_is_not_chosen_by_mtime(tmp_path: Path, guide: Path) -> None:
    (tmp_path / RESULT).write_text(report(), encoding="utf-8")
    (tmp_path / "perf-results/results-6000.5.2f1-playmode.xml").write_text(
        report(), encoding="utf-8"
    )
    run(tmp_path, "--write", error="expected one")
    assert b"old" in guide.read_bytes()
