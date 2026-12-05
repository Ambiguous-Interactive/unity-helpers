"""Resolve licensed Unity matrix outputs for dispatch, push, and pull requests."""

from __future__ import annotations

import argparse
import ast
import functools
import json
import os
import re
import sys
from pathlib import Path
from typing import TYPE_CHECKING, NotRequired, TypedDict, cast

if TYPE_CHECKING:
    from collections.abc import Iterator, Mapping, Sequence

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from agent_check import changed_files, select
from cli_encoding import configure_output
from stage_unitypackage import REQUIRED_ENTRIES

ROOT = Path(__file__).resolve().parents[2]
TEST_MODES = ("editmode", "playmode", "standalone")
ACCEPTANCE_VERSIONS = {"2021.3.45f1", "6000.6.0f1"}
JS_WHITESPACE = "\t\n\v\f\r \u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000\ufeff"
INVALID_VERSIONS = "Unity versions must be a nonempty list of distinct version strings."
SUMMARY = (
    "SINGLE_THREADED follows the selected modes. Package export smoke also runs. "
    "Unselected versions and modes are not validated by this run. Older editors run in Unity "
    "Compatibility; default manual dispatch retains full qualification.\n"
)
SKIPPED_SUMMARY = (
    "Licensed Unity legs and package export smoke are skipped: every changed file is on the "
    "tested allowlist of inputs Unity cannot consume. Main pushes still run full coverage.\n"
)
# Unity never imports a dot folder, and npm pack excludes these, so only Unity
# workflow references can make them inputs.
HIDDEN_INERT_TREES = (
    (".llm/", "agent guidance (.llm)"),
    (".agents/", "agent skill stubs (.agents)"),
    (".claude/", "agent settings (.claude)"),
    (".devcontainer/", "devcontainer"),
    (".github/ISSUE_TEMPLATE/", "issue templates"),
)
# The test project references the checkout as a `file:` package, so Unity imports
# docs/, scripts/ and root files. Only text it imports as an inert TextAsset or
# DefaultAsset qualifies, and only beside an existing, unchanged .meta.
DOCUMENT_SUFFIXES = frozenset({".md", ".txt", ".csv", ".json"})
SCRIPT_SUFFIXES = frozenset(
    {
        ".py",
        ".pyi",
        ".ps1",
        ".psm1",
        ".psd1",
        ".sh",
        ".js",
        ".cjs",
        ".mjs",
        ".json",
        ".md",
        ".txt",
        ".toml",
        ".yml",
        ".yaml",
    }
)
UNITY_INPUT = "Unity input"
UNITY_SCRIPT_TREES = ("scripts/unity/", "scripts/python~/")
EXECUTABLE_SUFFIXES = frozenset(
    {".yml", ".yaml", ".py", ".ps1", ".psm1", ".sh", ".js", ".cjs", ".mjs"}
)
SCANNED_TREES = ("scripts/", ".github/")
PATH_TOKEN = re.compile(r"[A-Za-z0-9_.~$-]*(?:[/\\][A-Za-z0-9_.~-]+)+")
# A whole-line comment cannot run, so the sources it names are kept but not followed.
FULL_LINE_COMMENT = re.compile(r"^[ \t]*(?:#|//).*$", re.MULTILINE)
SCRIPT_NAME = re.compile(r"[A-Za-z0-9_.~-]+\.(?:ps1|psm1|psd1|py|sh|js|cjs|mjs|json)\b")
Exclusion = TypedDict("Exclusion", {"unity-version": str})
Matrix = TypedDict(
    "Matrix",
    {
        "unity-versions": list[str],
        "unity-exclusions": list[Exclusion],
        "test-modes": list[str],
        "coverage": NotRequired[str],
        "reason": NotRequired[str],
        "unity-required": NotRequired[str],
        "unity-inputs": NotRequired[list[list[str]]],
    },
)


def validated_versions(values: object) -> list[str]:
    if not isinstance(values, list) or not values:
        raise ValueError(INVALID_VERSIONS)
    versions: list[str] = []
    for value in cast("list[object]", values):
        if not isinstance(value, str) or not value or value.strip(JS_WHITESPACE) != value:
            raise ValueError(INVALID_VERSIONS)
        versions.append(value)
    if len(set(versions)) != len(versions):
        raise ValueError(INVALID_VERSIONS)
    return versions


