"""Check the user guide against the sole published PlayMode result or refresh it."""

from __future__ import annotations

import argparse
import re
import shutil
import subprocess
import sys
from pathlib import Path
from xml.etree.ElementTree import ParseError

from benchmark_doc_lint import check_feature_docs
from cli_encoding import configure_output
from csharp_sources import is_link

sys.path.insert(0, str(Path(__file__).resolve().parent / "unity"))
from nunit_results import passed_playmode_output

CASE = "WallstopStudios.UnityHelpers.Tests.Runtime.Performance.RelationalComponentBenchmarkTests.Benchmark"
RENDERER = Path(__file__).parent / "unity" / "lib" / "assignment-table.js"


def render(root: Path) -> str:
    directory = root / "perf-results"
    paths = sorted(directory.glob("results-*.xml"))
    if len(paths) != 1 or is_link(directory) or is_link(paths[0]) or not paths[0].is_file():
        raise ValueError("perf-results: expected one regular NUnit result file")
    path = paths[0]
    version = re.fullmatch(r"results-([0-9]+\.[0-9]+\.[0-9]+f[0-9]+)-playmode\.xml", path.name)
    if not version:
        raise ValueError("Expected a versioned Unity PlayMode result")
    output, started = passed_playmode_output(path, CASE)
    node = shutil.which("node")
    if not node:
        raise ValueError("Node.js is required to render the benchmark table")
    result = subprocess.run(  # noqa: S603 - fixed renderer, case text arrives on stdin.
        [str(Path(node).resolve()), str(RENDERER)],
        input=output,
        capture_output=True,
        encoding="utf-8",
        check=False,
    )
    if result.returncode:
        raise ValueError(result.stderr.strip())
    return (
        f"Measured on {started.date()} UTC in Unity {version[1]} PlayMode on Windows (ELI-MACHINE).\n\n"
        + result.stdout.rstrip("\n")
    )


def main() -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--write", action="store_true", help="Update the generated table")
    options = parser.parse_args()
    root = Path.cwd()
    try:
        check_feature_docs(root, render(root), write=options.write)
    except (OSError, ValueError, LookupError, ParseError) as error:
        print(f"Benchmark documentation: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
