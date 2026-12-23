"""Select task validation without starting native Unity work."""

from __future__ import annotations

import contextlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from typing import TypedDict, cast

from check_registries import affected_checks, checks_for
from check_runner import mapping, strings
from cli_encoding import configure_output

ROOT = Path(__file__).resolve().parents[1]
LOCKED_ENVIRONMENT = ROOT / "scripts" / "python~" / ".venv"
UV_PREFIX_FLAGS = frozenset(("--quiet", "--locked", "--no-dev"))


def locked_environment_python() -> str | None:
    """Return this interpreter when it is the project's locked script environment.

    A check registered as `uv run --project scripts/python~ --locked --no-dev python <script>`
    pays npm, uv, and a second interpreter startup for a script this process can run directly.
    Only the interpreter that already owns the locked environment may skip that indirection; a
    stray system interpreter must keep the uv path so imports still resolve (#1332).
    """
    try:
        return (
            sys.executable if Path(sys.prefix).resolve() == LOCKED_ENVIRONMENT.resolve() else None
        )
    except OSError:
        return None


def python_script_marker(script: str) -> str | None:
    """Return the script path when an npm script is a plain locked uv Python invocation."""
    parts = script.split()
    if len(parts) < 4 or parts[0] != "uv" or parts[1] != "run":
        return None
    index = 2
    project = False
    required_flags: set[str] = set()
    while index < len(parts) and parts[index].startswith("-"):
        flag = parts[index]
        if flag == "--project":
            if index + 1 >= len(parts) or parts[index + 1] != "scripts/python~":
                return None
            project = True
            index += 2
            continue
        if flag not in UV_PREFIX_FLAGS:
            return None
        required_flags.add(flag)
        index += 1
    # A script registered without --locked/--no-dev relies on uv to sync exactly the environment
    # it needs (lint:python needs the dev group); running it in this process's --no-dev
    # environment would not be the registered command.
    if not project or not {"--locked", "--no-dev"} <= required_flags:
        return None
    if index + 1 >= len(parts) or parts[index] != "python":
        return None
    script_path = parts[index + 1]
    if len(parts) != index + 2 or not script_path.endswith(".py"):
        return None
    if not (ROOT / script_path).is_file():
        return None
    return script_path


def package_scripts(root: Path = ROOT) -> dict[str, str]:
    data = cast("object", json.loads((root / "package.json").read_text(encoding="utf-8")))
    scripts = mapping(mapping(data)["scripts"])
    return {name: value for name, value in scripts.items() if isinstance(value, str)}


def direct_python_command(
    command: list[str], scripts: dict[str, str], python: str
) -> list[str] | None:
    if len(command) < 3 or command[0] != "npm" or command[1] != "run":
        return None
    script = scripts.get(command[2])
    if script is None:
        return None
    marker = python_script_marker(script)
    if marker is None:
        return None
    rest = command[3:]
    if rest and rest[0] != "--":
        # An npm option such as --silent belongs to npm; forwarding it to the script would
        # change the checked command.
        return None
    if rest:
        rest = rest[1:]
    return [python, marker, *rest]


def prefer_locked_environment(
    commands: list[list[str]], python: str | None = None, cwd: Path = ROOT
) -> list[list[str]]:
    """Resolve npm-wrapped Python checks to the locked interpreter when this process owns it.

    Only the checkout this module lives in is rewritten: another root's package script names a
    different file, and running this checkout's script under that root would run the wrong code.
    `AGENT_CHECK_NO_FAST_PATH=1` keeps the registered npm commands for diagnosis.
    """
    if os.environ.get("AGENT_CHECK_NO_FAST_PATH") == "1":
        return commands
    try:
        if Path(cwd).resolve() != ROOT.resolve():
            return commands
    except OSError:
        return commands
    interpreter = python or locked_environment_python()
    if interpreter is None:
        return commands
    scripts = package_scripts()
    return [
        resolved if (resolved := direct_python_command(command, scripts, interpreter)) else command
        for command in commands
    ]


class Reason(TypedDict):
    file: str
    coverage: str
    reason: str


class Selection(TypedDict):
    tier: str
    status: str
    files: list[str]
    unity: str
    reasons: list[Reason]
    commands: list[list[str]]
    nativeExecution: str
    omitted: list[str]


