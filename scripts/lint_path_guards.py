"""Reject IsNullOrEmpty guards on filesystem paths in production C# (#867)."""

from __future__ import annotations

import argparse
import re
import sys
from dataclasses import dataclass
from pathlib import Path

from cli_encoding import configure_output
from csharp_sources import mask_noise, source_files

ROOT = Path(__file__).resolve().parents[1]
SOURCE_ROOTS = ("Runtime", "Editor")
LABEL = "[lint-path-guards]"

GUARD = re.compile(
    r"(?:\b(?:global\s*::\s*)?(?:System\s*\.\s*)?(?:string|String)\s*\.\s*|(?<![\w.@]))"
    r"IsNullOrEmpty\s*\("
)
MEMBER_CHAIN = re.compile(r"@?[^\W\d]\w*(?:\s*\??\.\s*@?[^\W\d]\w*)*")
PATH_SUFFIXES = ("Path", "Folder", "Directory", "Dir", "FileName", "Filename", "File")
WHOLE_NAMES = frozenset(suffix.lower() for suffix in PATH_SUFFIXES)
CAMEL_SUFFIX = re.compile(r"[a-z0-9_](?:" + "|".join(PATH_SUFFIXES) + r")$")

ALLOWLIST: dict[tuple[str, str], str] = {}


@dataclass(frozen=True)
class Violation:
    path: str
    line: int
    argument: str


def final_name(argument: str) -> str | None:
    expression = argument.strip()
    if not MEMBER_CHAIN.fullmatch(expression):
        return None
    return re.split(r"\s*\??\.\s*", expression)[-1].lstrip("@")


def is_path_name(name: str) -> bool:
    bare = name.lstrip("_")
    return bare.lower() in WHOLE_NAMES or CAMEL_SUFFIX.search(bare) is not None


def argument_end(code: str, start: int) -> int | None:
    depth = 1
    for index in range(start, len(code)):
        if code[index] == "(":
            depth += 1
        elif code[index] == ")":
            depth -= 1
            if depth == 0:
                return index
    return None


def analyze_source(relative: str, source: str) -> list[Violation]:
    if "IsNullOrEmpty" not in source:
        return []
    code = mask_noise(source)
    violations: list[Violation] = []
    for guard in GUARD.finditer(code):
        end = argument_end(code, guard.end())
        if end is None:
            continue
        argument = " ".join(code[guard.end() : end].split())
        name = final_name(argument)
        if name is None or not is_path_name(name):
            continue
        line = code.count("\n", 0, guard.start()) + 1
        violations.append(Violation(relative, line, argument))
    return violations


def scan(root: Path) -> tuple[list[Violation], list[tuple[str, str]], int]:
    files = source_files(root, SOURCE_ROOTS)
    found: list[Violation] = []
    allowed: set[tuple[str, str]] = set()
    for path in files:
        relative = path.relative_to(root).as_posix()
        for violation in analyze_source(relative, path.read_text(encoding="utf-8")):
            key = (violation.path, violation.argument)
            if key in ALLOWLIST:
                allowed.add(key)
                continue
            found.append(violation)
    stale = sorted(key for key in ALLOWLIST if key not in allowed)
    return found, stale, len(files)


def main(argv: list[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--verbose", action="store_true")
    arguments = parser.parse_args(argv)
    root = arguments.root.resolve()
    try:
        violations, stale, file_count = scan(root)
    except ValueError as error:
        print(f"{LABEL} {error}", file=sys.stderr)
        return 1
    for violation in violations:
        print(
            f"::error file={violation.path},line={violation.line}::{LABEL} "
            f"string.IsNullOrEmpty({violation.argument}) guards a path; use "
            "string.IsNullOrWhiteSpace, or add an ALLOWLIST entry in "
            "scripts/lint_path_guards.py with the reason whitespace is valid here.",
            file=sys.stderr,
        )
    for path, argument in stale:
        print(
            f"::error file={path}::{LABEL} allowlist entry for IsNullOrEmpty({argument}) "
            "matches nothing; remove it.",
            file=sys.stderr,
        )
    if violations or stale:
        print(
            f"{LABEL} {len(violations)} path guard(s) and {len(stale)} stale allowlist "
            "entr(ies) failed.",
            file=sys.stderr,
        )
        return 1
    if arguments.verbose:
        print(f"{LABEL} {len(ALLOWLIST)} allowlisted guard(s).")
    print(f"{LABEL} {file_count} production source file(s) use whitespace-aware path guards.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
