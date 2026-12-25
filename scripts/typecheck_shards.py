"""Run one independent type-check shard from a stable command registry.

`npm run typecheck:unity` remains the local aggregate. CI splits its commands,
plus the standalone Unity-free test suites that used to follow it, across
independent GitHub-hosted jobs. Every command stays in the registry below, runs
sequentially inside its shard, and fails the shard when it fails.
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
import time
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import cast

ROOT = Path(__file__).resolve().parents[1]


@dataclass(frozen=True)
class Shard:
    name: str
    commands: tuple[str, ...]


# Stable names are matrix values and NuGet cache keys, so keep them unchanged.
# Commands follow their relative order in `npm run typecheck:unity`; the final
# shard also owns the standalone test commands that ran beside the aggregate.
SHARDS: tuple[Shard, ...] = (
    Shard(
        "runtime",
        (
            "typecheck:unity:legacy",
            "typecheck:unity:odin",
            "typecheck:unity:singlethreaded",
            "typecheck:unity:proto-only",
            "typecheck:unity:default",
            "typecheck:unity:odin-bases-disabled",
        ),
    ),
    Shard(
        "editor",
        (
            "typecheck:editor",
            "typecheck:random-quality",
            "lint:doc-samples:reuse-checks",
        ),
    ),
    Shard(
        "tests",
        ("typecheck:tests",),
    ),
    Shard(
        "integration-docs",
        (
            "typecheck:editor-tests",
            "typecheck:integrations",
            "test:enumeration",
            "test:stable-assets",
            "test:intmap",
            "test:frame-benchmark",
        ),
    ),
)

SHARDS_BY_NAME: dict[str, Shard] = {shard.name: shard for shard in SHARDS}

Execute = Callable[[Sequence[str], Path], int]


@dataclass(frozen=True)
class Arguments:
    shard: str | None
    listing: bool


def listing() -> list[str]:
    return [f"{shard.name}: {' '.join(shard.commands)}" for shard in SHARDS]


def parse_arguments(argv: Sequence[str]) -> Arguments:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--shard",
        choices=tuple(SHARDS_BY_NAME),
        metavar="NAME",
        help="run every command registered for one shard, in order",
    )
    parser.add_argument(
        "--list",
        action="store_true",
        dest="listing",
        help="print the stable shard registry instead of running anything",
    )
    parsed = parser.parse_args(list(argv))
    shard = cast("str | None", parsed.shard)
    listing_requested = cast("bool", parsed.listing)
    if listing_requested == (shard is not None):
        parser.error("Use exactly one of --list or --shard <name>.")
    return Arguments(shard, listing_requested)


def npm_command() -> list[str]:
    node = os.environ.get("UH_NODE_EXECUTABLE") or shutil.which("node")
    if node is None:
        raise FileNotFoundError("Node is not installed.")
    inherited = os.environ.get("npm_execpath")  # noqa: SIM112 - npm owns this lowercase variable.
    if inherited and Path(inherited).is_file():
        return [node, inherited]
    npm = shutil.which("npm")
    if npm is None:
        raise FileNotFoundError("npm is not installed.")
    executable = Path(npm).resolve()
    if os.name != "nt":
        return [node, str(executable)]
    cli = executable.parent / "node_modules/npm/bin/npm-cli.js"
    if not cli.is_file():
        raise FileNotFoundError(f"npm CLI does not exist at {cli}.")
    return [node, str(cli)]


def run_command(command: Sequence[str], root: Path = ROOT) -> int:
    print(f"[typecheck-shards] $ {' '.join(command)}", flush=True)
    try:
        result = subprocess.run(  # noqa: S603 - fixed npm executable and shell-free arguments.
            list(command), cwd=root, check=False
        )
    except OSError as error:
        print(f"[typecheck-shards] {error}", file=sys.stderr)
        return 1
    return result.returncode if result.returncode >= 0 else 1


def run_shard(
    shard: Shard,
    npm: Sequence[str],
    execute: Execute = run_command,
    root: Path = ROOT,
) -> int:
    started = time.monotonic()
    for script in shard.commands:
        command_started = time.monotonic()
        status = execute([*npm, "run", script], root)
        if status != 0:
            print(
                f"[typecheck-shards] {shard.name}/{script} failed with exit {status}.",
                file=sys.stderr,
            )
            return status
        print(
            f"[typecheck-shards] {shard.name}/{script} passed in "
            f"{time.monotonic() - command_started:.1f}s",
            flush=True,
        )
    print(
        f"[typecheck-shards] {shard.name} passed in {time.monotonic() - started:.1f}s",
        flush=True,
    )
    return 0


def main(argv: Sequence[str] | None = None) -> int:
    arguments = parse_arguments(sys.argv[1:] if argv is None else argv)
    if arguments.listing:
        for line in listing():
            print(line)
        return 0
    if arguments.shard is None:
        print("[typecheck-shards] No shard selected.", file=sys.stderr)
        return 2
    shard = SHARDS_BY_NAME[arguments.shard]
    try:
        npm = npm_command()
    except (OSError, ValueError) as error:
        print(f"[typecheck-shards] {error}", file=sys.stderr)
        return 1
    return run_shard(shard, npm, run_command)


if __name__ == "__main__":
    sys.exit(main())