def changed_files(base: str, cwd: Path = ROOT, *, committed_only: bool = False) -> list[str]:
    if not base or base.startswith("-"):
        raise ValueError("An explicit base revision is required")
    git = shutil.which("git")
    if git is None:
        raise ValueError("Git is required")

    def query(arguments: list[str]) -> str:
        try:
            return subprocess.run(  # noqa: S603 - read-only Git argument vectors.
                [git, *arguments],
                cwd=cwd,
                check=True,
                capture_output=True,
                encoding="utf-8",
                timeout=60,
            ).stdout
        except subprocess.CalledProcessError as error:
            raise ValueError(f"Affected inventory failed: {error.stderr.strip()}") from error
        except subprocess.TimeoutExpired as error:
            raise ValueError("Affected inventory timed out") from error

    revision = query(["rev-parse", "--verify", f"{base}^{{commit}}"]).strip()
    committed = ["diff", "--name-only", "--no-renames", "-z", f"{revision}...HEAD", "--"]
    if committed_only:
        inventories = [query(committed)]
    else:
        commands = [
            committed,
            ["diff", "--name-only", "--no-renames", "-z", "HEAD", "--"],
            ["ls-files", "--others", "--exclude-standard", "-z"],
        ]
        # Overlap the read-only working tree scans on shared filesystems.
        with ThreadPoolExecutor(max_workers=len(commands)) as executor:
            inventories = list(executor.map(query, commands))
    return sorted(
        {file for inventory in inventories for file in inventory.split("\0") if file},
        key=lambda file: file.encode("utf-16-be", errors="surrogatepass"),
    )


