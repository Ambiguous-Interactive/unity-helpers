"""Enumerate a required C# corpus without traversing generated or linked directories."""

from __future__ import annotations

import os
import stat
import sys
from pathlib import Path
from typing import TYPE_CHECKING, cast

if TYPE_CHECKING:
    from collections.abc import Iterator

EXCLUDED = frozenset(("node_modules", ".git", "obj", "bin", "Library", "Temp"))


def is_link(path: Path) -> bool:
    info = path.lstat()
    attributes = cast("int", getattr(info, "st_file_attributes", 0))
    return stat.S_ISLNK(info.st_mode) or bool(attributes & 0x400)


def linked_entry(entry: os.DirEntry[str]) -> bool:
    if entry.is_symlink():
        return True
    attributes = 0
    if sys.platform == "win32":
        attributes = cast(
            "int", getattr(entry.stat(follow_symlinks=False), "st_file_attributes", 0)
        )
    return bool(attributes & 0x400)


def source_files(repository: Path, roots: tuple[str, ...]) -> list[Path]:
    files: list[Path] = []
    for name in roots:
        root = repository / name
        if not root.is_dir() or is_link(root):
            raise ValueError(f"Source root not found or linked: {name}")
        pending = [str(root)]
        while pending:
            with os.scandir(pending.pop()) as entries:
                for entry in entries:
                    if entry.name in EXCLUDED or linked_entry(entry):
                        continue
                    if entry.is_dir(follow_symlinks=False):
                        pending.append(entry.path)
                    elif entry.name.endswith(".cs"):
                        if not entry.is_file(follow_symlinks=False):
                            raise ValueError(
                                f"Source is missing or not a regular file: {entry.path}"
                            )
                        files.append(Path(entry.path))
    if not files:
        raise ValueError("The scan found no C# files; a pass would mean nothing.")
    return sorted(files)


def interpolation_end(source: str, index: int, *, multiline: bool) -> int:
    depth = 1
    length = len(source)
    if not multiline:
        for newline in ("\r", "\n"):
            end = source.find(newline, index)
            if end >= 0:
                length = min(length, end)
    while index < length and depth:
        if source.startswith("//", index):
            end = source.find("\n", index + 2)
            index = length if end < 0 else end
        elif source.startswith("/*", index):
            end = source.find("*/", index + 2)
            index = length if end < 0 else end + 2
        elif source[index] in ('"', "'"):
            index = literal_end(source, index)
        else:
            if source[index] == "{":
                depth += 1
            elif source[index] == "}":
                depth -= 1
            index += 1
    return min(index, length)


def literal_end(source: str, index: int) -> int:
    quote = source[index]
    length = len(source)
    prefix = source[max(0, index - 2) : index]
    verbatim = quote == '"' and (prefix.endswith("@") or prefix == "@$")
    interpolated = quote == '"' and (prefix.endswith("$") or prefix == "$@")
    raw = 0
    while quote == '"' and index + raw < length and source[index + raw] == quote:
        raw += 1
    if raw >= 3 and not verbatim:
        end = source.find('"' * raw, index + raw)
        return length if end < 0 else end + raw
    index += 1
    while index < length:
        if not verbatim and source[index] in "\r\n":
            break
        if source[index] == quote:
            index += 1
            if verbatim and index < length and source[index] == quote:
                index += 1
                continue
            break
        if interpolated and source.startswith("{{", index):
            index += 2
            continue
        if interpolated and source[index] == "{":
            index = interpolation_end(source, index + 1, multiline=verbatim)
            continue
        if not verbatim and source[index] == "\\":
            if index + 1 < length and source[index + 1] in "\r\n":
                return index + 1
            index += 1
        index += 1
    return min(index, length)


def source_tokens(source: str) -> Iterator[tuple[int, int, str]]:
    """Yield literal, comment and directive spans without changing source offsets."""
    index = 0
    length = len(source)
    while index < length:
        start = index
        kind = "line"
        if source.startswith("//", index) or (
            source[index] == "#" and not source[source.rfind("\n", 0, index) + 1 : index].strip()
        ):
            kind = "directive" if source[index] == "#" else "line"
            end = source.find("\n", index)
            index = length if end < 0 else end
        elif source.startswith("/*", index):
            kind = "block"
            end = source.find("*/", index + 2)
            index = length if end < 0 else end + 2
        elif source[index] in ('"', "'"):
            kind = "literal"
            index = literal_end(source, index)
        else:
            index += 1
            continue
        yield start, min(index, length), kind


def mask_noise(source: str, *, preserve_strings: bool = False) -> str:
    """Keep offsets and line breaks while removing comments and literal contents."""
    result = list(source)
    for start, end, kind in source_tokens(source):
        if kind == "literal" and preserve_strings:
            continue
        for position in range(start, end):
            if source[position] not in "\r\n":
                result[position] = " "
    return "".join(result)


def mask_code(source: str) -> str:
    """Keep offsets, line breaks and interpolated-string hole code; mask everything else.

    `mask_noise` masks a whole literal, so a guard written inside an interpolation hole
    (`$"{(string.IsNullOrEmpty(value) ? "empty" : "set")}"`) disappears with the literal text.
    This variant keeps hole expressions visible and still masks their literal text, including
    nested literals, nested interpolated strings, comments, brace escapes, verbatim and raw
    spellings, and a hole's literal format section after `:`, at unchanged offsets.
    """
    result = list(source)
    for start, end, kind in source_tokens(source):
        if kind == "literal":
            mask_literal(result, source, start, end)
        else:
            blank_span(result, start, end)
    return "".join(result)


