"""Partition coordinator pytest collections across hosted lint shards."""

from __future__ import annotations

import re

import pytest

SHARD_PATTERN = re.compile(r"([0-9]+)/([0-9]+)")


def parse_coordinator_shard(value: str) -> tuple[int, int]:
    match = SHARD_PATTERN.fullmatch(value)
    if match is None:
        raise pytest.UsageError(
            f"--coordinator-shard expects INDEX/TOTAL with 0 <= INDEX < TOTAL; got {value!r}"
        )
    index, total = int(match[1]), int(match[2])
    if total < 1 or index >= total:
        raise pytest.UsageError(
            f"--coordinator-shard expects INDEX/TOTAL with 0 <= INDEX < TOTAL; got {value!r}"
        )
    return index, total


def pytest_addoption(parser: pytest.Parser) -> None:
    parser.addoption(
        "--coordinator-shard",
        action="store",
        default=None,
        metavar="INDEX/TOTAL",
        help="Run collected tests whose sorted position modulo TOTAL equals INDEX.",
    )


def pytest_collection_modifyitems(config: pytest.Config, items: list[pytest.Item]) -> None:
    raw_shard = config.getoption("--coordinator-shard")
    if raw_shard is None:
        return
    if not isinstance(raw_shard, str):
        raise pytest.UsageError("--coordinator-shard expects INDEX/TOTAL")
    index, total = parse_coordinator_shard(raw_shard)
    ordered = sorted(items, key=lambda item: item.nodeid)
    items[:] = [item for position, item in enumerate(ordered) if position % total == index]