def select(files: list[str], tier: str, root: Path = ROOT) -> Selection:
    if tier not in {"iterate", "pr", "full"}:
        raise ValueError("Unknown validation tier")
    normalized = [file.replace("\\", "/").removeprefix("./") for file in files]
    if any(
        not file
        or file.startswith("/")
        or any(part in {"..", "."} for part in file.split("/"))
        or re.match(r"^[A-Za-z]:", file)
        or "\0" in file
        for file in normalized
    ):
        raise ValueError("Expected repository-relative paths")
    files = sorted(
        set(normalized), key=lambda file: file.encode("utf-16-be", errors="surrogatepass")
    )
    unity = "full" if tier == "full" else "none"
    reasons: list[Reason] = []
    for file in files:
        docs = (
            bool(re.search(r"\.(md|png|jpg|jpeg|svg)(\.meta)?$", file))
            if file.startswith(("docs/", ".llm/", ".agents/"))
            else bool(re.fullmatch(r"(README|CHANGELOG|CONTRIBUTING|AGENTS)\.md", file))
        )
        code = bool(re.match(r"^(Runtime|Editor|Tests)/.*\.cs$", file))
        risk = bool(
            re.search(
                r"serial|thread|pool|buffer|singleton|lifecycle|odin|integrations",
                file,
                re.I,
            )
        )
        coverage = "none" if docs else "latest" if code and not risk else "full"
        if coverage == "full" or (coverage == "latest" and unity == "none"):
            unity = coverage
        reasons.append(
            {
                "file": file,
                "coverage": coverage,
                "reason": {
                    "none": "documentation or instructions",
                    "latest": "ordinary C#",
                    "full": "compatibility-sensitive or unknown input",
                }[coverage],
            }
        )

    def npm(name: str) -> list[str]:
        return ["npm", "run", name]

    def tooling(file: str) -> bool:
        return file.startswith(
            (
                "scripts/",
                ".github/",
                ".githooks/",
                ".devcontainer/",
                ".llm/",
                ".agents/",
            )
        ) or file in {"package.json", "cspell.json"}

    compiler = tier == "full" or any(
        file.startswith(("Runtime/", "Editor/", "Tests/", "Generator~/", "Samples~/", "Styles/"))
        or re.match(r"^scripts/(typecheck|verify-shipped-analyzers)", file)
        or (not tooling(file) and not re.search(r"\.(md|png|jpg|svg)(\.meta)?$", file))
        for file in files
    )
    commands: list[list[str]] = []
    if tier == "full":
        commands = [
            npm(name)
            for name in (
                "lint:repo",
                "validate:tests",
                "typecheck:unity",
                "typecheck:controls",
            )
        ]
    elif files:
        preflight = [
            "pwsh",
            "-NoProfile",
            "-File",
            "scripts/agent-preflight.ps1",
            "-Paths",
            *files,
        ]
        if tier == "pr":
            commands.append(preflight)
        if compiler:
            if tier == "pr":
                commands.append(npm("typecheck:unity"))
            else:
                scopes: dict[str, None] = {}
                for file in files:
                    if file.startswith("Tests/Editor/"):
                        scopes["editor-tests"] = None
                    elif file.startswith("Tests/Core/"):
                        scopes.update({"tests": None, "editor-tests": None})
                    elif file.startswith("Tests/Runtime/"):
                        scopes["tests"] = None
                    elif file.startswith("Editor/"):
                        scopes["editor"] = None
                    elif file.startswith("Runtime/Integrations/"):
                        scopes["integrations"] = None
                    elif file.startswith("Runtime/"):
                        scopes["runtime"] = None
                source_only = all(
                    re.match(r"^(Runtime|Editor|Tests)/.*\.cs(?:\.meta)?$", file) for file in files
                )
                if not scopes or (unity == "full" and not source_only):
                    commands.append(npm("typecheck:unity"))
                else:
                    fixtures = [file for file in files if file.endswith(".cs")]
                    fixture_only = (
                        bool(fixtures)
                        and all(
                            re.match(r"^Tests/(Runtime|Editor)/.*\.cs(?:\.meta)?$", file)
                            for file in files
                        )
                        and all((root / file).exists() for file in fixtures)
                    )
                    for scope in scopes:
                        command = ["npm", "run", "typecheck:iterate", "--", scope]
                        if scope in {"runtime", "editor", "tests", "editor-tests"}:
                            command.append("--server")
                        prefix = "Tests/Runtime/" if scope == "tests" else "Tests/Editor/"
                        scoped = (
                            [file for file in fixtures if file.startswith(prefix)]
                            if fixture_only
                            else []
                        )
                        if scoped:
                            command.extend(["--files", *scoped])
                        commands.append(command)
        if tier == "pr":
            commands.extend(
                ["npm", "run", name, "--", "--files", *files]
                for name in ("lint:repo", "validate:tests")
            )
        else:
            markdown_files = [file for file in files if file.endswith(".md")]
            if markdown_files:
                link_check = npm("lint:docs")
                if all(
                    (file.endswith((".md", ".md.meta")) or file == ".llm/skill-splits.json")
                    and (root / file).is_file()
                    and not (root / file).is_symlink()
                    for file in files
                ):
                    link_check.extend(["--", "--paths", *(f"./{file}" for file in markdown_files)])
                commands.append(link_check)
            controls = affected_checks(
                checks_for("contracts", root=root), files, direct_inputs_only=True
            )
            if controls:
                commands.append(
                    [
                        "node",
                        "scripts/run-contract-tests.js",
                        "--only",
                        ",".join(check.id for check in controls),
                    ]
                )
        if not commands:
            commands.append(preflight)
    return {
        "tier": tier,
        "status": "selected" if commands else "not-applicable",
        "files": files,
        "unity": unity,
        "reasons": reasons,
        "commands": commands,
        "nativeExecution": "not performed by this runner; use the real Unity fixture runner or CI",
        "omitted": []
        if tier == "full"
        else [
            "unaffected checks",
            *(
                [
                    "publication preflight; run tier pr before publication",
                    "unselected contract suites; retain the task's focused behavior witness",
                ]
                if tier == "iterate"
                else []
            ),
            "full native compatibility matrix unless escalated",
        ],
    }


