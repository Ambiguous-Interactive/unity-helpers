"""Keep internal Unity JSON interop behind a frozen production baseline."""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

from cli_encoding import configure_output
from lint_production_test_hooks import tokenize

ROOT = Path(__file__).resolve().parents[1]
SCAN_ROOTS = ("Runtime", "Editor")
SKIPPED = {"bin", "obj", ".git", "node_modules"}
LABEL = "[lint-jsonutility]"

USE = re.compile(r"\b(?:Editor)?JsonUtility\b")
QUALIFIER = r"(?:global::)?[A-Za-z_][A-Za-z0-9_.]*\."
STATIC_USING = re.compile(
    r"\b(?:global\s+)?using\s+static\s+(?:"
    + QUALIFIER
    + r")?(?:Editor)?JsonUtility\s*;"
)
ALIAS = re.compile(
    r"\b(?:global\s+)?using\s+[A-Za-z_][A-Za-z0-9_]*\s*=\s*(?:"
    + QUALIFIER
    + r")?(?:Editor)?JsonUtility\s*;"
)
IDENTIFIER_ESCAPE = re.compile(r"\\(?:u([0-9a-fA-F]{4})|U([0-9a-fA-F]{8}))")

BASELINE = {
    "Runtime/Core/Random/UnityRandom.cs": 4,
    "Editor/Sprites/SpriteSheetAnimationCreator.cs": 2,
    "Editor/Tools/OdinMigration/OdinMigrationApplyRecord.cs": 2,
    "Editor/Utils/ScriptableObjectSingletonCreator.cs": 2,
    "Editor/Validation/Continuous/ValidationWorkspaceSettings.API.cs": 3,
    "Editor/Validation/Continuous/ValidationProjectRule.cs": 1,
    "Editor/CustomDrawers/SerializableSetPropertyDrawer.cs": 2,
    "Editor/CustomDrawers/SerializableDictionaryPropertyDrawer.cs": 2,
}


def decode_identifiers(code: str) -> str:
    return IDENTIFIER_ESCAPE.sub(lambda match: chr(int(match[1] or match[2], 16)), code)


def strip_verbatim_identifiers(code: str) -> str:
    return code.replace("@", "")


def skip_plain_literal(source: str, index: int) -> int:
    quote = source[index]
    verbatim = quote == '"' and index > 0 and source[index - 1] == "@"
    index += 1
    while index < len(source):
        character = source[index]
        if character == quote:
            if verbatim and source[index + 1 : index + 2] == quote:
                index += 2
                continue
            return index + 1
        if not verbatim and character == "\\":
            index += 2
            continue
        index += 1
    return index


def parse_interpolated_body(
    source: str, index: int, verbatim: bool, holes: list[str]
) -> int:
    while index < len(source):
        character = source[index]
        if character == "}":
            if source.startswith("}}", index):
                index += 2
                continue
            index += 1
            continue
        if character == "{":
            if source.startswith("{{", index):
                index += 2
                continue
            hole_start = index + 1
            index = parse_hole(source, hole_start, holes)
            continue
        if character == '"':
            if verbatim and source[index + 1 : index + 2] == '"':
                index += 2
                continue
            return index + 1
        if not verbatim and character == "\\":
            index += 2
            continue
        index += 1
    return index


def parse_hole(source: str, index: int, holes: list[str]) -> int:
    depth = 1
    hole_start = index
    while index < len(source):
        if source.startswith("//", index):
            newline = source.find("\n", index)
            index = len(source) if newline < 0 else newline + 1
            continue
        if source.startswith("/*", index):
            end = source.find("*/", index + 2)
            index = len(source) if end < 0 else end + 2
            continue
        character = source[index]
        if character in "\"'":
            index = skip_plain_literal(source, index)
            continue
        if character == "$" and source.startswith('$"', index):
            index = parse_interpolated_body(source, index + 2, False, holes)
            continue
        if character == "{":
            depth += 1
            index += 1
            continue
        if character == "}":
            depth -= 1
            index += 1
            if depth == 0:
                holes.append(source[hole_start : index - 1])
                return index
            continue
        index += 1
    return index


def interpolated_string_holes(source: str) -> list[str]:
    holes: list[str] = []
    index = 0
    while index < len(source):
        if source.startswith("//", index):
            newline = source.find("\n", index)
            index = len(source) if newline < 0 else newline + 1
            continue
        if source.startswith("/*", index):
            end = source.find("*/", index + 2)
            index = len(source) if end < 0 else end + 2
            continue
        character = source[index]
        if character in "\"'":
            index = skip_plain_literal(source, index)
            continue
        if source.startswith('$@"', index) or source.startswith('@$"', index):
            index = parse_interpolated_body(source, index + 3, True, holes)
            continue
        if source.startswith('$"', index):
            index = parse_interpolated_body(source, index + 2, False, holes)
            continue
        index += 1
    return holes


def analyze_source(relative: str, source: str) -> list[str]:
    tokens = tokenize(source)
    code = strip_verbatim_identifiers(decode_identifiers(tokens.code))
    reasons: list[str] = []
    if STATIC_USING.search(code):
        reasons.append("static using of JsonUtility hides the call site")
    if ALIAS.search(code):
        reasons.append("alias of JsonUtility hides the call site")
    count = len(USE.findall(ALIAS.sub(" ", STATIC_USING.sub(" ", code))))
    for hole in interpolated_string_holes(source):
        if USE.search(strip_verbatim_identifiers(decode_identifiers(hole))):
            reasons.append("interpolated string may hide a JsonUtility call")
            break
    allowed = BASELINE.get(relative, 0)
    if allowed != count:
        reasons.append(f"{count} use(s), frozen baseline {allowed}")
    return reasons


def source_files(root: Path) -> list[Path]:
    paths: list[Path] = []
    for scan_root in SCAN_ROOTS:
        base = root / scan_root
        if not base.is_dir():
            continue
        for path in sorted(base.rglob("*.cs")):
            if any(part in SKIPPED for part in path.parts):
                continue
            paths.append(path)
    return paths


def scan(root: Path) -> list[tuple[str, list[str]]]:
    violations = [
        (relative, ["frozen baseline file is missing"])
        for relative in BASELINE
        if not (root / relative).is_file()
    ]
    for path in source_files(root):
        relative = path.relative_to(root).as_posix()
        reasons = analyze_source(relative, path.read_text(encoding="utf-8"))
        if reasons:
            violations.append((relative, reasons))
    return violations


def main(argv: list[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--verbose", action="store_true")
    arguments = parser.parse_args(argv)
    root = arguments.root.resolve()
    violations = scan(root)
    if arguments.verbose:
        for path in source_files(root):
            relative = path.relative_to(root).as_posix()
            print(f"{relative}: {BASELINE.get(relative, 0)} frozen use(s)")
    if violations:
        for relative, reasons in violations:
            for reason in reasons:
                print(f"::error file={relative}::{LABEL} {reason}", file=sys.stderr)
        print(
            f"{LABEL} {len(violations)} file(s) exceed the frozen JsonUtility baseline. "
            "Move the call through the package serializer or justify a baseline update.",
            file=sys.stderr,
        )
        return 1
    print(
        f"{LABEL} {len(source_files(root))} production source file(s) match the frozen baseline."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
