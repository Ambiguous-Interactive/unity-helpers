"""Reject System.Linq imports in production C# (#847).

The gate scans Runtime/ and Editor/ only, so Tests/, Samples~ and generated projects are out of
scope by construction, and Runtime/TestSupport is skipped because its assembly only compiles under
UNITY_INCLUDE_TESTS. Comments and string literals are masked with the shared C# tokenizer before
matching, so a commented-out directive cannot pass or fail the check. Verbatim identifiers and
Unicode escapes are normalized first, because `System.@Linq` and `System.\u004cinq` are the same
directive to the compiler.

`System.Linq.Expressions` is part of the same namespace family and is reported too: it is a
deliberate import that deserves a reviewed exception rather than a silent pass. There is no
--update-allowlist flag. Each exception carries the exact occurrence count and the namespace it
allows, so a reviewed `System.Linq.Expressions` import cannot be swapped for bare `System.Linq` or
paired with a second escaped directive without reddening the gate.

This gate keeps one file-wide alias map, so an alias shadowed in a nested namespace resolves
against the last declaration in the file and can hide a `System.Linq` import. The `WUH032`
analyzer (`SystemLinqImportAnalyzer`) is the full-resolution path: it resolves each directive
against the aliases visible in its lexical scope with a semantic model, identifier tokens
included. This gate stays as the fast pre-check and the CI fallback.
"""

from __future__ import annotations

import argparse
import re
import sys
import unicodedata
from dataclasses import dataclass
from pathlib import Path

from cli_encoding import configure_output
from csharp_sources import mask_noise, source_files

ROOT = Path(__file__).resolve().parents[1]
SOURCE_ROOTS = ("Runtime", "Editor")
LABEL = "[lint-linq]"

DIRECTIVE = re.compile(
    r"(?:\bglobal\s+)?\busing\s+(?:static\s+)?(?:[^\W\d]\w*\s*=\s*)?"
    r"(?:global\s*::\s*)?(System\s*\.\s*Linq(?:\s*\.\s*[^\W\d]\w*)*)"
)

ALIAS = re.compile(r"\busing\s+(?P<alias>[^\W\d]\w*)\s*=\s*(?P<target>[^;]+?)\s*;")

ALIAS_DIRECTIVE = re.compile(
    r"\busing\s+(?:static\s+)?(?P<alias>[^\W\d]\w*)\s*::\s*"
    r"(?P<tail>[^\W\d]\w*(?:\s*\.\s*[^\W\d]\w*)*)\s*;"
)

DOTTED_DIRECTIVE = re.compile(
    r"\busing\s+(?:static\s+)?(?P<head>[^\W\d]\w*)\s*\.\s*"
    r"(?P<tail>[^\W\d]\w*(?:\s*\.\s*[^\W\d]\w*)*)\s*;"
)

LINE_TERMINATORS = str.maketrans({"\u0085": "\n", "\u2028": "\n", "\u2029": "\n"})

ESCAPE = re.compile(r"\\(?:u([0-9A-Fa-f]{4})|U([0-9A-Fa-f]{8}))")

VERBATIM_MARKER = re.compile(r"@(?=[A-Za-z_])")

TEST_SUPPORT_PREFIX = "Runtime/TestSupport/"


def is_identifier_part(character: str) -> bool:
    """Report whether the character continues a C# identifier."""
    if character.isalnum() or character == "_":
        return True
    return unicodedata.category(character) in {"Mn", "Mc", "Pc", "Cf"}


def normalize_directives(code: str) -> str:
    """Decode escapes and remove characters C# ignores, so the patterns see the real directive."""

    def decode(match: re.Match[str]) -> str:
        digits = match.group(1) or match.group(2)
        try:
            decoded = chr(int(digits, 16))
        except (ValueError, OverflowError):
            return " "
        if decoded.isspace():
            return " "
        return "" if unicodedata.category(decoded) == "Cf" else decoded

    decoded = ESCAPE.sub(decode, code)
    decoded = "".join(character for character in decoded if unicodedata.category(character) != "Cf")
    return VERBATIM_MARKER.sub("", decoded)


@dataclass(frozen=True)
class Allowance:
    count: int
    reason: str
    namespace: str = "System.Linq"