def trim_input(value: object, parameter: str) -> str:
    if not isinstance(value, str):
        if value is None:
            raise ValueError("Cannot read properties of null (reading 'trim')")
        raise ValueError(f"{parameter}.trim is not a function")
    return value.strip(JS_WHITESPACE)


def resolve_test_matrix(
    values: object,
    requested_version: object = "",
    requested_mode: object = "all",
    requested_acceptance: object = "none",
) -> Matrix:
    versions = validated_versions(values)
    version = trim_input(requested_version, "requestedVersion")
    mode = trim_input(requested_mode, "requestedMode")
    if version and version not in versions:
        raise ValueError(f"Unsupported Unity version: {version}")
    if mode and mode != "all" and mode not in TEST_MODES:
        raise ValueError(f"Unsupported Unity test mode: {mode}")
    acceptance = trim_input(requested_acceptance, "requestedAcceptance")
    if (
        acceptance in {"nullableconsumer", "wproto"}
        and version
        and version not in ACCEPTANCE_VERSIONS
    ):
        label = "WProto corpus" if acceptance == "wproto" else "Nullable consumer"
        raise ValueError(
            f"{label} acceptance requires its pinned floor or latest Unity version: {version}"
        )
    selected = [version] if version else versions
    modes: list[str] = list(TEST_MODES) if not mode or mode == "all" else [mode]
    if acceptance not in {"", "none"} and "standalone" not in modes:
        modes.append("standalone")
    return {
        "unity-versions": selected,
        "unity-exclusions": [
            {"unity-version": candidate} for candidate in versions if candidate not in selected
        ],
        "test-modes": modes,
    }


def latest_version(values: object) -> str:
    latest = validated_versions(values)[-1]
    if not re.fullmatch(r"6000\.[0-9]+\.[0-9]+f[0-9]+", latest):
        raise ValueError("The blocking Unity version must be the final supported 6.x release.")
    return latest


def resolve_compatibility_matrix(values: object) -> Matrix:
    versions = validated_versions(values)
    latest = latest_version(versions)
    older = versions[:-1]
    if not older:
        raise ValueError("Compatibility coverage requires at least one older editor.")
    matrix = resolve_test_matrix(older)
    matrix["unity-exclusions"] = [{"unity-version": latest}]
    return matrix


def tree_files(directory: Path) -> Iterator[Path]:
    for path in directory.rglob("*"):
        if path.is_file() and not {"node_modules", "__pycache__"} & set(path.parts):
            yield path


def contained(path: Path, root: Path) -> str | None:
    try:
        return path.resolve().relative_to(root).as_posix()
    except (OSError, ValueError):
        return None


def python_imports(text: str, path: Path, root: Path) -> Iterator[Path]:
    """Yield repository modules a Python source imports from its own or a scripts directory."""
    try:
        tree = ast.parse(text, filename=str(path))
    except SyntaxError as error:
        raise ValueError(f"Cannot parse {path}: {error}") from error
    names: list[tuple[str, Path]] = []
    for node in ast.walk(tree):
        if isinstance(node, ast.Import):
            names.extend((alias.name, path.parent) for alias in node.names)
        elif isinstance(node, ast.ImportFrom):
            base = path.parent
            for _ in range(max(node.level - 1, 0)):
                base = base.parent
            if node.module:
                names.append((node.module, base))
            names.extend(
                (f"{node.module or ''}.{alias.name}".lstrip("."), base) for alias in node.names
            )
    for name, own in names:
        relative = Path(*name.split("."))
        for directory in (own, root / "scripts", root / "scripts/unity"):
            for candidate in (
                directory / f"{relative}.py",
                directory / relative / "__init__.py",
            ):
                if candidate.is_file():
                    yield candidate


def referenced_paths(text: str, directory: Path, root: Path) -> Iterator[tuple[str, Path | None]]:
    """Yield every repository path a source names, as text and, when it exists, as a file."""
    tokens = [*PATH_TOKEN.findall(text), *SCRIPT_NAME.findall(text)]
    for token in tokens:
        parts = [part for part in token.replace("\\", "/").split("/") if part]
        for start in range(len(parts)):
            candidate = "/".join(parts[start:])
            for base in (root, directory):
                name = contained(base / candidate, root)
                if name is None:
                    continue
                yield name, None
                path = root / name
                if path.is_file():
                    yield name, path
                elif path.is_dir():
                    for action in ("action.yml", "action.yaml"):
                        if (path / action).is_file():
                            yield f"{name}/{action}", path / action
                else:
                    for suffix in EXECUTABLE_SUFFIXES:
                        if path.with_name(path.name + suffix).is_file():
                            yield name, path.with_name(path.name + suffix)


