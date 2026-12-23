"""Keep measured figures in the generated relational assignment table."""

from __future__ import annotations

import re
from html.parser import HTMLParser
from typing import TYPE_CHECKING

from csharp_sources import is_link
from markdown_it import MarkdownIt

if TYPE_CHECKING:
    from collections.abc import Iterator
    from pathlib import Path

    from markdown_it.token import Token

GUIDE = "docs/features/relational-components/relational-components.md"
MARKERS = (
    "<!-- BENCHMARK_TABLE_START: relational-assignment-throughput -->",
    "<!-- BENCHMARK_TABLE_END: relational-assignment-throughput -->",
)
MARKDOWN = MarkdownIt("commonmark").enable("table")

NUMBER = r"(?:\d[\d,]*(?:\.\d+)?|\.\d+)(?:e[+-]?\d+)?"
QUANTITY = rf"(?<!\w)~?{NUMBER}(?:\s*(?:[-\u2013\u2014]|to)\s*~?{NUMBER})?"
UNIT = r"(?:[numµμ]?s(?:ecs?)?|(?:nano|micro|milli)?seconds?)"
PER_UNIT = rf"(?:/\s*|per\s+){UNIT}\b"
RATE = rf"(?!(?:mm|cm|m|km|ft|mi|(?:kilo|centi|milli)?met(?:er|re)s?|feet|miles?)\s*{PER_UNIT})(?:(?:[kmgt]|thousand|million|billion)\s*)?(?:[a-z]+\s*)?{PER_UNIT}"
FACTOR = r"(?:[x\u00d7%]|times|percent|[- ]?fold)"
SPEED = r"(?:speed[ -]?ups?|slow[ -]?downs?|speed (?:increase|improvement)|throughput)"
TIME_CONTROL = r"time(?:[\s-]+(?:scale|step|window|offset|limit|budget)s?|\.timeScale)"
# In a quantified comparison "time offsets the cost" and "time scales with size"
# use verbs. Keep literal controls intact in headings and setting values.
VERB_AFTER_TIME = r"time\s+(?:offsets?\s+(?:an?|the)|scales\s+(?:[a-z]+ly\s+)?with)\b"
CONTROL_IN_CLAIM = rf"(?!{VERB_AFTER_TIME}){TIME_CONTROL}\b"
ELAPSED_TIME = rf"(?!{CONTROL_IN_CLAIM})time"
SETTING = r"(?:budget|wait|timeout|interval|delay|cooldown|debounce|ttl)s?"
SETTING_LABEL = rf"(?:{SETTING}|{TIME_CONTROL})"
UNIT_LABEL = rf"(?:\s*[\[(]\s*{UNIT}\s*[\])])?"
CHANGE = r"(?:reduction|increase|decrease|improvement|drop|gain|loss)"
# Exclude a bare control before reading qualifiers. In "load time offset the cost", offset is a verb.
TIMING = (
    rf"(?!{CONTROL_IN_CLAIM}|time\s+to\b)"
    r"(?:(?:measured|recorded)\s+)?"
    r"(?:(?:mean|median|average|p\d{1,3})\s+)?"
    r"(?:(?:lookup|query|load|run|execution|processing|response|frame|elapsed)\s+)?"
    rf"(?:throughput|latency|runtime|time)(?!\s+(?:{SETTING}|limits?)\b)"
)
CLAIM = re.compile(
    rf"{QUANTITY}\s*(?:{RATE}|(?P<duration>{UNIT})\b|"
    rf"{FACTOR}\s*(?:faster|slower|quicker|cheaper|{SPEED}|as\s+(?:fast|slow)|"
    rf"[\w-]+\s+throughput|of\s+(?:the\s+)?(?:former|prior|previous|original|baseline)\s+{ELAPSED_TIME}|"
    rf"the\s+(?:cost|speed|{ELAPSED_TIME})|(?:more|less)\s+expensive|"
    rf"{CHANGE}\s+in\s+(?P<metric>{TIMING})|{TIMING}\s+{CHANGE}|"
    rf"(?:higher|lower|more|less)\s+(?:throughput|latency|{ELAPSED_TIME}))\b)"
    rf"|\btook\s+(?:about\s+)?{QUANTITY}\s*{FACTOR}\s+(?:longer|shorter)\b"
    rf"|\b(?:took|takes?)\s+(?:about\s+)?{QUANTITY}\s*(?:times|[x\u00d7])\s+"
    r"(?:current\s+)?(?:main|baseline)(?=[,.;:!?)]|$|\s+(?:time|latency|on|in)\b)"
    rf"|\bmeasured\s+at\s+{QUANTITY}\s*[x\u00d7](?=\s+(?:on|against|under|vs)\b|[.,;]|$)"
    rf"|\b(?:{SPEED}|latency|time)(?:\s+(?:was|is))?"
    r"(?:\s+(?:higher|lower|reduced|improved|increased|decreased|dropped|fell|rose))?"
    rf"\s*(?::|of|by)?\s*(?:up to\s+)?{QUANTITY}\s*{FACTOR}(?!\w)"
    rf"|[\[(](?P<unit_first>{UNIT})[\])]\s*[:=]\s*{QUANTITY}"
    rf"|\b\w+\s*{PER_UNIT}\s*[:=]\s*{QUANTITY}",
    re.IGNORECASE,
)
METRIC_HEADER = re.compile(
    rf"(?<![\w-])(?:{UNIT}|{SPEED}|speed|time|timing|elapsed|duration|latency|faster|slower|"
    r"rel(?:ational)?\s*/\s*manual|manual\s*/\s*rel(?:ational)?|(?:perf(?:ormance)?|benchmark)\s+ratios?)\b",
    re.IGNORECASE,
)
SETTING_HEADER = re.compile(rf"\b{SETTING_LABEL}\b", re.IGNORECASE)
HEADER_NOTE = re.compile(r"\([^()]*\)|\[[^\[\]]*\]")
CONTROL_LABEL = re.compile(rf"\b{TIME_CONTROL}\b{UNIT_LABEL}", re.IGNORECASE)
CONTROL_INSTRUCTION = re.compile(
    r"(?:^|[.!?:;])\s*(?:use|apply|set|choose|select)\s+(?:an?\s+)?$", re.IGNORECASE
)
BEFORE_SETTING = re.compile(
    rf"\b{SETTING_LABEL}\b{UNIT_LABEL}\s*(?:is|of|accepts|below|for|to|lasts)?\s*[:=(]?\s*$",
    re.IGNORECASE,
)
AFTER_SETTING = re.compile(rf"^\s*\)?\s*(?:{SETTING_LABEL}|between attempts)\b", re.IGNORECASE)
SCHEDULE = re.compile(
    r"\b(?:after|every|for|tag|(?:clip|effect|animation|buff) (?:lasts|(?:length|duration) (?:is|to))|keyframe has index \d+\s+and time)\s*$"
    r"|(?:^|:)\s*duration:?\s*$|^(?:quick start|step \d+).*\($",
    re.IGNORECASE,
)
MEASUREMENT = re.compile(
    r"\b(?:ran|runs?|finished|completed|ended|measured|elapsed)\s+(?:for|after)\s*$",
    re.IGNORECASE,
)
CALL_OR_PAREN = re.compile(r"(?<![\w.])(\.?[A-Za-z_][\w.]*)(?:<[\w.,?\[\] ]+>)?\(|[()]")
STATISTIC = re.compile(r"\b(?:mean|median|avg|average|min|max|p\d{1,3})\b", re.IGNORECASE)
URL = re.compile(r"(?:https?://|www\.)\S+", re.IGNORECASE)