ALLOWLIST: dict[str, Allowance] = {
    "Runtime/Core/Extension/IEnumerableExtensions.cs": Allowance(
        1,
        "AsList materializes a non-IList sequence with ToList; a manual copy has the same "
        "allocation and no behaviour difference.",
    ),
    "Runtime/Core/Extension/EnumExtensions.cs": Allowance(
        1,
        "ToDisplayNames and ToCachedNames are public lazy projections; Select preserves the "
        "documented deferred execution contract.",
    ),
    "Runtime/Core/Serialization/WallstopProto/WProtoSchemaText.cs": Allowance(
        1,
        "Ordinal OrderBy keeps rendered schema blocks deterministic and diagnostics ToArray "
        "snapshots the builder result.",
    ),
    "Runtime/Core/Helper/ReflectionHelpers.cs": Allowance(
        1,
        "System.Linq.Expressions supplies the compiled-accessor path; type discovery is cached "
        "and the import is not enumerable LINQ.",
        namespace="System.Linq.Expressions",
    ),
    "Editor/Sprites/SpriteSheetAnimationCreator.cs": Allowance(
        1,
        "Drag-drop Any and FirstOrDefault choose a texture and LastOrDefault reads the final "
        "curve key; editor-only and once per interaction.",
    ),
    "Editor/Sprites/AnimationCopierWindow.cs": Allowance(
        1,
        "ToList materializes the filtered list before the existing IList sort helper, which "
        "would otherwise mutate the source.",
    ),
    "Editor/Tools/WProtoSubtypeTagAssigner.cs": Allowance(
        1,
        "Any tests reflection attribute enumerables while numbering subtypes; editor-only and "
        "once per assembly reload.",
    ),
    "Editor/Tools/ProtoSchemaExporterWindow.cs": Allowance(
        1,
        "Where, Count and OrderBy drive the contract list UI; replacing them would duplicate "
        "filtering and selection logic across the window.",
    ),
    "Editor/Tools/ProtoSchemaExporter.cs": Allowance(
        1,
        "GroupBy, Select and Sum build the export plan and summary; the grouping and ordering "
        "are the export contract.",
    ),
    "Editor/Tools/UnityMethodAnalyzer/UnityMethodAnalyzerWindow.cs": Allowance(
        1,
        "ToArray drains the main-thread queue and Any validates source paths; both run per "
        "editor frame only while the window is open.",
    ),
    "Editor/Tools/UnityMethodAnalyzer/UnityMethodAnalyzerReportExportAPI.cs": Allowance(
        1,
        "Count, GroupBy and OrderBy shape the markdown and JSON report; report export runs on "
        "demand, not per analyzed method.",
    ),
}


@dataclass(frozen=True)
class Violation:
    path: str
    line: int
    namespace: str


def resolve_target(target: str, aliases: dict[str, str], seen: set[str]) -> str | None:
    parts = re.split(r"\s*::\s*", target, maxsplit=1)
    if len(parts) == 1:
        if target in aliases:
            return resolve_alias(target, aliases, seen)
        head, separator, tail = target.partition(".")
        if separator and head in aliases:
            base = resolve_alias(head, aliases, seen)
            return None if base is None else base + "." + tail
        return target
    qualifier, tail = parts
    if qualifier == "global":
        return tail
    base = resolve_alias(qualifier, aliases, seen)
    return None if base is None else base + "." + tail


def resolve_alias(name: str, aliases: dict[str, str], seen: set[str] | None = None) -> str | None:
    visited: set[str] = set() if seen is None else seen
    if name in visited:
        return None
    visited.add(name)
    target = aliases.get(name)
    if target is None:
        return name
    return resolve_target(target, aliases, visited)


def resolved_aliases(code: str) -> dict[str, str]:
    raw = {
        match.group("alias"): re.sub(r"\s+", "", match.group("target"))
        for match in ALIAS.finditer(code)
    }
    resolved: dict[str, str] = {}
    for name in raw:
        target = resolve_alias(name, raw)
        if target is not None:
            resolved[name] = target
    return resolved


