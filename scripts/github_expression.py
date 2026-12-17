"""Evaluate the subset of GitHub Actions expressions that workflow decision tests pin.

Supported: string, integer, `true`/`false` and `null` literals, dotted context paths (strings,
string lists, booleans, integers, null), `==`/`!=` between values of one type (plus an absent
value against a non-numeric string), `!`, `&&`, `||`, parentheses, and the `startsWith`,
`contains`, `format`, `fromJSON`, `toJSON`, `always`, `cancelled`, `success` and `failure`
functions. Semantics follow
https://docs.github.com/actions/reference/workflows-and-actions/expressions: `&&` and `||`
short-circuit and return an operand, string comparison and `startsWith` ignore case, and a
missing property is null. Anything else raises ValueError, so a test can never pass on an
expression it did not understand.
"""

from __future__ import annotations

import json
import re
from collections.abc import Mapping
from typing import TypeGuard, cast

Value = str | bool | int | None | tuple[str, ...]
LEXEME = re.compile(r"\s*(?:('(?:[^']|'')*')|(&&|\|\||==|!=|[!(),])|(-?[0-9]+)|([A-Za-z_][\w.-]*))")
ACTIONS_NUMBER = re.compile(r"[+-]?(?:(?:[0-9]+(?:\.[0-9]*)?)|(?:\.[0-9]+))(?:[eE][+-]?[0-9]+)?")
INTEGER = re.compile(r"-?[0-9]+")
CONTEXT_PATH = re.compile(r"[A-Za-z_][\w.-]*")
MAX_SAFE_INTEGER = (1 << 53) - 1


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
    # GitHub treats every array as true, even an empty one.
    return isinstance(value, tuple) or bool(value)


def equals_missing_string(value: str) -> bool:
    # GitHub trims strings and coerces them to a number or NaN; empty is 0.
    trimmed = value.strip()
    if trimmed == "":
        return True
    if ACTIONS_NUMBER.fullmatch(trimmed) is not None:
        return float(trimmed) == 0
    if trimmed.startswith("0x") and len(trimmed) > 2:
        digits = trimmed[2:]
        if all(character in "0123456789abcdefABCDEF" for character in digits):
            return all(character == "0" for character in digits)
    if trimmed.startswith("0o") and len(trimmed) > 2:
        digits = trimmed[2:]
        if all("0" <= character <= "7" for character in digits):
            return all(character == "0" for character in digits)
    return False


def equal(left: Value, right: Value) -> bool:
    if left is None and isinstance(right, str):
        return equals_missing_string(right)
    if isinstance(left, str) and right is None:
        return equals_missing_string(left)
    if type(left) is not type(right) or isinstance(left, tuple):
        raise ValueError(f"Unsupported comparison of {left!r} with {right!r}.")
    if isinstance(left, str) and isinstance(right, str):
        return left.casefold() == right.casefold()
    return left == right


def text(value: Value) -> str:
    """Return a string argument; null reads as the empty string, as in GitHub."""
    if value is None:
        return ""
    if not isinstance(value, str):
        raise ValueError(f"Unsupported non-string argument {value!r}.")
    return value


def validate_integer(value: int) -> int:
    if value < -MAX_SAFE_INTEGER or value > MAX_SAFE_INTEGER:
        raise ValueError(f"Unsupported integer outside exact range: {value!r}.")
    return value