def _is_setting(text: str, claim: re.Match[str]) -> bool:
    if not (claim["duration"] or claim["unit_first"]):
        # In "Use 50% of the time offset the designer configured", the control is
        # the object of the instruction. Only exempt the control at this figure.
        return bool(
            CONTROL_INSTRUCTION.search(text, 0, claim.start())
            and (not claim["metric"] or claim["metric"].casefold() == "time")
            and CONTROL_LABEL.match(text, claim.end() - len("time"))
        )
    before = text[: claim.start()]
    after = text[claim.end() :]
    return bool(
        BEFORE_SETTING.search(before)
        or AFTER_SETTING.match(after)
        or (SCHEDULE.search(before) and not MEASUREMENT.search(before))
        or (claim[0].endswith("00s") and after.startswith(" of "))
    )


def _without_calls(text: str) -> str:
    # Keep labels like mean(12 ms) and ignore arguments even in nested API examples.
    parts: list[str] = []
    cursor = 0
    tokens = CALL_OR_PAREN.finditer(text)
    for call in tokens:
        name = call[1]
        if not name or METRIC_HEADER.fullmatch(name):
            continue
        depth = 1
        for token in tokens:
            depth += -1 if token[0] == ")" else 1
            if depth == 0:
                break
        else:
            break  # Leave an incomplete expression visible to the timing checks.
        arguments = text[call.end() : token.start()]
        if not re.search(r"\d", arguments):
            continue
        if STATISTIC.fullmatch(name) and (
            re.fullmatch(QUANTITY, arguments.strip()) or CLAIM.search(arguments)
        ):
            continue
        parts.append(text[cursor : call.start()])
        cursor = token.end()
        parts.append(" " + "\n" * arguments.count("\n"))
    parts.append(text[cursor:])
    return "".join(parts)