@functools.cache
def unity_workflow_inputs(root: Path = ROOT) -> frozenset[str]:
    """Return every path the Unity workflows name or reach through the sources they execute.

    Starting from `.github/workflows/unity-*.yml`, keep every repository path and script file
    name a scanned source names, comments included and even when absent, so deleting or editing
    anything the workflows mention is never skippable. Follow those named outside a whole-line
    comment through workflow, composite action, PowerShell, shell and JavaScript sources, and each
    module import through Python sources. A path a Python source names is kept but not followed,
    because the module may never run it.
    """
    root = root.resolve()
    workflows = sorted((root / ".github/workflows").glob("unity-*.y*ml"))
    if not workflows:
        raise ValueError("No Unity workflow was found to derive Unity inputs from.")
    inputs: set[str] = set()
    pending: list[Path] = list(workflows)
    scanned: set[str] = set()
    while pending:
        path = pending.pop()
        name = contained(path, root)
        if name is None or name in scanned:
            continue
        scanned.add(name)
        inputs.add(name)
        if not name.startswith(SCANNED_TREES) or path.suffix not in EXECUTABLE_SUFFIXES:
            continue
        text = path.read_text(encoding="utf-8")
        python = path.suffix == ".py"
        if python:
            pending.extend(python_imports(text, path, root))
        inputs.update(name for name, _ in referenced_paths(text, path.parent, root))
        if not python:
            code = FULL_LINE_COMMENT.sub("", text)
            pending.extend(file for _, file in referenced_paths(code, path.parent, root) if file)
    return frozenset(inputs)


def inert_category(file: str) -> str | None:
    """Name the allowlisted category of a path Unity cannot consume, or None."""
    if file.endswith(".meta") or file in REQUIRED_ENTRIES:
        return None
    suffix = Path(file).suffix
    for prefix, label in HIDDEN_INERT_TREES:
        if file.startswith(prefix):
            return label
    workflow = file.removeprefix(".github/workflows/")
    if (
        workflow != file
        and "/" not in workflow
        and suffix in {".yml", ".yaml"}
        and not workflow.startswith("unity-")
    ):
        return "non-Unity workflow"
    if file.startswith(".github/") and suffix == ".md":
        return "GitHub markdown"
    if file.startswith("docs/") and suffix in DOCUMENT_SUFFIXES:
        return "documentation (docs)"
    if (
        file.startswith("scripts/")
        and not file.startswith(UNITY_SCRIPT_TREES)
        and suffix in SCRIPT_SUFFIXES
    ):
        return "non-Unity script"
    if "/" not in file and suffix == ".md":
        return "root markdown"
    return None


def unity_skip_category(file: str, root: Path, unity_inputs: frozenset[str]) -> str | None:
    """Return why Unity cannot consume a changed file, or None when it may."""
    category = inert_category(file)
    if category is None or file in unity_inputs:
        return None
    imported = not any(part.startswith(".") or part.endswith("~") for part in file.split("/")[:-1])
    if imported and not ((root / file).is_file() and (root / f"{file}.meta").is_file()):
        return None
    return category


def unity_input_classification(files: Sequence[str], root: Path) -> tuple[list[list[str]], str]:
    """Classify each file; any failure classifies every file as a Unity input."""
    try:
        inputs = unity_workflow_inputs(root)
    except (OSError, ValueError) as error:
        return [[file, UNITY_INPUT] for file in files], f"Unity inputs unavailable: {error}"
    return [[file, unity_skip_category(file, root, inputs) or UNITY_INPUT] for file in files], ""


