"""Replay frozen task plans and exercise real Git, CLI and process boundaries."""

from __future__ import annotations

import json
import os
import shutil
import subprocess
import sys
import time
from functools import partial
from pathlib import Path
from typing import cast

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import agent_check
from check_runner import mapping, strings

ROOT = Path(__file__).resolve().parents[2]
CORPUS = mapping(
    cast(
        "object",
        json.loads(
            (ROOT / "scripts/tests/fixtures/agent-check-v1.json").read_text(encoding="utf-8")
        ),
    )
)
RAW_CASES = CORPUS["cases"]
assert isinstance(RAW_CASES, list)
CASES = [mapping(case) for case in cast("list[object]", RAW_CASES)]


@pytest.mark.parametrize("case", CASES)
def test_original_plan(case: dict[str, object]) -> None:
    tier = case["tier"]
    assert isinstance(tier, str)
    plan = agent_check.select(strings(case["files"]), tier)
    # Preserve the frozen plans apart from compiler reuse in the measured scopes.
    for command in plan["commands"]:
        if command[:4] == ["npm", "run", "typecheck:iterate", "--"] and command[4] in {
            "runtime",
            "editor",
            "tests",
            "editor-tests",
        }:
            assert command[5:6] == ["--server"]
            command.pop(5)
    assert plan == case["expected"]


@pytest.mark.parametrize(
    ("extra_file", "exists", "scope_links"),
    [
        ("docs/guide.md.meta", True, True),
        (".llm/skill-splits.json", True, True),
        ("docs/previous.md", False, False),
        ("docs/screenshot.png", False, False),
        ("scripts/helper.py", True, False),
    ],
)
def test_iterate_link_scope_for_documentation_changes(
    tmp_path: Path, extra_file: str, exists: bool, scope_links: bool
) -> None:
    (tmp_path / "scripts").mkdir()
    shutil.copyfile(
        ROOT / "scripts/contracts-checks.json",
        tmp_path / "scripts/contracts-checks.json",
    )
    guide = "docs/guide ü.md"
    (tmp_path / "docs").mkdir()
    (tmp_path / guide).write_text("# Guide\n", encoding="utf-8")
    if exists:
        extra_path = tmp_path / extra_file
        extra_path.parent.mkdir(parents=True, exist_ok=True)
        extra_path.write_text("fixture\n", encoding="utf-8")

    command = ["npm", "run", "lint:docs"]
    if scope_links:
        command.extend(["--", "--paths", f"./{guide}"])
    assert command in agent_check.select([guide, extra_file], "iterate", tmp_path)["commands"]
    assert command not in agent_check.select([guide, extra_file], "pr", tmp_path)["commands"]


@pytest.mark.parametrize("file", ["../outside", "/outside", "C:/outside", "a/./b", "", "a\0b"])
def test_invalid_paths(file: str) -> None:
    with pytest.raises(ValueError, match="repository-relative"):
        agent_check.select([file], "pr")


@pytest.mark.parametrize("args", [["--tier"], ["--base"], ["--files"], ["--base", "--plan"]])
def test_missing_cli_values(args: list[str]) -> None:
    with pytest.raises(ValueError, match="Missing"):
        agent_check.main(args)


def test_invalid_tier_and_reuse() -> None:
    with pytest.raises(ValueError, match="Unknown validation tier"):
        agent_check.select([], "bad")
    with pytest.raises(ValueError, match="Unknown argument"):
        agent_check.main(["--reuse", "--plan", "--files", "docs/guide.md"])


def git(root: Path, *args: str) -> str:
    executable = shutil.which("git")
    assert executable is not None
    return subprocess.run(
        [executable, *args], cwd=root, check=True, capture_output=True, encoding="utf-8", timeout=30
    ).stdout


def initialize(root: Path) -> None:
    git(root, "init", "-q")
    git(root, "config", "user.name", "Test")
    git(root, "config", "user.email", "test@example.com")


