"""Preserve check selection, failure gates, and native CLI behavior during migration."""

from __future__ import annotations

import json
import os
import subprocess
import sys
from dataclasses import asdict
from pathlib import Path
from typing import Literal

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import check_runner
from check_registries import (
    LINT_CHECK_SHARD,
    LINT_SHARD_JOBS,
    ROOT,
    checks_for,
    lint_check_seconds,
    lint_shard,
    load_checks,
    main,
)

COORDINATOR_CHECKS = tuple(f"unity-mode-coordinator-{index}" for index in range(3))


def write_registry(root: Path, name: str, checks: object) -> None:
    destination = root / "scripts" / f"{name}-checks.json"
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(json.dumps(checks), encoding="utf-8")


def entry(identifier: str = "subject", command: str = "exit 0") -> dict[str, str]:
    return {"id": identifier, "name": "Subject", "run": command}


@pytest.mark.parametrize("registry", ["lint", "contracts"])
def test_cli_lists_exact_order_without_a_node_process(
    registry: Literal["lint", "contracts"], tmp_path: Path
) -> None:
    result = subprocess.run(
        [sys.executable, str(ROOT / "scripts/check_registries.py"), registry, "--list"],
        cwd=tmp_path,
        capture_output=True,
        text=True,
        check=False,
        timeout=20,
    )
    assert result.returncode == 0, result.stderr
    assert result.stdout.splitlines() == [check.id for check in checks_for(registry)]
    assert '{"kind"' not in result.stdout


@pytest.mark.parametrize("registry", ["lint", "contracts"])
@pytest.mark.parametrize("direct", [False, True])
def test_direct_selection_retains_every_check_and_policy(
    registry: Literal["lint", "contracts"], direct: bool
) -> None:
    original = checks_for(registry)
    selected = checks_for(registry, direct=direct)
    assert len(original) == len(selected) > 0
    scripts = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))["scripts"]
    for before, after in zip(original, selected, strict=True):
        assert asdict(before) | {"run": after.run} == asdict(after)
        expected = (
            scripts[before.run[8:]] if direct and before.run.startswith("npm run ") else before.run
        )
        assert after.run == expected


def test_unity_mode_coordinator_bounds_pytest_workers_for_local_and_ci() -> None:
    scripts = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))["scripts"]
    assert scripts["test:unity-modes"] == (
        "uv run --project scripts/python~ --locked --group parallel-tests pytest "
        "-n 2 --max-worker-restart=0 scripts/tests/test_ci_modes.py "
        "scripts/tests/test_editmode_shards.py -q"
    )
    checks = {check.id: check for check in load_checks("lint")}
    for index, identifier in enumerate(COORDINATOR_CHECKS):
        assert checks[identifier].run == (
            "uv run --project scripts/python~ --locked --group parallel-tests pytest "
            "-n 2 --max-worker-restart=0 scripts/tests/test_ci_modes.py "
            f"scripts/tests/test_editmode_shards.py --coordinator-shard {index}/3 -q"
        )


def collect_coordinator_nodes(*arguments: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [
            sys.executable,
            "-m",
            "pytest",
            "--collect-only",
            "-q",
            "scripts/tests/test_ci_modes.py",
            "scripts/tests/test_editmode_shards.py",
            *arguments,
        ],
        cwd=ROOT,
        capture_output=True,
        text=True,
        check=False,
        timeout=60,
    )


def collected_coordinator_nodes(result: subprocess.CompletedProcess[str]) -> list[str]:
    assert result.returncode == 0, result.stderr
    return [
        line.strip()
        for line in result.stdout.splitlines()
        if line.startswith(
            (
                "scripts/tests/test_ci_modes.py::",
                "scripts/tests/test_editmode_shards.py::",
            )
        )
    ]


def test_coordinator_shards_partition_full_collection_disjointly() -> None:
    unsharded = collected_coordinator_nodes(collect_coordinator_nodes())
    assert unsharded
    shards = [
        collected_coordinator_nodes(collect_coordinator_nodes("--coordinator-shard", f"{index}/3"))
        for index in range(3)
    ]
    expected = sorted(unsharded)
    for index, nodes in enumerate(shards):
        assert nodes == expected[index::3]
    flattened = [node for nodes in shards for node in nodes]
    assert sorted(flattened) == expected
    assert len(flattened) == len(set(flattened)) == len(expected)
    sizes = [len(nodes) for nodes in shards]
    assert max(sizes) - min(sizes) <= 1