def resolve_pull_request_matrix(values: object, files: list[str], *, root: Path = ROOT) -> Matrix:
    matrix = resolve_test_matrix(values, latest_version(values))
    proposal = "full"
    classification: list[list[str]] = []
    failure = ""
    if files:
        selection = select(files, "pr", root)
        proposal = selection["unity"]
        classification, failure = unity_input_classification(selection["files"], root)
    required = not classification or any(label == UNITY_INPUT for _, label in classification)
    if not required:
        counts: dict[str, int] = {}
        for _, label in classification:
            counts[label] = counts.get(label, 0) + 1
        matrix["test-modes"] = []
        matrix["coverage"] = "none"
        matrix["reason"] = "no Unity-consumable file changed: " + "; ".join(
            f"{label} ({count})" for label, count in counts.items()
        )
    elif proposal == "full":
        matrix["coverage"] = "latest-full-modes"
        matrix["reason"] = (
            "compatibility-sensitive or unknown input; older editors run asynchronously"
        )
    else:
        matrix["test-modes"] = ["editmode", "playmode"]
        matrix["coverage"] = "latest-editors"
        matrix["reason"] = (
            "documentation Unity can consume retains latest editor validation"
            if proposal == "none"
            else "ordinary C#; latest editors, older editors run asynchronously"
        )
    if failure:
        matrix["reason"] = f"{matrix.get('reason')}; {failure}"
    matrix["unity-required"] = "true" if required else "false"
    matrix["unity-inputs"] = classification
    return matrix


def select_matrix(versions: object, environment: Mapping[str, str], root: Path) -> Matrix:
    matrix = resolve_test_matrix(
        versions,
        environment.get("INPUT_UNITY_VERSION") or "",
        environment.get("INPUT_TEST_MODE") or "all",
        environment.get("INPUT_ACCEPTANCE") or "none",
    )
    if environment.get("INPUT_UNITY_COVERAGE") == "compatibility":
        return resolve_compatibility_matrix(versions)
    if environment.get("GITHUB_EVENT_NAME") == "push":
        return resolve_test_matrix(versions, latest_version(versions))
    if environment.get("GITHUB_EVENT_NAME") == "pull_request":
        base = environment.get("AGENT_CHECK_BASE", "")
        if not re.fullmatch(r"[0-9a-f]{40}", base):
            raise ValueError("PR matrix selection requires the immutable PR base SHA")
        return resolve_pull_request_matrix(versions, changed_files(base, root), root=root)
    return matrix


def json_line(value: object) -> str:
    encoded = json.dumps(value, ensure_ascii=False, separators=(",", ":"))
    return encoded.encode("utf-8", errors="backslashreplace").decode("utf-8")


def append_text(path: str, data: str) -> None:
    with Path(path).open("ab") as stream:
        stream.write(data.encode("utf-8"))


def publish_matrix(matrix: Matrix, environment: Mapping[str, str]) -> None:
    output = environment.get("GITHUB_OUTPUT")
    if not output:
        raise ValueError("GITHUB_OUTPUT is required to publish the Unity test matrix.")
    append_text(
        output,
        "".join(
            f"{key}={value if isinstance(value, str) else json_line(value)}\n"
            for key, value in matrix.items()
        ),
    )
    summary = environment.get("GITHUB_STEP_SUMMARY")
    if summary:
        note = SKIPPED_SUMMARY if matrix.get("unity-required") == "false" else SUMMARY
        append_text(summary, f"### Selected Unity coverage\n\n{json_line(matrix)}\n\n{note}")


def bridge_result(payload: object) -> Matrix | str:
    if not isinstance(payload, list):
        raise ValueError("Expected a matrix bridge request.")
    arguments = cast("list[object]", payload)
    match arguments:
        case ["resolve", versions, version, mode, acceptance]:
            return resolve_test_matrix(versions, version, mode, acceptance)
        case ["latest", versions]:
            return latest_version(versions)
        case ["compatibility", versions]:
            return resolve_compatibility_matrix(versions)
        case ["pull-request", versions, files]:
            if not isinstance(files, list):
                raise ValueError("Expected repository-relative paths")
            names = cast("list[object]", files)
            if not all(isinstance(file, str) for file in names):
                raise ValueError("Expected repository-relative paths")
            return resolve_pull_request_matrix(versions, cast("list[str]", names))
        case _:
            raise ValueError("Expected a matrix bridge request.")


def main(arguments: Sequence[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("--bridge", action="store_true", help=argparse.SUPPRESS)
    args = parser.parse_args(arguments)
    try:
        if args.bridge:
            print(json_line(bridge_result(json.load(sys.stdin.buffer))))
        else:
            manifest: object = json.loads(
                (ROOT / ".github/unity-versions.json").read_text(encoding="utf-8")
            )
            if not isinstance(manifest, dict):
                raise ValueError(INVALID_VERSIONS)
            versions = cast("dict[str, object]", manifest).get("all")
            matrix = select_matrix(versions, os.environ, ROOT)
            publish_matrix(matrix, os.environ)
    except (OSError, ValueError) as error:
        message = str(error) if args.bridge else f"[resolve-test-matrix] {error}"
        print(message, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