def test_committed_renamed_deleted_untracked_unicode(tmp_path: Path) -> None:
    initialize(tmp_path)
    (tmp_path / "old.cs").write_text("old", encoding="utf-8")
    (tmp_path / "deleted.cs").touch()
    (tmp_path / "unstaged.cs").touch()
    git(tmp_path, "add", ".")
    git(tmp_path, "commit", "-qm", "common ancestor")
    (tmp_path / "base-only.cs").touch()
    git(tmp_path, "add", "base-only.cs")
    git(tmp_path, "commit", "-qm", "base")
    base = git(tmp_path, "rev-parse", "HEAD").strip()
    git(tmp_path, "checkout", "-q", "--detach", "HEAD^")
    git(tmp_path, "mv", "old.cs", "new.cs")
    git(tmp_path, "rm", "deleted.cs")
    git(tmp_path, "commit", "-qm", "rename")
    (tmp_path / "new.cs").unlink()
    (tmp_path / "unstaged.cs").unlink()
    (tmp_path / "staged.cs").touch()
    git(tmp_path, "add", "staged.cs")
    for name in ("untracked ü.cs", "\ue000.cs", "😀.cs"):
        (tmp_path / name).write_text("new", encoding="utf-8")
    assert agent_check.changed_files(base, tmp_path, committed_only=True) == [
        "deleted.cs",
        "new.cs",
        "old.cs",
    ]
    assert agent_check.changed_files(base, tmp_path) == [
        "deleted.cs",
        "new.cs",
        "old.cs",
        "staged.cs",
        "unstaged.cs",
        "untracked ü.cs",
        "😀.cs",
        "\ue000.cs",
    ]
    for invalid in ("", "--all", "nonexistent-revision"):
        with pytest.raises((ValueError, subprocess.CalledProcessError)):
            agent_check.changed_files(invalid, tmp_path)


def test_ignored_live_settings_and_short_circuit(tmp_path: Path) -> None:
    initialize(tmp_path)
    (tmp_path / ".gitignore").write_text("settings.txt\n", encoding="utf-8")
    git(tmp_path, "add", ".")
    git(tmp_path, "commit", "-qm", "base")
    settings = tmp_path / "settings.txt"
    command = [
        sys.executable,
        "-c",
        "from pathlib import Path; raise SystemExit(7 if Path('settings.txt').read_text() == 'bad' else 0)",
    ]
    settings.write_text("good", encoding="utf-8")
    assert agent_check.execute_checks([command], tmp_path) == 0
    settings.write_text("bad", encoding="utf-8")
    assert git(tmp_path, "diff", "HEAD", "--") == ""
    assert (
        agent_check.execute_checks(
            [command, [sys.executable, "-c", "from pathlib import Path; Path('wrong').touch()"]],
            tmp_path,
        )
        == 7
    )
    assert not (tmp_path / "wrong").exists()


def test_cli_and_legacy_foreign_directory(tmp_path: Path) -> None:
    node = shutil.which("node")
    assert node is not None
    args = ["--tier", "pr", "--plan", "--json", "--files", "docs/ü guide.md"]
    direct = subprocess.run(
        [sys.executable, str(ROOT / "scripts/agent_check.py"), *args],
        cwd=tmp_path,
        check=True,
        capture_output=True,
        encoding="utf-8",
        timeout=30,
    )
    legacy = subprocess.run(
        [node, str(ROOT / "scripts/agent-check.js"), *args],
        cwd=tmp_path,
        check=True,
        capture_output=True,
        encoding="utf-8",
        timeout=30,
    )
    assert json.loads(direct.stdout) == json.loads(legacy.stdout)
    assert json.loads(direct.stdout)["unity"] == "none"