def _code_prose(text: str) -> str:
    # Preserve metrics and split headings like `Rel`/`Manual` without scanning sample expressions.
    if "(" in text:
        text = _without_calls(text)
    if (
        re.match(r"[~.\d]", text.lstrip())
        or CLAIM.search(text)
        or METRIC_HEADER.fullmatch(text)
        or ("(" in text and (METRIC_HEADER.search(text) or STATISTIC.search(text)))
        or text.casefold() in {"main", "baseline", "rel", "relational", "manual"}
    ):
        return text
    return " "


def _prose(token: Token) -> str:
    if token.type == "html_block":
        token = MARKDOWN.parseInline(token.content)[0]
    parts: list[str] = []
    html = _RawHtml(parts) if "<" in token.content else None
    append = html.handle_data if html else parts.append
    for child in token.children or ():
        if child.type == "text":
            append(child.content)
        elif child.type in ("softbreak", "hardbreak"):
            append("\n")
        elif child.type == "html_inline" and html:
            html.feed(child.content)
            append("\n" * child.content.count("\n"))
        elif child.type == "code_inline":
            append(_code_prose(child.content))
    if html:
        html.flush_code()
    return URL.sub(" ", "".join(parts))


def _metric_header(text: str) -> bool:
    # Ignore the setting and its units while preserving a metric or unit on either side.
    label = HEADER_NOTE.sub(lambda note: " " if SETTING_HEADER.search(note[0]) else note[0], text)
    label = CONTROL_LABEL.sub(" ", label)
    return bool(METRIC_HEADER.search(label) and not SETTING_HEADER.search(label))


class _RawHtml(HTMLParser):
    """CommonMark ends an HTML block at a blank line, even inside a hidden element."""

    def __init__(self, parts: list[str] | None = None) -> None:
        super().__init__()
        self.parts = parts
        self.code: list[str] = []
        self.containers: list[str] = []
        self.metrics: set[int] = set()
        self.column = 0
        self.text = ""
        self.measurement = False

    def _close_cell(self) -> None:
        # HTML permits omitting the end tag at the next cell or the end of the row.
        for tag in reversed(self.containers):
            if tag == "table":
                break
            if tag in ("th", "td"):
                self.handle_endtag(tag)
                break

    def handle_starttag(self, tag: str, attrs: list[tuple[str, str | None]]) -> None:
        del attrs  # Any surrounding element can hide a marker, regardless of its attributes.
        if tag in ("th", "td", "tr"):
            self._close_cell()
        if tag not in {
            "area",
            "base",
            "br",
            "col",
            "embed",
            "hr",
            "img",
            "input",
            "link",
            "meta",
            "source",
            "track",
            "wbr",
        }:
            self.containers.append(tag)
        if tag == "table":
            self.metrics.clear()
        elif tag == "tr":
            self.column = 0
        elif tag in ("th", "td"):
            self.column += 1
            self.text = ""

    def flush_code(self) -> None:
        if self.code:
            # Syntax highlighting and line breaks can split one call across several callbacks.
            sample = "".join(self.code)
            self.code.clear()
            self._append(_without_calls(sample))

    def handle_data(self, data: str) -> None:
        if "code" in self.containers or "pre" in self.containers:
            self.code.append(data)
        else:
            self._append(data)

    def _append(self, data: str) -> None:
        if self.parts is not None:
            self.parts.append(data)
        if "th" in self.containers or "td" in self.containers:
            self.text += data

    def handle_endtag(self, tag: str) -> None:
        if tag in ("tr", "thead", "tbody", "tfoot", "table"):
            self._close_cell()
        if tag in ("th", "td"):
            self.flush_code()
        if tag in self.containers:
            del self.containers[len(self.containers) - 1 - self.containers[::-1].index(tag) :]
        if (
            tag in ("code", "pre")
            and "code" not in self.containers
            and "pre" not in self.containers
        ):
            self.flush_code()
        if tag == "th" and _metric_header(self.text):
            self.metrics.add(self.column)
        if tag == "td" and self.column in self.metrics and re.search(QUANTITY, self.text):
            self.measurement = True


def _table_cells(tokens: list[Token]) -> Iterator[tuple[Token, bool, bool]]:
    metrics: set[int] = set()
    settings: set[int] = set()
    column = 0
    for index, token in enumerate(tokens):
        if token.type == "table_open":
            metrics.clear()
            settings.clear()
        elif token.type == "tr_open":
            column = 0
        elif token.type == "inline" and token.map:
            container = tokens[index - 1].type
            if container == "th_open":
                column += 1
                text = _prose(token)
                if _metric_header(text):
                    metrics.add(column)
                elif SETTING_HEADER.search(text):
                    settings.add(column)
            elif container == "td_open":
                column += 1
                yield (
                    token,
                    column in metrics and bool(re.search(QUANTITY, _prose(token))),
                    column in settings,
                )


