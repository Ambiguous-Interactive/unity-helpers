"""Evaluate the subset of GitHub Actions expressions that workflow decision tests pin.

Supported: string literals, `true`/`false`/`null`, dotted context paths, `==`, `!=`, `!`,
`&&`, `||`, parentheses, and the `startsWith` and `format` functions. Semantics follow
https://docs.github.com/actions/reference/workflows-and-actions/expressions: `&&` and `||`
return an operand, string comparison and `startsWith` ignore case, and a missing property is
null. Anything else raises ValueError, so a test can never pass on an expression it did not
understand.
"""

from __future__ import annotations

import re
from collections.abc import Mapping
from typing import TypeGuard

Value = str | bool | None
LEXEME = re.compile(r"\s*(?:('(?:[^']|'')*')|(&&|\|\||==|!=|[!(),])|([A-Za-z_][\w.-]*))")


def split_lexemes(expression: str) -> list[str]:
    lexemes: list[str] = []
    position = 0
    text = expression.strip()
    while position < len(text):
        match = LEXEME.match(text, position)
        if match is None or match.end() == position:
            raise ValueError(f"Unsupported expression text at {position}: {text[position:]!r}")
        lexemes.append(match[0].strip())
        position = match.end()
    return lexemes


def is_mapping(value: object) -> TypeGuard[Mapping[str, object]]:
    return isinstance(value, Mapping)


def truthy(value: Value) -> bool:
    return bool(value)


def equal(left: Value, right: Value) -> bool:
    if isinstance(left, str) and isinstance(right, str):
        return left.casefold() == right.casefold()
    return left == right


class Parser:
    def __init__(self, expression: str, context: Mapping[str, object]) -> None:
        self.lexemes = split_lexemes(expression)
        self.index = 0
        self.context = context

    def peek(self) -> str | None:
        return self.lexemes[self.index] if self.index < len(self.lexemes) else None

    def take(self, expected: str | None = None) -> str:
        lexeme = self.peek()
        if lexeme is None or (expected is not None and lexeme != expected):
            raise ValueError(f"Expected {expected or 'a lexeme'}, found {lexeme!r}.")
        self.index += 1
        return lexeme

    def parse(self) -> Value:
        value = self.disjunction()
        if self.peek() is not None:
            raise ValueError(f"Unexpected trailing lexeme {self.peek()!r}.")
        return value

    def disjunction(self) -> Value:
        value = self.conjunction()
        while self.peek() == "||":
            self.take()
            right = self.conjunction()
            value = value if truthy(value) else right
        return value

    def conjunction(self) -> Value:
        value = self.comparison()
        while self.peek() == "&&":
            self.take()
            right = self.comparison()
            value = right if truthy(value) else value
        return value

    def comparison(self) -> Value:
        value = self.unary()
        while self.peek() in ("==", "!="):
            operator = self.take()
            same = equal(value, self.unary())
            value = same if operator == "==" else not same
        return value

    def unary(self) -> Value:
        if self.peek() == "!":
            self.take()
            return not truthy(self.unary())
        return self.primary()

    def primary(self) -> Value:
        lexeme = self.take()
        if lexeme == "(":
            value = self.disjunction()
            self.take(")")
            return value
        if lexeme.startswith("'"):
            return lexeme[1:-1].replace("''", "'")
        if lexeme in ("true", "false"):
            return lexeme == "true"
        if lexeme == "null":
            return None
        if self.peek() == "(":
            return self.call(lexeme)
        return self.lookup(lexeme)

    def call(self, name: str) -> Value:
        self.take("(")
        arguments = [self.disjunction()]
        while self.peek() == ",":
            self.take()
            arguments.append(self.disjunction())
        self.take(")")
        if name == "startsWith" and len(arguments) == 2:
            text, prefix = (str(argument or "").casefold() for argument in arguments)
            return text.startswith(prefix)
        if name == "format" and len(arguments) >= 1:
            template = str(arguments[0])
            return re.sub(
                r"\{(\d+)\}",
                lambda match: str(arguments[int(match[1]) + 1] or ""),
                template,
            )
        raise ValueError(f"Unsupported function {name} with {len(arguments)} argument(s).")

    def lookup(self, path: str) -> Value:
        current: object = self.context
        for part in path.split("."):
            current = current.get(part) if is_mapping(current) else None
        if current is None or isinstance(current, (str, bool)):
            return current
        raise ValueError(f"Context path {path} is not a string, boolean or null.")


def evaluate(expression: str, context: Mapping[str, object]) -> Value:
    """Evaluate `expression`, with or without its `${{ }}` wrapper, against `context`."""
    body = expression.strip()
    if body.startswith("${{") and body.endswith("}}"):
        body = body[3:-2]
    return Parser(body, context).parse()
