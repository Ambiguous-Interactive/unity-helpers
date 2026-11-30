"""Enforce one top-level named type per file, with a frozen legacy baseline (#865)."""

from __future__ import annotations

import argparse
import json
import subprocess
from collections import Counter
from pathlib import Path
from typing import TYPE_CHECKING, NamedTuple, cast

from cli_encoding import configure_output
from csharp_sources import mask_noise, source_files
from lint_unity_file_naming import files_to_check, read_source

if TYPE_CHECKING:
    from collections.abc import Iterable

ROOT = Path(__file__).resolve().parents[1]
SOURCE_ROOTS = ("Runtime", "Editor", "Tests", "Generator~", "Samples~")
EXCLUDED_PREFIXES = ("Runtime/Utils/SevenZip/",)
BASELINE_PATH = Path(__file__).with_name("one-type-per-file-baseline.json")
LABEL = "[lint-one-type-per-file]"
RULE = "UNH014"
KEYWORDS = ("class", "struct", "interface", "record", "enum", "delegate")
ACCESS = frozenset(("public", "private", "protected", "internal", "file"))
NOT_A_TYPE_NAME = frozenset(
    (
        "where",
        "new",
        "class",
        "struct",
        "interface",
        "enum",
        "unmanaged",
        "notnull",
        "default",
        "null",
        "this",
        "base",
        "void",
        "delegate",
    )
)


class Violation(NamedTuple):
    """One declaration that the one-type-per-file rule rejects."""

    line: int
    container: str
    name: str
    kind: str


class Declaration(NamedTuple):
    """A named type declaration and the source span it occupies."""

    start: int
    end: int
    name: str
    keyword: str
    explicit_private: bool | None


def _identifier_end(masked: str, index: int) -> tuple[int, str, bool]:
    cursor = index
    escaped = cursor < len(masked) and masked[cursor] == "@"
    if escaped:
        cursor += 1
    start = cursor
    while cursor < len(masked) and (masked[cursor].isalnum() or masked[cursor] == "_"):
        cursor += 1
    return cursor, masked[start:cursor], escaped


def _name_before(masked: str, paren: int) -> int | None:
    cursor = paren - 1
    while cursor >= 0 and masked[cursor].isspace():
        cursor -= 1
    if cursor >= 0 and masked[cursor] == ">":
        depth = 0
        while cursor >= 0:
            if masked[cursor] == ">":
                depth += 1
            elif masked[cursor] == "<":
                depth -= 1
                if depth == 0:
                    cursor -= 1
                    break
            cursor -= 1
        while cursor >= 0 and masked[cursor].isspace():
            cursor -= 1
    if cursor < 0 or not (masked[cursor].isalnum() or masked[cursor] == "_"):
        return None
    while cursor >= 0 and (masked[cursor].isalnum() or masked[cursor] == "_"):
        cursor -= 1
    start = cursor + 1
    if start > 0 and masked[start - 1] == "@":
        start -= 1
    return start


def _delegate_name_start(masked: str, index: int) -> int | None:
    cursor = index
    brackets = 0
    angles = 0
    while cursor < len(masked):
        character = masked[cursor]
        if character == "[":
            brackets += 1
        elif character == "]":
            brackets = max(0, brackets - 1)
        elif brackets == 0 and character == "<":
            angles += 1
        elif brackets == 0 and character == ">":
            angles = max(0, angles - 1)
        elif brackets == 0 and angles == 0 and character == "(":
            depth = 0
            close = cursor
            while close < len(masked):
                if masked[close] == "(":
                    depth += 1
                elif masked[close] == ")":
                    depth -= 1
                    if depth == 0:
                        break
                close += 1
            if close >= len(masked):
                return None
            following = close + 1
            while following < len(masked) and masked[following].isspace():
                following += 1
            word_end, following_word, following_escaped = _identifier_end(masked, following)
            if (
                following_word
                and (following_word != "where" or following_escaped)
                and word_end > following
            ):
                cursor = close + 1
                continue
            return _name_before(masked, cursor)
        elif brackets == 0 and angles == 0 and character == ";":
            return None
        cursor += 1
    return None


def _body_end(masked: str, start: int) -> int | None:
    cursor = start
    parentheses = 0
    while cursor < len(masked):
        character = masked[cursor]
        if character == "(":
            parentheses += 1
        elif character == ")":
            parentheses = max(0, parentheses - 1)
        elif parentheses == 0 and character in "{;":
            break
        cursor += 1
    if cursor >= len(masked):
        return None
    if masked[cursor] == ";":
        return cursor + 1
    depth = 0
    while cursor < len(masked):
        character = masked[cursor]
        if character == "{":
            depth += 1
        elif character == "}":
            depth -= 1
            if depth == 0:
                return cursor + 1
        cursor += 1
    return None