def analyze_source(relative: str, source: str) -> list[Violation]:
    code = normalize_directives(mask_noise(source.translate(LINE_TERMINATORS)))
    aliases = resolved_aliases(code)
    violations: list[Violation] = []
    for directive in DIRECTIVE.finditer(code):
        end = directive.end(1)
        if end < len(code) and is_identifier_part(code[end]):
            continue
        line = code.count("\n", 0, directive.start()) + 1
        namespace = re.sub(r"\s+", "", directive.group(1))
        violations.append(Violation(relative, line, namespace))
    for directive in ALIAS_DIRECTIVE.finditer(code):
        resolved = aliases.get(directive.group("alias"))
        if resolved is None:
            continue
        namespace = resolved + "." + re.sub(r"\s+", "", directive.group("tail"))
        if namespace != "System.Linq" and not namespace.startswith("System.Linq."):
            continue
        line = code.count("\n", 0, directive.start()) + 1
        violations.append(Violation(relative, line, namespace))
    for directive in DOTTED_DIRECTIVE.finditer(code):
        resolved = aliases.get(directive.group("head"))
        if resolved is None:
            continue
        namespace = resolved + "." + re.sub(r"\s+", "", directive.group("tail"))
        if namespace != "System.Linq" and not namespace.startswith("System.Linq."):
            continue
        line = code.count("\n", 0, directive.start()) + 1
        violations.append(Violation(relative, line, namespace))
    return sorted(violations, key=lambda violation: violation.line)


def scan(
    root: Path, allowlist: dict[str, Allowance] | None = None
) -> tuple[list[tuple[Violation, str, int]], list[tuple[str, Allowance, list[str]]], int]:
    selected_allowlist = ALLOWLIST if allowlist is None else allowlist
    files = source_files(root, SOURCE_ROOTS)
    grouped: dict[str, list[Violation]] = {}
    for path in files:
        relative = path.relative_to(root).as_posix()
        if relative.startswith(TEST_SUPPORT_PREFIX):
            continue
        violations = analyze_source(relative, path.read_text(encoding="utf-8"))
        if violations:
            grouped[relative] = violations
    found: list[tuple[Violation, str, int]] = []
    for relative, violations in sorted(grouped.items()):
        allowance = selected_allowlist.get(relative)
        allowed = 0 if allowance is None else allowance.count
        expected_namespace = "System.Linq" if allowance is None else allowance.namespace
        expected = [expected_namespace] * allowed
        if sorted(violation.namespace for violation in violations) == expected:
            continue
        if len(violations) > allowed or (allowance is not None and len(violations) == allowed):
            found.extend((violation, expected_namespace, allowed) for violation in violations)
    stale = sorted(
        (
            relative,
            allowance,
            sorted(violation.namespace for violation in grouped.get(relative, [])),
        )
        for relative, allowance in selected_allowlist.items()
        if len(grouped.get(relative, [])) != allowance.count
    )
    return found, stale, len(files)


def main(argv: list[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--ignore-allowlist", action="store_true")
    parser.add_argument("--verbose", action="store_true")
    arguments = parser.parse_args(argv)
    root = arguments.root.resolve()
    allowlist = {} if arguments.ignore_allowlist else ALLOWLIST
    try:
        violations, stale, file_count = scan(root, allowlist)
    except ValueError as error:
        print(f"{LABEL} {error}", file=sys.stderr)
        return 1
    for violation, expected_namespace, allowed in violations:
        print(
            f"{violation.path}:{violation.line}: {LABEL} {violation.namespace} is banned in "
            f"production code ({allowed} {expected_namespace} import(s) allowlisted in this "
            "file); replace it with an explicit loop, or add an ALLOWLIST entry in "
            "scripts/lint_linq.py with the exact count, namespace and reason it stays.",
            file=sys.stderr,
        )
    for path, allowance, found_namespaces in stale:
        rendered = ", ".join(found_namespaces) if found_namespaces else "none"
        print(
            f"{path}: {LABEL} allowlist entry expects {allowance.count} "
            f"{allowance.namespace} import(s); found {len(found_namespaces)}: {rendered}. "
            "Correct or remove the entry.",
            file=sys.stderr,
        )
    if violations or stale:
        print(
            f"{LABEL} {len(violations)} unallowlisted System.Linq import(s) and {len(stale)} "
            "stale allowlist entr(ies) failed.",
            file=sys.stderr,
        )
        return 1
    if arguments.verbose:
        print(
            f"{LABEL} {sum(entry.count for entry in allowlist.values())} allowlisted import(s) "
            f"across {len(allowlist)} production file(s)."
        )
    print(
        f"{LABEL} {file_count} production source file(s) contain no unallowlisted System.Linq import."
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