def _check_claims(page: str, tokens: list[Token], start: int, end: int) -> None:
    settings: set[int] = set()
    for cell, numeric, setting in _table_cells(tokens):
        if cell.map and numeric and not start < cell.map[0] < end:
            raise ValueError(
                f"{page}:{cell.map[0] + 1}: hand-entered benchmark cell {_prose(cell)!r}"
            )
        if setting:
            settings.add(id(cell))
    for token in tokens:
        if token.type not in ("inline", "html_block") or not token.map:
            continue
        if start < token.map[0] < end:
            continue
        text = _prose(token)
        for claim in CLAIM.finditer(text):
            if not _is_setting(text, claim) and not (claim["duration"] and id(token) in settings):
                line = token.map[0] + 1 + text.count("\n", 0, claim.start())
                raise ValueError(f"{page}:{line}: hand-entered benchmark figure {claim[0]!r}")


def _region(page: str, lines: list[str], tokens: list[Token]) -> tuple[int, int]:
    visible: set[int] = set()
    html = _RawHtml()
    for token in tokens:
        if token.type not in ("inline", "html_block") or not token.map:
            continue
        line_number = token.map[0] + 1
        if token.type == "inline":
            for child in token.children or ():
                if child.type == "html_inline":
                    html.feed(child.content)
                    if html.measurement:
                        break
                    line_number += child.content.count("\n")
                elif child.type in ("softbreak", "hardbreak"):
                    html.handle_data("\n")
                    line_number += 1
                elif child.type == "text":
                    html.handle_data(child.content)
                elif child.type == "code_inline":
                    html.handle_data(_code_prose(child.content))
        else:
            if not html.containers and token.level == 0 and token.content.rstrip("\n") in MARKERS:
                visible.add(token.map[0])
            html.feed(token.content)
        if html.measurement:
            raise ValueError(f"{page}:{line_number}: hand-entered benchmark cell in HTML")
    required = MARKERS if page == GUIDE else ()
    positions: list[int] = []
    for index, line in enumerate(lines):
        if "BENCHMARK_TABLE" not in line.upper():
            continue
        if (
            index not in visible
            or len(positions) == len(required)
            or line.rstrip("\r\n") != required[len(positions)]
        ):
            raise ValueError(f"{page}:{index + 1}: unexpected or hidden benchmark marker")
        positions.append(index)
    if len(positions) != len(required):
        raise ValueError(f"{page}:1: missing benchmark marker {required[len(positions)]}")
    return (positions[0], positions[1]) if positions else (-1, -1)


def _pages(directory: Path) -> Iterator[Path]:
    for path in sorted(directory.iterdir()):
        if is_link(path):
            raise ValueError(f"{path}: linked feature document or directory")
        if path.is_dir():
            yield from _pages(path)
        elif path.suffix.lower() == ".md":
            if not path.is_file():
                raise ValueError(f"{path}: expected a regular Markdown file")
            yield path


def check_feature_docs(root: Path, expected_table: str, *, write: bool = False) -> None:
    """Check every guide before optionally replacing only the generated table."""
    if not any(numeric for _, numeric, _ in _table_cells(MARKDOWN.parse(expected_table))):
        raise ValueError(f"{GUIDE}: generated benchmark table has no numeric data")
    updated = ""
    page = "docs/features"
    try:
        if is_link(root / "docs") or is_link(root / page):
            raise ValueError(f"{page}: linked documentation directory")
        pages = [path.relative_to(root).as_posix() for path in _pages(root / page)]
        if GUIDE not in pages:
            raise ValueError(f"{GUIDE}: missing required feature guide")
        for page in pages:
            with (root / page).open(encoding="utf-8", newline="") as source:
                lines = source.readlines()
            tokens = MARKDOWN.parse("".join(lines))
            start, end = _region(page, lines, tokens)
            _check_claims(page, tokens, start, end)
            if page != GUIDE:
                continue
            newline = lines[start].removeprefix(MARKERS[0])
            body = newline + expected_table.replace("\n", newline) + newline * 2
            if "".join(lines[start + 1 : end]) == body:
                continue
            if not write:
                raise ValueError(f"{page}:{start + 1}: stale generated benchmark table")
            lines[start + 1 : end] = [body]
            updated = "".join(lines)
        if updated:
            page = GUIDE
            (root / page).write_text(updated, encoding="utf-8", newline="")
    except (OSError, UnicodeError) as error:
        raise ValueError(f"{page}: {error}") from error