def json_to_value(payload: object) -> Value:
    if payload is None or isinstance(payload, (str, bool)):
        return payload
    if isinstance(payload, int):
        return validate_integer(payload)
    if isinstance(payload, list):
        values = cast("list[object]", payload)
        if not all(isinstance(value, str) for value in values):
            raise ValueError("fromJSON only supports arrays of strings.")
        return tuple(cast("list[str]", values))
    raise ValueError(f"Unsupported fromJSON value {payload!r}.")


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
        value = self.disjunction(True)
        if self.peek() is not None:
            raise ValueError(f"Unexpected trailing lexeme {self.peek()!r}.")
        return value

    def disjunction(self, evaluate: bool = True) -> Value:
        value = self.conjunction(evaluate)
        while self.peek() == "||":
            self.take()
            if evaluate and truthy(value):
                self.conjunction(False)
            else:
                right = self.conjunction(evaluate)
                if evaluate:
                    value = value if truthy(value) else right
        return value if evaluate else None

    def conjunction(self, evaluate: bool = True) -> Value:
        value = self.comparison(evaluate)
        while self.peek() == "&&":
            self.take()
            if evaluate and not truthy(value):
                self.comparison(False)
            else:
                right = self.comparison(evaluate)
                if evaluate:
                    value = right if truthy(value) else value
        return value if evaluate else None

    def comparison(self, evaluate: bool = True) -> Value:
        value = self.unary(evaluate)
        while self.peek() in ("==", "!="):
            operator = self.take()
            right = self.unary(evaluate)
            if evaluate:
                same = equal(value, right)
                value = same if operator == "==" else not same
        return value if evaluate else None

    def unary(self, evaluate: bool = True) -> Value:
        if self.peek() == "!":
            self.take()
            operand = self.unary(evaluate)
            return not truthy(operand) if evaluate else None
        return self.primary(evaluate)

    def primary(self, evaluate: bool = True) -> Value:
        lexeme = self.take()
        if lexeme == "(":
            value = self.disjunction(evaluate)
            self.take(")")
            return value if evaluate else None
        if lexeme.startswith("'"):
            return lexeme[1:-1].replace("''", "'") if evaluate else None
        if lexeme in ("true", "false"):
            return (lexeme == "true") if evaluate else None
        if lexeme == "null":
            return None
        if INTEGER.fullmatch(lexeme):
            return validate_integer(int(lexeme)) if evaluate else None
        if CONTEXT_PATH.fullmatch(lexeme) is None:
            raise ValueError(f"Unsupported expression text: {lexeme!r}")
        if self.peek() == "(":
            return self.call(lexeme, evaluate)
        return self.lookup(lexeme) if evaluate else None

    def status(self, name: str) -> bool:
        value: object = self.context.get(name, False)
        if value is None or value is False:
            return False
        if value is True:
            return True
        raise ValueError(f"Context status {name} is not a boolean.")

    @staticmethod
    def require_arity(name: str, actual: int, expected: int) -> None:
        if actual != expected:
            raise ValueError(f"Unsupported function {name} with {actual} argument(s).")

    def call(self, name: str, evaluate: bool = True) -> Value:
        self.take("(")
        arguments: list[Value] = []
        if self.peek() != ")":
            arguments.append(self.disjunction(evaluate))
            while self.peek() == ",":
                self.take()
                arguments.append(self.disjunction(evaluate))
        self.take(")")
        if name == "startsWith":
            self.require_arity(name, len(arguments), 2)
            if not evaluate:
                return None
            return text(arguments[0]).casefold().startswith(text(arguments[1]).casefold())
        if name == "contains":
            self.require_arity(name, len(arguments), 2)
            if not evaluate:
                return None
            item = text(arguments[1]).casefold()
            if isinstance(arguments[0], tuple):
                return any(element.casefold() == item for element in arguments[0])
            return item in text(arguments[0]).casefold()
        if name == "format":
            if len(arguments) < 1:
                raise ValueError(f"Unsupported function {name} with {len(arguments)} argument(s).")
            if not evaluate:
                return None
            template = text(arguments[0])
            if "{{" in template or "}}" in template:
                raise ValueError("Unsupported escaped braces in format().")
            values = [text(argument) for argument in arguments[1:]]
            placeholders = [int(index) for index in re.findall(r"\{(\d+)\}", template)]
            remainder = re.sub(r"\{\d+\}", "", template)
            if "{" in remainder or "}" in remainder or any(i >= len(values) for i in placeholders):
                raise ValueError(f"Unsupported format string {template!r}.")
            return re.sub(r"\{(\d+)\}", lambda match: values[int(match[1])], template)
        if name == "fromJSON":
            self.require_arity(name, len(arguments), 1)
            if not evaluate:
                return None
            raw = text(arguments[0])
            try:
                payload: object = json.loads(raw)
            except json.JSONDecodeError as error:
                raise ValueError(f"Unsupported fromJSON text {raw!r}.") from error
            return json_to_value(payload)
        if name == "toJSON":
            self.require_arity(name, len(arguments), 1)
            if not evaluate:
                return None
            argument = arguments[0]
            encoded: object = list(argument) if isinstance(argument, tuple) else argument
            return json.dumps(encoded, ensure_ascii=False, separators=(",", ":"))
        if name == "always":
            self.require_arity(name, len(arguments), 0)
            return True if evaluate else None
        if name in ("cancelled", "success", "failure"):
            self.require_arity(name, len(arguments), 0)
            return self.status(name) if evaluate else None
        raise ValueError(f"Unsupported function {name} with {len(arguments)} argument(s).")

    def lookup(self, path: str) -> Value:
        current: object = self.context
        for part in path.split("."):
            current = current.get(part) if is_mapping(current) else None
        if current is None or isinstance(current, (str, bool)):
            return current
        if isinstance(current, int):
            return validate_integer(current)
        if isinstance(current, (list, tuple)) and all(
            isinstance(element, str) for element in cast("list[object]", current)
        ):
            return tuple(cast("list[str]", current))
        raise ValueError(
            f"Context path {path} is not a string, string list, boolean, integer or null."
        )


def evaluate(expression: str, context: Mapping[str, object]) -> Value:
    """Evaluate `expression`, with or without its `${{ }}` wrapper, against `context`."""
    body = expression.strip()
    if body.startswith("${{") and body.endswith("}}"):
        body = body[3:-2]
    return Parser(body, context).parse()