def blank_span(result: list[str], start: int, end: int) -> None:
    for position in range(max(0, start), min(end, len(result))):
        if result[position] not in "\r\n":
            result[position] = " "


def mask_literal(result: list[str], source: str, start: int, end: int) -> None:
    prefix = source[max(0, start - 2) : start]
    if source[start] != '"' or not (prefix.endswith("$") or prefix == "$@"):
        blank_span(result, start, end)
        return
    quotes = 0
    while start + quotes < len(source) and source[start + quotes] == '"':
        quotes += 1
    # A verbatim interpolated string starting with a literal quote has three quotes, so the
    # prefix decides: only a pure `$` prefix can begin a raw string.
    if quotes >= 3 and "@" not in prefix:
        mask_raw_literal(result, source, start, end, quotes)
        return
    blank_span(result, start, start + 1)
    closing = max(start + 1, end - 1)
    verbatim = prefix.endswith("@") or prefix == "@$"
    index = start + 1
    while index < closing:
        if source.startswith("{{", index):
            blank_span(result, index, index + 2)
            index += 2
        elif source[index] == "{":
            hole_end = interpolation_end(source, index + 1, multiline=verbatim)
            mask_hole(result, source, index + 1, min(hole_end, closing))
            index = min(hole_end, closing)
        elif not verbatim and source[index] == "\\":
            blank_span(result, index, index + 2)
            index += 2
        else:
            blank_span(result, index, index + 1)
            index += 1
    blank_span(result, closing, end)


def mask_raw_literal(result: list[str], source: str, start: int, end: int, quotes: int) -> None:
    content_start = start + quotes
    closing = max(content_start, end - quotes)
    dollars = 0
    while start - dollars > 0 and source[start - dollars - 1] == "$":
        dollars += 1
    if dollars == 0:
        blank_span(result, start, end)
        return
    blank_span(result, start, content_start)
    index = content_start
    while index < closing:
        if source[index] == "{":
            run = 0
            while index + run < closing and source[index + run] == "{":
                run += 1
            if run == dollars:
                hole_start = index + dollars
                hole_end = raw_hole_end(source, hole_start, dollars, closing)
                mask_hole(result, source, hole_start, hole_end)
                index = min(hole_end + dollars, closing)
                continue
            blank_span(result, index, index + run)
            index += run
            continue
        blank_span(result, index, index + 1)
        index += 1
    blank_span(result, closing, end)


def raw_hole_end(source: str, start: int, dollars: int, limit: int) -> int:
    """Find a raw interpolation hole's closing brace run, skipping literals and nested braces."""
    closer = "}" * dollars
    skips = sorted(
        (start + token_start, start + token_end)
        for token_start, token_end, _ in source_tokens(source[start:limit])
    )
    skip_index = 0
    depth = 0
    index = start
    while index < limit:
        if skip_index < len(skips) and index >= skips[skip_index][0]:
            index = min(skips[skip_index][1], limit)
            skip_index += 1
            continue
        if depth == 0 and source.startswith(closer, index):
            return index
        character = source[index]
        if character == "{":
            depth += 1
        elif character == "}":
            depth = max(0, depth - 1)
        index += 1
    return limit


def mask_hole(result: list[str], source: str, start: int, end: int) -> None:
    stop = format_section_start(source, start, end)
    blank_span(result, stop, end)
    for hole_start, hole_end, kind in source_tokens(source[start:stop]):
        if kind == "literal":
            mask_literal(result, source, start + hole_start, start + hole_end)
        else:
            blank_span(result, start + hole_start, start + hole_end)


def format_section_start(source: str, start: int, end: int) -> int:
    """Return where an interpolation hole's literal format section begins (#1501).

    `$"{number:0.00}"` carries a literal format string after a top-level `:`. Its text is data,
    not code, so it must stay masked. A conditional expression's own `:` is code: a `?` that is
    still looking for its branch at the same depth claims the next `:`. Literals, comments, named
    arguments and `::` qualifiers do not start a format section.
    """
    skips = sorted(
        (start + token_start, start + token_end)
        for token_start, token_end, _ in source_tokens(source[start:end])
    )
    skip_index = 0
    depth = 0
    conditionals = 0
    index = start
    while index < end:
        if skip_index < len(skips) and index >= skips[skip_index][0]:
            index = min(skips[skip_index][1], end)
            skip_index += 1
            continue
        if source.startswith("::", index):
            index += 2
            continue
        character = source[index]
        if character in "([{":
            depth += 1
        elif character in ")]}":
            depth = max(0, depth - 1)
        elif character == ":" and depth == 0:
            if conditionals:
                conditionals -= 1
            else:
                return index
        elif character == "?" and depth == 0:
            following = source[index + 1 : index + 2]
            preceding = source[index - 1 : index] if index > start else ""
            if following not in {"?", ".", "["} and preceding != "?":
                conditionals += 1
        index += 1
    return end