def _explicit_private(masked: str, start: int) -> bool | None:
    cursor = start - 1
    while cursor >= 0 and masked[cursor] not in ";{}":
        cursor -= 1
    words: list[str] = []
    token: list[str] = []
    for character in masked[cursor + 1 : start]:
        if character.isalnum() or character == "_":
            token.append(character)
        elif token:
            words.append("".join(token))
            token = []
    if token:
        words.append("".join(token))
    modifiers = [word for word in words if word in ACCESS]
    if not modifiers:
        return None
    return modifiers == ["private"]


def _declarations(masked: str) -> list[Declaration]:
    declarations: list[Declaration] = []
    for keyword in KEYWORDS:
        cursor = 0
        needle = keyword
        while True:
            index = masked.find(needle, cursor)
            if index < 0:
                break
            cursor = index + len(needle)
            before = index - 1
            if before >= 0 and (masked[before].isalnum() or masked[before] in "_@"):
                continue
            after = index + len(needle)
            if after >= len(masked) or not (masked[after].isspace() or masked[after] == "@"):
                continue
            name_start = after
            while name_start < len(masked) and masked[name_start].isspace():
                name_start += 1
            if keyword == "delegate":
                delegate_name_start = _delegate_name_start(masked, after)
                if delegate_name_start is None:
                    continue
                name_start = delegate_name_start
            name_end, name, escaped = _identifier_end(masked, name_start)
            if not name or (not escaped and name in NOT_A_TYPE_NAME) or name[0].isdigit():
                continue
            if escaped:
                name = f"@{name}"
            end = _body_end(masked, name_end)
            if end is None:
                continue
            declarations.append(
                Declaration(index, end, name, keyword, _explicit_private(masked, index))
            )
    return sorted(declarations)


def _container_path(declaration: Declaration, declarations: list[Declaration]) -> str:
    parts: list[str] = []
    current = declaration
    while True:
        parent = None
        for other in declarations:
            if other is current:
                continue
            if other.start < current.start < other.end and (
                parent is None or other.start > parent.start
            ):
                parent = other
        if parent is None:
            return ".".join(reversed(parts))
        parts.append(parent.name)
        current = parent


def analyze(source: str) -> list[Violation]:
    """Return the rule violations in one C# source file."""
    masked = mask_noise(source)
    declarations = _declarations(masked)
    violations: list[Violation] = []
    top_level: list[Declaration] = []
    for declaration in declarations:
        container = None
        for other in declarations:
            if other is declaration:
                continue
            if other.start < declaration.start < other.end and (
                container is None or other.start > container.start
            ):
                container = other
        line = source.count("\n", 0, declaration.start) + 1
        if container is None:
            top_level.append(declaration)
        else:
            is_private = declaration.explicit_private
            if is_private is None:
                is_private = container.keyword != "interface"
            if not is_private:
                violations.append(
                    Violation(
                        line,
                        _container_path(declaration, declarations),
                        declaration.name,
                        "nested",
                    )
                )
    for declaration in top_level[1:]:
        line = source.count("\n", 0, declaration.start) + 1
        violations.append(Violation(line, "", declaration.name, "top-level"))
    return sorted(violations)


def _key(relative: str, violation: Violation) -> tuple[str, str, str, str]:
    return (relative, violation.container, violation.name, violation.kind)


def _load_baseline(path: Path) -> Counter[tuple[str, str, str, str]]:
    payload = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(payload, dict):
        raise TypeError(f"Baseline at {path} is not an object.")
    mapping = cast("dict[str, object]", payload)
    raw_violations = mapping.get("violations")
    if not isinstance(raw_violations, list):
        raise TypeError(f"Baseline at {path} does not contain a violations list.")
    violations = cast("list[object]", raw_violations)
    entries: Counter[tuple[str, str, str, str]] = Counter()
    for raw_entry in violations:
        if not isinstance(raw_entry, dict):
            raise TypeError(f"Baseline entry at {path} is not an object.")
        entry = cast("dict[str, object]", raw_entry)
        entry_path = entry.get("path")
        container = entry.get("container")
        name = entry.get("name")
        kind = entry.get("kind")
        if not all(isinstance(value, str) for value in (entry_path, container, name, kind)):
            raise ValueError(f"Baseline entry at {path} is malformed.")
        entries[
            (
                cast("str", entry_path),
                cast("str", container),
                cast("str", name),
                cast("str", kind),
            )
        ] += 1
    return entries