@pytest.mark.parametrize("value", ["", "1", "one/three", "3/3", "0/0", "1/2/3"])
def test_invalid_coordinator_shard_option_fails_closed(value: str) -> None:
    result = collect_coordinator_nodes("--coordinator-shard", value)
    output = result.stdout + result.stderr
    assert result.returncode == 4, output
    assert "--coordinator-shard" in output
    assert "INDEX/TOTAL" in output


def test_hooks_precede_shared_checks_and_retain_exclusion_policy() -> None:
    checks = checks_for("contracts", include_hooks=True)
    assert checks == [*load_checks("hooks"), *load_checks("contracts")]
    assert len({check.id for check in checks}) == len(checks)
    assert all(check.exclusive for check in checks if check.id == "npm-package-changelog")
    completion = [check for check in checks if check.completion_pattern is not None]
    assert any(check.id == "unity-acceptance-runner" for check in completion)


@pytest.mark.parametrize(
    "contents",
    [
        [],
        [entry(), entry()],
        [entry("")],
        [entry(command=" ")],
        [entry() | {"name": ""}],
        {},
    ],
)
def test_rejects_empty_duplicate_or_invalid_registry(contents: object, tmp_path: Path) -> None:
    write_registry(tmp_path, "lint", contents)
    with pytest.raises(ValueError, match=r"[Cc]heck (registry|array)"):
        load_checks("lint", tmp_path)


def test_duplicate_ids_across_hook_and_contract_registries_are_rejected(
    tmp_path: Path,
) -> None:
    write_registry(tmp_path, "hooks", [entry()])
    write_registry(tmp_path, "contracts", [entry()])
    with pytest.raises(ValueError, match="duplicate"):
        checks_for("contracts", include_hooks=True, root=tmp_path)


@pytest.mark.parametrize("value", [None, 5, "", " "])
def test_missing_or_invalid_package_command_fails_closed(value: object, tmp_path: Path) -> None:
    write_registry(tmp_path, "contracts", [entry(command="npm run absent")])
    (tmp_path / "package.json").write_text(
        json.dumps({"scripts": {"absent": value}}), encoding="utf-8"
    )
    with pytest.raises(ValueError, match="No package script resolves"):
        checks_for("contracts", direct=True, root=tmp_path)


def test_non_npm_commands_survive_direct_selection(tmp_path: Path) -> None:
    write_registry(tmp_path, "lint", [entry(command="python subject.py --flag")])
    (tmp_path / "package.json").write_text('{"scripts": {}}', encoding="utf-8")
    assert checks_for("lint", direct=True, root=tmp_path)[0].run == "python subject.py --flag"