def test_npm_uses_callers_entrypoint(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    node = shutil.which("node")
    assert node is not None
    script = tmp_path / "npm entry.js"
    script.write_text(
        "process.exit(process.argv[2] === 'literal argument' ? 0 : 9);", encoding="utf-8"
    )
    monkeypatch.setenv("npm_execpath", str(script))
    assert agent_check.execute_checks([["npm", "literal argument"]], tmp_path) == 0


@pytest.mark.parametrize("stdout", ["fragment", "line\n"])
def test_exported_main_preserves_child_output_and_status(tmp_path: Path, stdout: str) -> None:
    node = shutil.which("node")
    assert node is not None
    child = tmp_path / "npm-child.js"
    child.write_text(
        "process.stdout.write("
        + json.dumps(stdout)
        + ");process.stderr.write('child diagnostic');process.exit(7);",
        encoding="utf-8",
    )
    result = subprocess.run(
        [
            node,
            "-e",
            "const {main}=require(process.argv[1]);process.exitCode=main(['--tier','iterate','--files','docs/guide.md']);",
            str(ROOT / "scripts/agent-check.js"),
        ],
        cwd=tmp_path,
        env={**os.environ, "npm_execpath": str(child), "AGENT_CHECK_NO_FAST_PATH": "1"},
        capture_output=True,
        check=False,
        timeout=30,
    )
    assert result.returncode == 7, result.stderr
    assert stdout.encode() in result.stdout
    assert b"child diagnostic" in result.stderr


def test_legacy_test_launcher_reaches_selected_control() -> None:
    node = shutil.which("node")
    assert node is not None
    result = subprocess.run(
        [
            node,
            str(ROOT / "scripts/tests/test-agent-check.js"),
            "-k",
            "test_invalid_tier_and_reuse",
        ],
        cwd=ROOT,
        check=False,
        capture_output=True,
        encoding="utf-8",
        timeout=60,
    )
    assert result.returncode == 0, result.stdout + result.stderr
    assert "1 passed" in result.stdout


@pytest.mark.parametrize("commands", [[[]], [[""]], [[" "]]])
def test_invalid_commands_fail_before_execution(commands: list[list[str]], tmp_path: Path) -> None:
    with pytest.raises(ValueError, match="nonempty command"):
        agent_check.execute_checks(commands, tmp_path)


def test_registry_failure_is_visible(
    monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    import check_registries

    def fail(_base: str, *, committed_only: bool) -> list[str]:
        assert not committed_only
        raise ValueError("Affected inventory failed: missing revision")

    monkeypatch.setattr(agent_check, "changed_files", fail)
    assert check_registries.main(["lint", "--base", "invalid", "--list"]) == 1
    assert "Affected inventory failed" in capsys.readouterr().err


@pytest.mark.parametrize(("registry", "total"), [("lint", 3), ("contracts", 4)])
def test_pull_request_shards_ignore_runner_files(
    registry: str,
    total: int,
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    import check_registries

    initialize(tmp_path)
    git(tmp_path, "commit", "--allow-empty", "-qm", "base")
    base = git(tmp_path, "rev-parse", "HEAD").strip()
    reports = (
        "Tests/PerformanceEvidence/baseline-tests-performance.md",
        "perf-results/perf-deltas.json",
    )
    for report in reports:
        (tmp_path / report).parent.mkdir(parents=True)
        (tmp_path / report).touch()
    git(tmp_path, "add", *reports)
    git(tmp_path, "commit", "-qm", "report")
    monkeypatch.setattr(
        agent_check, "changed_files", partial(agent_check.changed_files, cwd=tmp_path)
    )
    monkeypatch.setenv("GITHUB_EVENT_NAME", "pull_request")
    monkeypatch.setenv("AGENT_CHECK_BASE", base)
    args = [registry, "--direct", "--list"]
    if registry == "contracts":
        args.append("--include-hook-regressions")

    def listed(*options: str) -> list[str]:
        assert check_registries.main([*args, *options]) == 0
        return capsys.readouterr().out.splitlines()

    expected = listed("--files", *reports)
    required = "benchmark-tables" if registry == "lint" else "perf-tools"
    assert required in expected
    shards: list[str] = []
    for index in range(total):
        if index == 2:
            (tmp_path / "yamllint-output").touch()
        shards.extend(listed("--ci", "--shard", f"{index}/{total}"))
    assert shards.count(required) == 1
    assert sorted(shards) == sorted(expected)
    assert listed("--ci") == expected
    assert set(expected) < set(listed("--base", base))
    git(tmp_path, "add", "yamllint-output")
    git(tmp_path, "commit", "-qm", "unknown input")
    assert listed("--ci") == listed()


def test_native_cli_shallow_clone(tmp_path: Path) -> None:
    initialize(tmp_path)
    (tmp_path / ".gitignore").write_text(".venv/\n__pycache__/\n", encoding="utf-8")
    sources = [
        "scripts/agent-check.js",
        "scripts/agent_check.py",
        "scripts/check_registries.py",
        "scripts/check_runner.py",
        "scripts/cli_encoding.py",
        "scripts/unity/resolve-test-matrix.js",
        "scripts/unity/resolve_test_matrix.py",
        "scripts/unity/stage_unitypackage.py",
        "scripts/python~/pyproject.toml",
        "scripts/python~/uv.lock",
        ".github/unity-versions.json",
    ]
    for source in sources:
        destination = tmp_path / source
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / source, destination)
    git(tmp_path, "add", ".")
    git(tmp_path, "commit", "-qm", "base")
    base = git(tmp_path, "rev-parse", "HEAD").strip()
    (tmp_path / "Runtime").mkdir()
    (tmp_path / "Runtime/Calculation.cs").write_text("class Calculation {}", encoding="utf-8")
    git(tmp_path, "add", ".")
    git(tmp_path, "commit", "-qm", "task")
    checkout = tmp_path / "checkout"
    git(tmp_path, "clone", "--quiet", "--no-local", "--depth", "2", str(tmp_path), str(checkout))
    assert (checkout / ".git/shallow").is_file()
    output = tmp_path / "outputs"
    environment = {
        **os.environ,
        "GITHUB_EVENT_NAME": "pull_request",
        "AGENT_CHECK_BASE": base,
        "GITHUB_OUTPUT": str(output),
        "GITHUB_STEP_SUMMARY": "",
    }
    node = shutil.which("node")
    assert node is not None
    command = [node, str(checkout / "scripts/unity/resolve-test-matrix.js")]
    result = subprocess.run(
        command, env=environment, check=False, capture_output=True, encoding="utf-8", timeout=60
    )
    assert result.returncode == 0, result.stderr
    published = dict(line.split("=", 1) for line in output.read_text(encoding="utf-8").splitlines())
    assert json.loads(published["test-modes"]) == ["editmode", "playmode"]
    canonical = json.loads((ROOT / ".github/unity-versions.json").read_text(encoding="utf-8"))[
        "all"
    ]
    assert json.loads(published["unity-versions"]) == [canonical[-1]]
    assert json.loads(published["unity-exclusions"]) == [
        {"unity-version": version} for version in canonical[:-1]
    ]
    environment["AGENT_CHECK_BASE"] = ""
    result = subprocess.run(
        command, env=environment, check=False, capture_output=True, encoding="utf-8", timeout=60
    )
    assert result.returncode != 0
    assert "immutable PR base" in result.stderr


def test_locked_environment_python_only_trusts_the_project_environment(
    monkeypatch: pytest.MonkeyPatch, tmp_path: Path
) -> None:
    assert agent_check.locked_environment_python() in (None, sys.executable)
    monkeypatch.setattr(sys, "prefix", str(tmp_path))
    assert agent_check.locked_environment_python() is None


@pytest.mark.parametrize(
    ("script", "expected"),
    [
        pytest.param(
            "uv run --quiet --project scripts/python~ --locked --no-dev python "
            "scripts/lint_doc_links.py",
            "scripts/lint_doc_links.py",
            id="quiet-locked",
        ),
        pytest.param(
            "uv run --project scripts/python~ --locked --no-dev python scripts/lint_doc_links.py",
            "scripts/lint_doc_links.py",
            id="plain",
        ),
        pytest.param(
            "uv run --project scripts/python~ --locked --no-dev python scripts/python~/check.py",
            "scripts/python~/check.py",
            id="nested-path",
        ),
        pytest.param(
            "uv run --project scripts/python~ --locked python scripts/lint_doc_links.py",
            None,
            id="locked-without-no-dev",
        ),
        pytest.param(
            "uv run --project scripts/python~ --no-dev python scripts/lint_doc_links.py",
            None,
            id="no-dev-without-locked",
        ),
        pytest.param(
            "uv run --project scripts/python~ python scripts/lint_doc_links.py",
            None,
            id="neither-flag",
        ),
        pytest.param(
            "uv run --quiet --project scripts/python~ --locked --no-dev --group documentation "
            "python scripts/lint_doc_links.py",
            None,
            id="dependency-group",
        ),
        pytest.param(
            "uv run --with extra --project scripts/python~ --locked --no-dev python "
            "scripts/lint_doc_links.py",
            None,
            id="with-extra",
        ),
        pytest.param(
            "uv run --project scripts/python~ --locked --no-dev python scripts/absent.py",
            None,
            id="missing-script",
        ),
        pytest.param(
            "uv run --project scripts/python~ --locked --no-dev python scripts/lint_doc_links.py "
            "--verbose",
            None,
            id="trailing-argument",
        ),
        pytest.param(
            "pwsh -NoProfile -File scripts/agent-preflight.ps1",
            None,
            id="powershell",
        ),
        pytest.param(
            "node scripts/run-contract-tests.js --only yaml-controls",
            None,
            id="node",
        ),
    ],
)
def test_python_script_marker_only_accepts_a_plain_locked_uv_python_call(
    script: str, expected: str | None
) -> None:
    assert agent_check.python_script_marker(script) == expected


@pytest.mark.parametrize(
    ("command", "expected"),
    [
        pytest.param(
            ["npm", "run", "lint:docs", "--", "--paths", "./docs/index.md"],
            ["python", "scripts/lint_doc_links.py", "--paths", "./docs/index.md"],
            id="docs",
        ),
        pytest.param(
            ["npm", "run", "typecheck:iterate", "--", "runtime", "--server"],
            ["python", "scripts/typecheck_iterate.py", "runtime", "--server"],
            id="runtime",
        ),
        pytest.param(
            ["npm", "run", "format:md"],
            None,
            id="quoted-glob",
        ),
        pytest.param(["npm", "run", "test:lint-linq"], None, id="no-python-script"),
        pytest.param(["pwsh", "-NoProfile", "-File", "preflight.ps1"], None, id="not-npm"),
        pytest.param(["npm", "run", "lint:docs", "--silent"], None, id="npm-option"),
        pytest.param(["npm", "run"], None, id="short"),
        pytest.param(["npm", "run", "absent:script"], None, id="unknown-script"),
    ],
)
def test_direct_python_command_resolves_only_npm_wrapped_python_scripts(
    command: list[str], expected: list[str] | None
) -> None:
    scripts = agent_check.package_scripts()
    assert agent_check.direct_python_command(command, scripts, "python") == expected


def test_prefer_locked_environment_keeps_unresolvable_commands(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    commands = [
        ["npm", "run", "lint:docs", "--", "--paths", "./docs/index.md"],
        ["pwsh", "-NoProfile", "-File", "scripts/agent-preflight.ps1", "-Paths", "a.cs"],
    ]
    assert agent_check.prefer_locked_environment(commands, python="python") == [
        ["python", "scripts/lint_doc_links.py", "--paths", "./docs/index.md"],
        commands[1],
    ]
    monkeypatch.setattr(agent_check, "locked_environment_python", lambda: None)
    assert agent_check.prefer_locked_environment(commands) == commands


def test_prefer_locked_environment_only_rewrites_its_own_checkout(tmp_path: Path) -> None:
    commands = [["npm", "run", "lint:docs", "--", "--paths", "./docs/index.md"]]
    assert agent_check.prefer_locked_environment(commands, python="python", cwd=tmp_path) == (
        commands
    )
    assert agent_check.prefer_locked_environment(
        commands, python="python", cwd=agent_check.ROOT
    ) == [["python", "scripts/lint_doc_links.py", "--paths", "./docs/index.md"]]


@pytest.mark.parametrize(("plan", "status"), [(False, 0), (False, 7), (True, 0)])
def test_phase_timing_receipt(
    plan: bool, status: int, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    ticks = iter([2.0, 2.25, 2.75, 4.75])
    monkeypatch.setattr(time, "monotonic", lambda: next(ticks))

    def inventory(base: str) -> list[str]:
        assert base == "origin/main"
        return ["docs/guide.md"]

    monkeypatch.setattr(agent_check, "changed_files", inventory)
    calls: list[list[list[str]]] = []

    def run(commands: list[list[str]], *, capture_output: bool) -> int:
        assert not capture_output
        calls.append(commands)
        return status

    monkeypatch.setattr(agent_check, "execute_checks", run)
    args = ["--tier", "iterate", "--json", "--timings"]
    assert agent_check.main(args + (["--plan"] if plan else [])) == status
    selected, timing = [json.loads(line) for line in capsys.readouterr().out.splitlines()]
    assert calls == ([] if plan else [selected["commands"]])
    assert timing == {
        "tier": "iterate",
        "discoverySeconds": 0.25,
        "selectionSeconds": 0.5,
        "reportAndRunSeconds": 2.0,
        "executed": not plan,
        "exitCode": status,
    }