def _baseline_payload(findings: Iterable[tuple[str, Violation]], checked: int) -> dict[str, object]:
    ordered = sorted(
        (path, violation.container, violation.name, violation.kind) for path, violation in findings
    )
    counts: dict[str, int] = {}
    for path, _container, _name, _kind in ordered:
        root = path.split("/", 1)[0]
        counts[root] = counts.get(root, 0) + 1
    return {
        "note": (
            "Frozen legacy shapes for #865. New non-private nested types and second "
            "top-level types fail UNH014. Remove entries as files are split."
        ),
        "checkedFiles": checked,
        "counts": counts,
        "violations": [
            {"path": path, "container": container, "name": name, "kind": kind}
            for path, container, name, kind in ordered
        ],
    }


def _write_baseline(path: Path, payload: dict[str, object]) -> None:
    path.write_text(json.dumps(payload, indent=2, sort_keys=False) + "\n", encoding="utf-8")


def _in_scope(relative: str) -> bool:
    if not relative.endswith(".cs"):
        return False
    if not any(relative.startswith(f"{root}/") for root in SOURCE_ROOTS):
        return False
    return not any(relative.startswith(prefix) for prefix in EXCLUDED_PREFIXES)


def _collect(repository: Path, *, staged_only: bool) -> tuple[int, list[tuple[str, Violation]]]:
    if staged_only:
        files = files_to_check(repository, staged_only=True)
    else:
        roots = tuple(root for root in SOURCE_ROOTS if (repository / root).exists())
        if not roots:
            raise ValueError("No Unity source roots were found.")
        files = source_files(repository, roots)
    findings: list[tuple[str, Violation]] = []
    checked = 0
    for path in files:
        relative = path.relative_to(repository).as_posix()
        if not _in_scope(relative):
            continue
        checked += 1
        source = read_source(repository, path, staged_only=staged_only)
        findings.extend((relative, violation) for violation in analyze(source))
    return checked, findings


def main(argv: list[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo-root", type=Path, default=ROOT)
    parser.add_argument("--baseline", type=Path, default=BASELINE_PATH)
    parser.add_argument("--staged-only", action="store_true")
    parser.add_argument("--update-baseline", action="store_true")
    parser.add_argument("--verbose", action="store_true")
    args = parser.parse_args(argv)
    repository: Path = args.repo_root.absolute()
    if args.update_baseline and args.staged_only:
        print(f"{LABEL} --update-baseline cannot run with --staged-only.")
        return 1
    try:
        checked, findings = _collect(repository, staged_only=args.staged_only)
        if not args.staged_only and checked == 0:
            print(f"{LABEL} The scan found no in-scope C# files; a pass would mean nothing.")
            return 1
        if args.update_baseline:
            _write_baseline(args.baseline, _baseline_payload(findings, checked))
            print(f"{LABEL} Baseline updated with {len(findings)} violation(s).")
            return 0
        if not args.baseline.is_file():
            print(f"{LABEL} Baseline is missing: {args.baseline}")
            return 1
        baseline = _load_baseline(args.baseline)
        current: Counter[tuple[str, str, str, str]] = Counter(
            _key(path, violation) for path, violation in findings
        )
        seen: Counter[tuple[str, str, str, str]] = Counter()
        failed = False
        for path, violation in findings:
            key = _key(path, violation)
            seen[key] += 1
            if seen[key] <= baseline[key]:
                continue
            if violation.kind == "top-level":
                reason = (
                    f"File declares more than one top-level type; '{violation.name}' "
                    "must be in its own file."
                )
            else:
                reason = (
                    f"Nested type '{violation.name}' is not private; declare it in its own "
                    "file or make it private."
                )
            print(f"::error file={path},line={violation.line}::{RULE}: {reason}")
            failed = True
        if not args.staged_only:
            for (path, container, name, kind), count in sorted(baseline.items()):
                deficit = count - current[(path, container, name, kind)]
                location = f" in '{container}'" if container else ""
                for _ in range(deficit):
                    print(
                        f"::error file={path},line=1::{RULE}: Baseline entry '{name}'"
                        f"{location} ({kind}) no longer exists; run --update-baseline to "
                        "record the migration."
                    )
                    failed = True
        if args.verbose or failed:
            print(
                f"{LABEL} Checked {checked} C# file(s); {len(findings)} violation(s), "
                f"{sum(baseline.values())} baselined."
            )
        return int(failed)
    except (
        OSError,
        TypeError,
        UnicodeError,
        ValueError,
        subprocess.SubprocessError,
    ) as error:
        print(f"{LABEL} {error}")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