@pytest.mark.parametrize("arguments", [[], ["unknown"], ["lint", "--include-hook-regressions"]])
def test_invalid_cli_fails_closed(arguments: list[str], monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    assert main(arguments) == 1


@pytest.mark.parametrize("arguments", [["--only", "absent"], ["--jobs", "0"], ["--jobs", "nan"]])
def test_selection_errors_return_failure_without_running_checks(
    arguments: list[str],
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    assert main(["contracts", *arguments]) == 1
    assert "::error::" in capsys.readouterr().out


@pytest.mark.parametrize("field", [{"exclusive": "true"}, {"completionPatern": "done"}])
def test_misspelled_or_mistyped_safety_policy_fails_closed(
    field: dict[str, str], tmp_path: Path
) -> None:
    write_registry(tmp_path, "contracts", [entry() | field])
    with pytest.raises(ValueError, match=r"(configuration field|boolean)"):
        checks_for("contracts", root=tmp_path)


def test_affected_selection_keeps_dependencies_and_unclassified_checks(
    tmp_path: Path,
) -> None:
    from check_registries import affected_checks

    write_registry(
        tmp_path,
        "lint",
        [
            entry("docs") | {"inputs": ["docs/**"], "dependencies": ["control"]},
            entry("control") | {"inputs": ["scripts/**"]},
            entry("code") | {"inputs": ["Runtime/**"]},
            entry("unclassified"),
        ],
    )
    checks = load_checks("lint", tmp_path)
    assert [check.id for check in affected_checks(checks, ["docs/guide.md"])] == [
        "docs",
        "control",
        "unclassified",
    ]
    assert [check.id for check in affected_checks(checks, ["Runtime/Thing.cs"])] == [
        "code",
        "unclassified",
    ]
    assert affected_checks(checks, []) == []


@pytest.mark.parametrize(
    ("owned", "identifiers"),
    [
        ("scripts/lint-unsafe-code.js", ("unsafe-code-test",)),
        (
            "Generator~/WallstopStudios.UnityHelpers.SyntaxPolicy/Program.cs",
            ("unsafe-code-test",),
        ),
        ("scripts/unity/run_ci_modes.py", COORDINATOR_CHECKS),
        ("scripts/tests/test_editmode_shards.py", COORDINATOR_CHECKS),
        ("scripts/tests/test_ci_modes.py", COORDINATOR_CHECKS),
        ("scripts/tests/conftest.py", COORDINATOR_CHECKS),
    ],
)
def test_expensive_tooling_controls_follow_their_implementation_inputs(
    owned: str, identifiers: tuple[str, ...]
) -> None:
    from check_registries import affected_checks

    checks = load_checks("lint")
    excluded = {check.id for check in affected_checks(checks, ["scripts/run-oxfmt.js"])}
    assert set(identifiers).isdisjoint(excluded)
    for file in (owned, "package.json", "scripts/git-staging-helpers.ps1"):
        selected = {check.id for check in affected_checks(checks, [file])}
        assert set(identifiers) <= selected


@pytest.mark.parametrize(
    "file",
    [
        ".github/workflows/build-publish-devcontainer.yml",
        ".devcontainer/devcontainer.json",
    ],
)
def test_developer_configuration_inputs_keep_their_ci_gate(file: str) -> None:
    from check_registries import affected_checks

    assert "devcontainer-config" in {
        check.id for check in affected_checks(load_checks("lint"), [file])
    }


@pytest.mark.parametrize(
    ("registry", "file", "expected"),
    [
        ("contracts", "Runtime/Utils/RuntimeSingleton.cs", ("sync-script-contracts",)),
        (
            "contracts",
            "Tests/Runtime/Performance/CachePerformanceTests.cs",
            ("unity-workflow-matrix-contract",),
        ),
        ("contracts", "Tests/Runtime/Fixture.cs", ("lint-tests",)),
        (
            "contracts",
            "Tests/Runtime/Fixtures.asmdef",
            ("asmdef-discovery", "lint-typecheck-asmdef-references"),
        ),
        (
            "contracts",
            "Tests/Runtime/Serialization/ProtoBenchmarkCorpusIdentity.cs",
            ("wproto-corpus",),
        ),
        ("contracts", "Tests/Runtime/SingletonTests.cs", ("sync-script-contracts",)),
        (
            "contracts",
            "Runtime/WallstopStudios.UnityHelpers.asmdef",
            ("sync-script-contracts",),
        ),
        (
            "lint",
            ".oxfmtrc.json",
            ("format-md", "format-json", "format-js", "format-yaml"),
        ),
        (
            "lint",
            ".oxfmtrc.jsonc",
            ("format-md", "format-json", "format-js", "format-yaml"),
        ),
        (
            "lint",
            "oxfmt.config.ts",
            ("format-md", "format-json", "format-js", "format-yaml"),
        ),
        ("lint", "Runtime/Assembly.asmdef", ("format-json",)),
        ("lint", "Runtime/Assembly.asmref", ("format-json",)),
        ("lint", "Runtime/settings.jsonc", ("format-json",)),
        ("lint", "Runtime/plugin.jslib", ("format-js",)),
        ("lint", "docs/guide.markdown", ("format-md",)),
    ],
)
def test_shared_source_and_formatter_inputs_keep_their_controls(
    registry: str, file: str, expected: tuple[str, ...]
) -> None:
    from check_registries import affected_checks

    selected = {check.id for check in affected_checks(load_checks(registry), [file])}
    assert set(expected).issubset(selected)


def test_affected_selection_rejects_missing_dependencies_and_cycles(
    tmp_path: Path,
) -> None:
    from check_registries import affected_checks

    for checks in [
        [entry("a") | {"dependencies": ["absent"]}],
        [entry("a") | {"dependencies": ["b"]}, entry("b") | {"dependencies": ["a"]}],
    ]:
        write_registry(tmp_path, "lint", checks)
        with pytest.raises(ValueError, match="dependency"):
            affected_checks(load_checks("lint", tmp_path), ["docs/guide.md"])


@pytest.mark.parametrize(
    "pattern",
    [
        "docs/features/**",
        "docs/*/serialization/*.md",
        "docs/features/serialization/guide.?d",
        "docs/features/serialization/[g]uide.md",
    ],
)
def test_focused_selection_shares_patterns_and_dependencies(pattern: str) -> None:
    from check_registries import affected_checks

    checks = check_runner.read_checks(
        [
            entry("owner") | {"inputs": [pattern, "@tooling"], "dependencies": ["control"]},
            entry("control") | {"inputs": ["@tooling"]},
            entry("broad") | {"inputs": ["@tooling"]},
            entry("unscoped"),
        ]
    )
    assert [
        check.id
        for check in affected_checks(
            checks, ["docs/features/serialization/guide.md"], direct_inputs_only=True
        )
    ] == ["owner", "control"]
    assert affected_checks(checks, ["scripts/unowned.js"], direct_inputs_only=True) == []
    assert affected_checks(checks, ["unknown.config"], direct_inputs_only=True) == []


def test_focused_ids_cli_returns_owned_controls(
    capsys: pytest.CaptureFixture[str],
) -> None:
    assert (
        main(
            [
                "contracts",
                "--focused-ids",
                "--files",
                "docs/features/serialization/guide.md",
            ]
        )
        == 0
    )
    assert "wproto-annotations" in json.loads(capsys.readouterr().out)
    assert main(["contracts", "--focused-ids"]) == 1
    assert "requires --files" in capsys.readouterr().err


@pytest.mark.parametrize(
    ("paths", "focused"),
    [
        (["Tests/PerformanceEvidence/agent-iteration.md"], False),
        (["Tests/PerformanceEvidence/agent-ci-baseline.json"], False),
        (["docs/features/serialization/wallstop-proto-public-survey.md"], True),
        (
            [
                "Tests/PerformanceEvidence/agent-iteration.md",
                "docs/features/serialization/wallstop-proto-public-survey.md",
            ],
            True,
        ),
    ],
)
def test_wproto_documentation_retains_publication_controls(paths: list[str], focused: bool) -> None:
    from check_registries import affected_checks

    checks = load_checks("contracts")
    controls = {
        "wproto-annotations",
        "wproto-evidence",
        "run-wproto-evidence",
        "wproto-corpus",
        "frozen-files",
    }
    assert controls <= {check.id for check in affected_checks(checks, paths)}
    selected = {check.id for check in affected_checks(checks, paths, direct_inputs_only=True)}
    assert controls & selected == (controls if focused else set())


@pytest.mark.parametrize(
    "arguments", [[], ["contracts", "--focused-ids", "--files", "docs/guide.md"]]
)
def test_cli_restores_caller_output_protocol(
    arguments: list[str], monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    main(arguments)
    assert check_runner.OUTPUT_FORMAT == "json"


@pytest.mark.parametrize("ci", [False, True])
def test_affected_cli_delegates_base_inventory_to_shared_planner(
    monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str], ci: bool
) -> None:
    import agent_check

    def inventory(base: str, *, committed_only: bool) -> list[str]:
        assert committed_only == ci
        assert base == "origin/main"
        return ["docs/guide.md"]

    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    monkeypatch.setattr(agent_check, "changed_files", inventory)
    monkeypatch.setenv("GITHUB_EVENT_NAME", "pull_request")
    monkeypatch.setenv("AGENT_CHECK_BASE", "origin/main")
    assert main(["lint", "--list", *(["--ci"] if ci else ["--base", "origin/main"])]) == 0
    output = capsys.readouterr().out.splitlines()
    assert "doc-links" in output
    assert "doc-links-test" in output
    assert "csharp-naming" not in output


@pytest.mark.parametrize(
    "arguments",
    [
        ["lint", "--base"],
        ["lint", "--files"],
        ["lint", "--base", "main", "--files", "docs/a.md"],
    ],
)
def test_affected_cli_refuses_ambiguous_or_empty_inventory(
    arguments: list[str], monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    assert main(arguments) == 1


def test_known_documentation_without_relevant_suites_is_inapplicable(
    tmp_path: Path,
) -> None:
    from check_registries import affected_checks

    write_registry(tmp_path, "contracts", [entry("tool") | {"inputs": ["scripts/**"]}])
    checks = load_checks("contracts", tmp_path)
    assert affected_checks(checks, ["docs/guide.md"]) == []
    assert affected_checks(checks, ["unknown.config"]) == checks
    assert affected_checks(checks, ["docs/program.sh"]) == checks


def test_empty_affected_scope_cannot_hide_invalid_check_request(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    assert main(["contracts", "--only", "absent", "--files", "docs/guide.md"]) == 1


def test_ci_main_keeps_full_registry_even_with_stale_pr_base(
    monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    monkeypatch.setenv("GITHUB_EVENT_NAME", "push")
    monkeypatch.setenv("AGENT_CHECK_BASE", "not-a-real-revision")
    assert main(["lint", "--ci", "--list"]) == 0
    assert capsys.readouterr().out.splitlines() == [check.id for check in checks_for("lint")]


def test_ci_pr_requires_its_base(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(check_runner, "OUTPUT_FORMAT", "json")
    monkeypatch.setenv("GITHUB_EVENT_NAME", "pull_request")
    monkeypatch.delenv("AGENT_CHECK_BASE", raising=False)
    assert main(["lint", "--ci", "--list"]) == 1
    monkeypatch.setenv("AGENT_CHECK_BASE", "missing revision")
    assert main(["lint", "--ci", "--list"]) == 1
    assert main(["lint", "--ci", "--base", "HEAD"]) == 1
    assert main(["lint", "--ci", "--files", "docs/guide.md"]) == 1


@pytest.mark.parametrize(
    "changed_path",
    [None, "scripts/check_registries.py", "Runtime/Utils/RuntimeSingleton.cs"],
)
def test_contract_shards_cover_unsharded_ci_selection_once(
    changed_path: str | None,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    import agent_check

    monkeypatch.setenv("GITHUB_EVENT_NAME", "push" if changed_path is None else "pull_request")
    monkeypatch.setenv("AGENT_CHECK_BASE", "origin/main")

    def inventory(base: str, *, committed_only: bool) -> list[str]:
        assert committed_only
        assert base == "origin/main"
        assert changed_path is not None
        return [changed_path]

    monkeypatch.setattr(agent_check, "changed_files", inventory)
    args = ["contracts", "--include-hook-regressions", "--direct", "--ci", "--list"]
    assert main(args) == 0
    original = capsys.readouterr().out.splitlines()
    assert original
    shards: list[list[str]] = []
    for index in range(4):
        assert main([*args, "--shard", f"{index}/4"]) == 0
        shards.append(capsys.readouterr().out.splitlines())
    assert sorted(identifier for shard in shards for identifier in shard) == sorted(original)
    if changed_path is None:
        assert shards[0] == ["agent-preflight"]
        assert all(shards)
    if changed_path == "Runtime/Utils/RuntimeSingleton.cs":
        assert not shards[0]


@pytest.mark.parametrize(
    "options",
    [
        ["--shard"],
        ["--shard", "4/4"],
        ["--shard", "0/0"],
        ["--shard", "0/4", "--only", "agent-preflight"],
    ],
)
def test_malformed_contract_shard_fails_closed(
    options: list[str], capsys: pytest.CaptureFixture[str]
) -> None:
    assert main(["contracts", "--list", *options]) == 1
    assert "shard" in capsys.readouterr().err


@pytest.mark.parametrize(
    "changed_path",
    [
        None,
        "scripts/check_registries.py",
        "Runtime/Utils/RuntimeSingleton.cs",
        "README.md",
    ],
)
def test_lint_shards_preserve_ci_selection_and_report_dependencies(
    changed_path: str | None,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    import agent_check

    monkeypatch.setenv("GITHUB_EVENT_NAME", "push" if changed_path is None else "pull_request")
    monkeypatch.setenv("AGENT_CHECK_BASE", "origin/main")

    def inventory(base: str, *, committed_only: bool) -> list[str]:
        assert committed_only
        assert base == "origin/main"
        assert changed_path is not None
        return [changed_path]

    monkeypatch.setattr(agent_check, "changed_files", inventory)
    args = ["lint", "--direct", "--ci", "--list"]
    assert main(args) == 0
    original = set(capsys.readouterr().out.splitlines())
    shards: list[list[str]] = []
    for index in range(3):
        assert main([*args, "--shard", f"{index}/3"]) == 0
        shards.append(capsys.readouterr().out.splitlines())
    assert sorted(identifier for shard in shards for identifier in shard) == sorted(original)
    coordinator = set(COORDINATOR_CHECKS)
    assert shards[0] == ([COORDINATOR_CHECKS[0]] if COORDINATOR_CHECKS[0] in original else [])
    if coordinator <= original:
        for index, shard in enumerate(shards):
            assert COORDINATOR_CHECKS[index] in shard
    else:
        assert coordinator.isdisjoint(original)
    pinned = {"unsafe-code", "unsafe-code-test", "bundled-assemblies"}
    assert {"unsafe-code", "bundled-assemblies"} <= set(shards[1])
    assert not (pinned & set(shards[2]))
    assert main([*args, "--shard", "0/4"]) == 1
    assert "shard" in capsys.readouterr().err


def test_lint_shards_balance_work_across_runner_shards() -> None:
    from check_runner import Check

    checks = load_checks("lint")
    shards = [lint_shard(checks, index, 3) for index in range(3)]
    assert sorted(check.id for shard in shards for check in shard) == sorted(
        check.id for check in checks
    )
    assert [check.id for check in shards[0]] == [COORDINATOR_CHECKS[0]]
    for index, identifier in enumerate(COORDINATOR_CHECKS):
        assert LINT_CHECK_SHARD[identifier] == index
        assert [check.id for check in shards[index] if check.id == identifier] == [identifier]
    pinned = {"unsafe-code", "unsafe-code-test", "bundled-assemblies"}
    assert pinned <= {check.id for check in shards[1]}
    assert not (pinned & {check.id for check in shards[2]})

    def makespan(shard: list[Check]) -> int:
        workers = [0] * LINT_SHARD_JOBS
        for check in shard:
            worker = workers.index(min(workers))
            workers[worker] += lint_check_seconds(check.id)
        return max(workers)

    old_shard1 = [check for check in checks if LINT_CHECK_SHARD.get(check.id, 2) == 1]
    old_shard2 = [check for check in checks if LINT_CHECK_SHARD.get(check.id, 2) == 2]
    old_makespan = max(makespan(old_shard1), makespan(old_shard2))
    new_makespan = max(makespan(shards[1]), makespan(shards[2]))
    assert new_makespan <= old_makespan
    assert makespan(shards[2]) <= makespan(old_shard2)

    unpinned = [
        check
        for check in checks
        if check.id not in pinned and check.id not in set(COORDINATOR_CHECKS)
    ]
    balanced = [lint_shard(unpinned, index, 3) for index in range(3)]
    assert balanced[0] == []
    assert balanced[1]
    assert balanced[2]
    assert max(makespan(balanced[1]), makespan(balanced[2])) < makespan(unpinned)


def test_repo_lint_shard_zero_skips_unused_setup() -> None:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/repo-lint.yml").read_text(encoding="utf-8")
    )
    steps = workflow["jobs"]["repo-lint"]["steps"]
    for name in (
        "Setup Node.js (cached)",
        "Setup Node.js (no cache)",
        "Install dependencies",
        "Setup .NET for semantic safety checks",
        "Require the installed .NET SDK",
    ):
        step = next(step for step in steps if step.get("name") == name)
        assert "matrix.shard != 0" in str(step.get("if", ""))


@pytest.mark.parametrize(
    ("result", "last_receipt", "expected"),
    [
        ("success", "current", 0),
        ("success", "missing", 1),
        ("success", "stale", 1),
        ("failure", "current", 1),
        ("skipped", "current", 1),
        ("cancelled", "current", 1),
    ],
)
def test_required_lint_check_waits_for_every_shard(
    result: str, last_receipt: str, expected: int, tmp_path: Path
) -> None:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/repo-lint.yml").read_text(encoding="utf-8")
    )
    jobs = workflow["jobs"]
    shards = jobs["repo-lint"]
    assert shards["strategy"] == {"fail-fast": False, "matrix": {"shard": [0, 1, 2]}}
    checks = next(step for step in shards["steps"] if step.get("id") == "checks")
    assert 'lint --direct --ci --shard "$LINT_SHARD"' in checks["run"]
    assert checks["env"]["LINT_SHARD"] == "${{ matrix.shard }}/${{ strategy.job-total }}"
    assert "if" not in shards["steps"][-1]
    assert shards["steps"][-1]["with"]["if-no-files-found"] == "error"

    gate = jobs["repo-lint-success"]
    assert gate["name"] == "Repo Lint"
    assert gate["needs"] == "repo-lint"
    assert gate["if"] == "${{ always() }}"
    download, step = gate["steps"]
    assert download["with"]["pattern"] == "lint-shard-*"
    assert step["env"]["SHARDS_RESULT"] == "${{ needs.repo-lint.result }}"
    sha = "a" * 40
    for index in range(3):
        if index == 2 and last_receipt == "missing":
            continue
        value = "b" * 40 if index == 2 and last_receipt == "stale" else sha
        (tmp_path / f"lint-shard-{index}.txt").write_text(f"{value}\n", encoding="utf-8")
    process = subprocess.run(
        [check_runner.resolve_bash(), "-c", step["run"]],
        env={
            **os.environ,
            "SHARDS_RESULT": result,
            "SHARD_RECEIPTS": tmp_path.as_posix(),
            "GITHUB_SHA": sha,
        },
        check=False,
        timeout=10,
    )
    assert process.returncode == expected


@pytest.mark.parametrize(
    ("result", "receipt", "expected"),
    [
        ("success", "complete", 0),
        ("success", "missing", 1),
        ("success", "wrong-sha", 1),
        ("failure", "complete", 1),
        ("skipped", "complete", 1),
        ("cancelled", "complete", 1),
    ],
)
def test_required_contract_check_waits_for_every_shard(
    result: str, receipt: str, expected: int, tmp_path: Path
) -> None:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/local-gates.yml").read_text(encoding="utf-8")
    )
    jobs = workflow["jobs"]
    shards = jobs["contract-suites"]
    strategy = shards["strategy"]
    assert strategy["matrix"] == {"shard": [0, 1, 2, 3]}
    assert strategy["fail-fast"] is False
    assert "if" not in shards
    assert all("continue-on-error" not in step for step in shards["steps"])
    suite = next(step for step in shards["steps"] if step["name"] == "Run contract suites")
    assert "if" not in suite
    assert suite["run"] == 'npm run validate:tests -- --ci --shard "$CONTRACT_SHARD"'
    assert suite["env"]["CONTRACT_SHARD"] == "${{ matrix.shard }}/${{ strategy.job-total }}"
    retain = shards["steps"][-1]
    assert retain["with"]["if-no-files-found"] == "error"
    assert retain["with"]["name"] == "contract-shard-${{ matrix.shard }}"
    assert "if" not in retain
    gate = jobs["contract-suites-success"]
    assert gate["name"] == "Contract Suites"
    assert gate["needs"] == "contract-suites"
    assert gate["if"] == "${{ always() }}"
    download, step = gate["steps"]
    assert download["with"]["pattern"] == "contract-shard-*"
    assert step["env"]["SHARDS_RESULT"] == "${{ needs.contract-suites.result }}"
    sha = "a" * 40
    for index in strategy["matrix"]["shard"]:
        if index == 3 and receipt == "missing":
            continue
        value = "b" * 40 if index == 3 and receipt == "wrong-sha" else sha
        (tmp_path / f"contract-shard-{index}.txt").write_text(f"{value}\n", encoding="utf-8")
    gate_result = subprocess.run(
        [check_runner.resolve_bash(), "-c", step["run"]],
        env={
            **os.environ,
            "SHARDS_RESULT": result,
            "SHARD_RECEIPTS": tmp_path.as_posix(),
            "GITHUB_SHA": sha,
        },
        check=False,
        timeout=10,
    )
    assert gate_result.returncode == expected


def test_contract_checkouts_bound_fetch_attempts() -> None:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/local-gates.yml").read_text(encoding="utf-8")
    )
    steps = workflow["jobs"]["contract-suites"]["steps"]
    assert steps[0].get("id") == "checkout_git"
    assert steps[0]["shell"] == "bash"
    assert "GITHUB_PATH" not in steps[0]["run"]
    assert "GITHUB_ENV" not in steps[0]["run"]
    checkouts = [step for step in steps if step.get("uses", "").startswith("actions/checkout@")]
    assert len(checkouts) == 2
    for step in checkouts:
        assert step["timeout-minutes"] == 3
        assert step["with"]["fetch-depth"] == 0
        assert step["with"]["persist-credentials"] is False
        assert step["env"]["PATH"] == "${{ steps.checkout_git.outputs.path }}"
    assert all("PATH" not in step.get("env", {}) for step in steps if step not in checkouts)


@pytest.mark.skipif(sys.platform != "linux", reason="Contract checkout runs on hosted Ubuntu.")
def test_contract_fetch_deadline_covers_the_remote_helper(tmp_path: Path) -> None:
    workflow = yaml.safe_load(
        (ROOT / ".github/workflows/local-gates.yml").read_text(encoding="utf-8")
    )
    setup = workflow["jobs"]["contract-suites"]["steps"][0]["run"]
    output = tmp_path / "step outputs"
    root = tmp_path / "runner temp"
    root.mkdir()
    git = root / "git"
    git.write_text(
        "#!/bin/bash\n"
        'printf "%s\\0" "$@"\n'
        'if [[ "$1" == -c ]]; then shift 2; fi\n'
        'if [[ "$1" == fetch && "$2" == stall ]]; then\n'
        "  (trap '' TERM; exec sleep 12) &\n"
        "  wait\n"
        "fi\n"
        "exit 7\n",
        encoding="utf-8",
    )
    git.chmod(0o700)
    env = {
        **os.environ,
        "PATH": str(root) + os.pathsep + os.environ["PATH"],
        "RUNNER_TEMP": str(root) + "/",
        "GITHUB_OUTPUT": str(output),
    }
    subprocess.run([check_runner.resolve_bash(), "-c", setup], env=env, check=True)
    (line,) = output.read_text(encoding="utf-8").splitlines()
    name, _, path = line.partition("=")
    assert name == "path"
    wrapper = Path(path.split(os.pathsep)[0]) / "git"
    source = wrapper.read_text(encoding="utf-8")
    assert "timeout=38" in source
    assert "sleep(3)" in source
    wrapper.write_text(
        source.replace("timeout=38", "timeout=1").replace("sleep(3)", "sleep(0.1)"),
        encoding="utf-8",
    )
    env["PATH"] = path
    for args, expected in [
        (["status", "two words", ""], 7),
        (["fetch", "origin"], 7),
        (["-c", "protocol.version=2", "fetch", "stall"], 124),
    ]:
        result = subprocess.run(
            [str(wrapper), *args], env=env, capture_output=True, timeout=6, check=False
        )
        assert result.returncode == expected
        assert result.stdout == b"".join(arg.encode() + b"\0" for arg in args)
        if expected == 124:
            assert b"deadline" in result.stderr
