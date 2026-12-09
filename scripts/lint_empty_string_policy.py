"""Keep every production IsNullOrEmpty guard classified by its contract (#867).

The path-guard slice converted the filesystem-path sites. The guards that remain in
Runtime/ and Editor/ cover literal keys, serialized values, payloads and formatted
text where whitespace is data. This gate does not choose a spelling; it refuses an
unclassified site, a changed site set, a stale entry and a duplicate manifest path,
so each remaining guard carries a category, the argument it guards and the contract
that keeps it. A same-count replacement is a changed site set, so a new guard cannot
inherit an old classification.

Interpolation holes count: a guard written inside `$"{...}"` is code, so it is scanned while
the literal text around it stays masked, including nested literals, nested interpolated strings
and the single-`$` raw interpolated form. A raw interpolated string with two or more `$`
characters is treated as literal text; that spelling needs brace-run counting and is outside
this policy.

Known gaps, documented rather than handled:
- Only a `string.`/`String.`/`System.String.` qualifier, or an alias declared to one of
  them in the same file, is counted; extension-method calls such as
  `text.IsNullOrEmpty()` and a local helper named `IsNullOrEmpty(object)` are outside
  this policy.
- A caller cannot be told apart from an identical caller elsewhere in the same file
  when the guarded argument text is the same; the manifest carries the argument, not a
  method identity, because line and column identities red every unrelated edit.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Literal, cast

from cli_encoding import configure_output
from csharp_sources import mask_code, source_files

ROOT = Path(__file__).resolve().parents[1]
MANIFEST_PATH = Path(__file__).with_name("empty_string_policy.json")
SOURCE_ROOTS = ("Runtime", "Editor")
LABEL = "[lint-empty-string-policy]"
CATEGORIES = frozenset(("identifier", "serialized", "formatting", "payload", "config", "interop"))
GUARD = re.compile(
    r"(?<![\w.])(?:(?:global\s*::\s*)?(?:System\s*\.\s*)?(?:@?string|String))\s*\.\s*"
    r"IsNullOrEmpty\s*\("
)
STRING_ALIAS = re.compile(
    r"\busing\s+(?P<alias>@?[^\W\d]\w*)\s*=\s*(?:global\s*::\s*)?"
    r"(?:System\s*\.\s*)?(?:@?string|String)\s*;"
)
TEST_SUPPORT_PREFIX = "Runtime/TestSupport/"
WHITESPACE = re.compile(r"\s+")
FindingKind = Literal["unclassified", "mismatch", "stale"]


@dataclass(frozen=True)
class Entry:
    path: str
    sites: tuple[str, ...]
    category: str
    reason: str


@dataclass(frozen=True)
class Finding:
    path: str
    expected: tuple[str, ...]
    found: tuple[str, ...]
    kind: FindingKind


def read_manifest(path: Path) -> list[Entry]:
    try:
        raw: object = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as error:
        raise ValueError(f"Cannot read {path}: {error}") from error
    if not isinstance(raw, list):
        raise ValueError("The empty-string policy manifest must be a JSON array.")
    entries: list[Entry] = []
    seen: set[str] = set()
    for index, item in enumerate(cast("list[object]", raw)):
        if not isinstance(item, dict):
            raise ValueError(f"Manifest entry {index} is not an object.")
        entry = read_entry(cast("dict[str, object]", item), index)
        if entry.path in seen:
            raise ValueError(f"Manifest contains a duplicate path: {entry.path}")
        seen.add(entry.path)
        entries.append(entry)
    return entries


def read_entry(item: dict[str, object], index: int) -> Entry:
    path = item.get("path")
    sites = item.get("sites")
    category = item.get("category")
    reason = item.get("reason")
    if not isinstance(path, str) or not path.strip():
        raise ValueError(f"Manifest entry {index} has no path.")
    normalized = path.replace("\\", "/")
    if (
        not normalized.startswith(("Runtime/", "Editor/"))
        or not normalized.endswith(".cs")
        or ".." in normalized.split("/")
    ):
        raise ValueError(f"Manifest entry {index} is outside Runtime/ or Editor/: {path}")
    if not isinstance(sites, list) or not sites:
        raise ValueError(f"Manifest entry {path} needs a non-empty sites list.")
    arguments: list[str] = []
    for site in cast("list[object]", sites):
        if not isinstance(site, str) or not site.strip():
            raise ValueError(f"Manifest entry {path} has an empty site.")
        arguments.append(WHITESPACE.sub(" ", site).strip())
    if not isinstance(category, str) or category not in CATEGORIES:
        raise ValueError(f"Manifest entry {path} needs a known category.")
    if not isinstance(reason, str) or not reason.strip():
        raise ValueError(f"Manifest entry {path} needs a reason.")
    return Entry(normalized, tuple(arguments), category, reason.strip())


def collect_arguments(
    source: str, code: str, pattern: re.Pattern[str], found: dict[int, str]
) -> None:
    for match in pattern.finditer(code):
        if match.start() in found:
            continue
        depth = 1
        index = match.end()
        while index < len(code) and depth:
            character = code[index]
            if character == "(":
                depth += 1
            elif character == ")":
                depth -= 1
            index += 1
        argument = source[match.end() : index - 1] if depth == 0 else source[match.end() :]
        found[match.start()] = WHITESPACE.sub(" ", argument).strip()


def collect_sites(source: str) -> list[str]:
    if "IsNullOrEmpty" not in source:
        return []
    code = mask_code(source)
    found: dict[int, str] = {}
    collect_arguments(source, code, GUARD, found)
    aliases = [match.group("alias") for match in STRING_ALIAS.finditer(code)]
    if aliases:
        alias_pattern = re.compile(
            r"(?<![\w.])(?:" + "|".join(re.escape(alias) for alias in aliases) + r")\s*\.\s*"
            r"IsNullOrEmpty\s*\("
        )
        collect_arguments(source, code, alias_pattern, found)
    return [found[offset] for offset in sorted(found)]


def count_sites(source: str) -> int:
    return len(collect_sites(source))


def scan(root: Path) -> tuple[dict[str, list[str]], int]:
    scanned: dict[str, list[str]] = {}
    files = source_files(root, SOURCE_ROOTS)
    production = 0
    for path in files:
        relative = path.relative_to(root).as_posix()
        if relative.startswith(TEST_SUPPORT_PREFIX):
            continue
        production += 1
        sites = collect_sites(path.read_text(encoding="utf-8"))
        if sites:
            scanned[relative] = sites
    if production == 0:
        raise ValueError("The scan found no production C# files; a pass would mean nothing.")
    return scanned, production


def compare(scanned: dict[str, list[str]], entries: list[Entry]) -> list[Finding]:
    findings: list[Finding] = []
    manifest = {entry.path: entry for entry in entries}
    for path, found in sorted(scanned.items()):
        entry = manifest.get(path)
        if entry is None:
            findings.append(Finding(path, (), tuple(found), "unclassified"))
        elif sorted(found) != sorted(entry.sites):
            findings.append(Finding(path, entry.sites, tuple(found), "mismatch"))
    findings.extend(
        Finding(entry.path, entry.sites, (), "stale")
        for entry in entries
        if entry.path not in scanned
    )
    return sorted(findings, key=lambda finding: (finding.path, finding.kind))


def category_totals(entries: list[Entry]) -> dict[str, int]:
    totals: dict[str, int] = {}
    for entry in entries:
        totals[entry.category] = totals.get(entry.category, 0) + len(entry.sites)
    return totals


def render(sites: tuple[str, ...]) -> str:
    return "[" + ", ".join(sites) + "]"


def main(argv: list[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--manifest", type=Path, default=MANIFEST_PATH)
    parser.add_argument("--verbose", action="store_true")
    arguments = parser.parse_args(argv)
    root = arguments.root.resolve()
    try:
        entries = read_manifest(arguments.manifest)
        scanned, file_count = scan(root)
    except ValueError as error:
        print(f"{LABEL} {error}", file=sys.stderr)
        return 1
    findings = compare(scanned, entries)
    for finding in findings:
        hint = (
            "add an entry to scripts/empty_string_policy.json with the category and contract"
            if finding.kind == "unclassified"
            else (
                "the manifest entry is stale; remove it"
                if finding.kind == "stale"
                else "update the manifest sites after converting, renaming or adding the guard"
            )
        )
        print(
            f"::error file={finding.path}::{LABEL} {finding.path}: "
            f"expected {len(finding.expected)} site(s) {render(finding.expected)} "
            f"found {len(finding.found)} {render(finding.found)}; {hint}.",
            file=sys.stderr,
        )
    if findings:
        print(
            f"{LABEL} {len(findings)} manifest disagreement(s) failed.",
            file=sys.stderr,
        )
        return 1
    total = sum(len(sites) for sites in scanned.values())
    print(
        f"{LABEL} {total} guard(s) across {len(scanned)} production file(s) match "
        f"scripts/empty_string_policy.json ({file_count} file(s) scanned)."
    )
    if arguments.verbose:
        totals = category_totals(entries)
        rendered = ", ".join(
            f"{category} {totals[category]}" for category in sorted(totals) if totals[category]
        )
        print(f"{LABEL} category totals: {rendered}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
