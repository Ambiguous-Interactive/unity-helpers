"""Keep internal Unity JSON interop behind a frozen production baseline."""

from __future__ import annotations

import argparse
import re
import sys
import unicodedata
from pathlib import Path

from cli_encoding import configure_output

ROOT = Path(__file__).resolve().parents[1]
SCAN_ROOTS = ("Runtime", "Editor")
SKIPPED = {"bin", "obj", ".git", "node_modules"}
LABEL = "[lint-jsonutility]"

USE = re.compile(r"\b(?:Editor)?JsonUtility\b")
USE_CALL = re.compile(r"\b(?:Editor)?JsonUtility\s*\.")
QUALIFIER = r"(?:global\s*::\s*)?(?:[^\W\d]\w*\s*\.\s*)*"
STATIC_USING = re.compile(r"\busing\s+static\s+" + QUALIFIER + r"(?:Editor)?JsonUtility\s*;")
ALIAS = re.compile(r"\busing\s+[^\W\d]\w*\s*=\s*" + QUALIFIER + r"(?:Editor)?JsonUtility\s*;")
RAW_INTERPOLATION = "\0raw-interpolation\0"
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
    decoded = IDENTIFIER_ESCAPE.sub(lambda match: chr(int(match[1] or match[2], 16)), code)
    return "".join(character for character in decoded if unicodedata.category(character) != "Cf")


def strip_verbatim_identifiers(code: str) -> str:
    return code.replace("@", "")


def skip_plain_literal(source: str, index: int) -> int:
    quote = source[index]
    verbatim = quote == '"' and index > 0 and source[index - 1] == "@"
    if quote == '"' and not verbatim and source.startswith('"""', index):
        width = 0
        while index + width < len(source) and source[index + width] == '"':
            width += 1
        end = source.find('"' * width, index + width)
        return len(source) if end < 0 else end + width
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


def _starts_raw_interpolation(source: str, index: int) -> bool:
    if source[index] != "$":
        return False
    end = index
    while end < len(source) and source[end] == "$":
        end += 1
    return source.startswith('"""', end)


def parse_interpolated_body(source: str, index: int, verbatim: bool, holes: list[str]) -> int:
    while index < len(source):
        character = source[index]
        if character == "}" and not source.startswith("}}", index):
            index += 1
            continue
        if character == "{":
            if source.startswith("{{", index):
                index += 2
                continue
            index = parse_hole(source, index + 1, holes)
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


def find_hole_close(source: str, index: int) -> int:
    end = source.find("}", index)
    return len(source) if end < 0 else end + 1


def parse_hole(source: str, index: int, holes: list[str]) -> int:
    depth = 1
    hole_start = index
    ternary = 0
    parentheses = 0
    brackets = 0
    while index < len(source):
        if source.startswith("//", index):
            newline = source.find("\n", index)
            index = len(source) if newline < 0 else newline + 1
            continue
        if source.startswith("/*", index):
            end = source.find("*/", index + 2)
            index = len(source) if end < 0 else end + 2
            continue
        if _starts_raw_interpolation(source, index):
            holes.append(RAW_INTERPOLATION)
            return len(source)
        character = source[index]
        if character in "\"'":
            index = skip_plain_literal(source, index)
            continue
        if source.startswith('$@"', index) or source.startswith('@$"', index):
            index = parse_interpolated_body(source, index + 3, True, holes)
            continue
        if character == "$" and source.startswith('$"', index):
            index = parse_interpolated_body(source, index + 2, False, holes)
            continue
        if character == "?" and not source.startswith(("?.", "??", "?["), index):
            ternary += 1
            index += 1
            continue
        if character == "(":
            parentheses += 1
            index += 1
            continue
        if character == ")":
            parentheses = max(0, parentheses - 1)
            index += 1
            continue
        if character == "[":
            brackets += 1
            index += 1
            continue
        if character == "]":
            brackets = max(0, brackets - 1)
            index += 1
            continue
        if character == ":":
            if source.startswith("::", index):
                index += 2
                continue
            if ternary > 0:
                ternary -= 1
                index += 1
                continue
            if parentheses > 0 or brackets > 0:
                index += 1
                continue
            holes.append(source[hole_start:index])
            return find_hole_close(source, index + 1)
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


def mask_hole(hole: str) -> str:
    masked = list(hole)
    index = 0
    while index < len(hole):
        if hole.startswith("//", index):
            end = hole.find("\n", index)
            end = len(hole) if end < 0 else end
            for position in range(index, end):
                masked[position] = " "
            index = end
            continue
        if hole.startswith("/*", index):
            end = hole.find("*/", index + 2)
            end = len(hole) if end < 0 else end + 2
            for position in range(index, end):
                masked[position] = " "
            index = end
            continue
        if hole[index] in "\"'":
            end = skip_plain_literal(hole, index)
            for position in range(index, end):
                masked[position] = " "
            index = end
            continue
        index += 1
    return "".join(masked)


def scan_source(source: str) -> tuple[str, list[str]]:
    masked = list(source)
    holes: list[str] = []
    index = 0
    length = len(source)
    while index < length:
        if source.startswith("//", index):
            end = source.find("\n", index)
            end = length if end < 0 else end
        elif source.startswith("/*", index):
            end = source.find("*/", index + 2)
            end = length if end < 0 else end + 2
        elif _starts_raw_interpolation(source, index):
            holes.append(RAW_INTERPOLATION)
            end = length
        elif source.startswith('$@"', index) or source.startswith('@$"', index):
            end = parse_interpolated_body(source, index + 3, True, holes)
        elif source.startswith('$"', index):
            end = parse_interpolated_body(source, index + 2, False, holes)
        elif source[index] in "\"'":
            end = skip_plain_literal(source, index)
        else:
            index += 1
            continue
        for position in range(index, end):
            if masked[position] != "\n":
                masked[position] = " "
        index = end
    return "".join(masked), holes


def analyze_source(relative: str, source: str) -> list[str]:
    masked, holes = scan_source(source)
    code = strip_verbatim_identifiers(decode_identifiers(masked))
    reasons: list[str] = []
    if STATIC_USING.search(code):
        reasons.append("static using of JsonUtility hides the call site")
    if ALIAS.search(code):
        reasons.append("alias of JsonUtility hides the call site")
    count = len(USE.findall(ALIAS.sub(" ", STATIC_USING.sub(" ", code))))
    for hole in holes:
        if hole == RAW_INTERPOLATION:
            reasons.append("raw interpolated string may hide a JsonUtility call")
            break
        expression = strip_verbatim_identifiers(decode_identifiers(mask_hole(hole)))
        if USE_CALL.search(expression):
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
            if any(part in SKIPPED for part in path.relative_to(root).parts):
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
    print(f"{LABEL} {len(source_files(root))} production source file(s) match the frozen baseline.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