def execute_checks(
    commands: list[list[str]], cwd: Path = ROOT, *, capture_output: bool = False
) -> int:
    if any(not command or not command[0].strip() for command in commands):
        raise ValueError("Expected nonempty command argument vectors")
    commands = prefer_locked_environment(commands, cwd=cwd)
    for command in commands:
        started = time.monotonic()
        argv = command
        npm_path = os.environ.get("npm_execpath")  # noqa: SIM112 - npm defines this lowercase key.
        if command[0] == "npm" and npm_path:
            node = shutil.which("node")
            if node is None:
                raise ValueError("Node is required to run npm")
            argv = [node, npm_path, *command[1:]]
        elif executable := shutil.which(command[0]):
            argv = [executable, *command[1:]]
        if capture_output:
            result = subprocess.run(  # noqa: S603 - selected validation commands captured for the JSON bridge.
                argv, cwd=cwd, check=False, capture_output=True
            )
            sys.stdout.write(result.stdout.decode("utf-8", errors="replace"))
            sys.stderr.write(result.stderr.decode("utf-8", errors="replace"))
            sys.stderr.flush()
        else:
            result = subprocess.run(argv, cwd=cwd, check=False)  # noqa: S603 - selected validation commands inherit live settings.
        print(
            json.dumps(
                {
                    "command": command,
                    "status": result.returncode if result.returncode >= 0 else None,
                    "signal": -result.returncode if result.returncode < 0 else None,
                    "seconds": time.monotonic() - started,
                }
            ),
            flush=True,
        )
        if result.returncode:
            return result.returncode if result.returncode > 0 else 1
    return 0


def main(arguments: list[str], *, capture_output: bool = False) -> int:
    tier = "iterate"
    base = "origin/main"
    plan = False
    compact = False
    timings = False
    files: list[str] = []
    arguments = list(arguments)
    while arguments:
        argument = arguments.pop(0)
        if argument in {"--tier", "--base"}:
            if not arguments or arguments[0].startswith("--"):
                raise ValueError(f"Missing value for {argument}")
            value = arguments.pop(0)
            if argument == "--tier":
                tier = value
            else:
                base = value
        elif argument == "--plan":
            plan = True
        elif argument == "--json":
            compact = True
        elif argument == "--timings":
            timings = True
        elif argument == "--files":
            if not arguments or arguments[0].startswith("--"):
                raise ValueError("Missing paths for --files")
            while arguments and not arguments[0].startswith("--"):
                files.append(arguments.pop(0))
        else:
            raise ValueError(f"Unknown argument: {argument}")
    started = time.monotonic()
    inventory = files or changed_files(base)
    discovered = time.monotonic()
    selection = select(inventory, tier)
    selected = time.monotonic()
    print(json.dumps(selection, indent=None if compact else 2), flush=True)
    execute = not plan and selection["status"] != "not-applicable"
    status = execute_checks(selection["commands"], capture_output=capture_output) if execute else 0
    if timings:
        print(
            json.dumps(
                {
                    "tier": tier,
                    "discoverySeconds": discovered - started,
                    "selectionSeconds": selected - discovered,
                    "reportAndRunSeconds": time.monotonic() - selected,
                    "executed": execute,
                    "exitCode": status,
                }
            ),
            flush=True,
        )
    return status


def bridge() -> int:
    request = mapping(cast("object", json.load(sys.stdin)))
    operation = request.get("operation")
    cwd = request.get("cwd", str(ROOT))
    if not isinstance(cwd, str):
        raise ValueError("Expected cwd string")
    if operation == "select":
        tier = request.get("tier")
        if not isinstance(tier, str):
            raise ValueError("Expected tier string")
        value: object = select(strings(request.get("files")), tier)
    elif operation == "changedFiles":
        base = request.get("base")
        if not isinstance(base, str):
            raise ValueError("An explicit base revision is required")
        value = changed_files(base, Path(cwd))
    elif operation == "executeChecks":
        commands = request.get("commands")
        if not isinstance(commands, list):
            raise ValueError("Expected commands")
        return execute_checks(
            [strings(command) for command in cast("list[object]", commands)], Path(cwd)
        )
    elif operation == "main":
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            value = main(strings(request.get("args")), capture_output=True)
        print(json.dumps({"value": value, "output": output.getvalue()}))
        return 0
    else:
        raise ValueError("Unknown bridge operation")
    print(json.dumps({"value": value}))
    return 0


if __name__ == "__main__":
    configure_output()
    try:
        raise SystemExit(bridge() if sys.argv[1:] == ["--bridge"] else main(sys.argv[1:]))
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        print(error, file=sys.stderr)
        raise SystemExit(1) from error
