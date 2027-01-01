"""Replay original control verdicts and prove scheduling, compiler and SDK guard boundaries."""

from __future__ import annotations

import json
import os
import re
import sys
import threading
from pathlib import Path
from typing import TYPE_CHECKING, NotRequired, TypedDict, cast

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import typecheck_controls as controls
import typecheck_shards as shards
from check_runner import resolve_bash

if TYPE_CHECKING:
    from collections.abc import Sequence


class FrozenAttempt(TypedDict):
    exitCode: int
    output: str


class Classification(TypedDict):
    project: str
    control: str
    attempt: FrozenAttempt
    output: str | None


class FrozenArguments(TypedDict):
    requested: list[str]
    verbose: bool
    jobs: int


class ArgumentCase(TypedDict):
    args: list[str]
    output: NotRequired[FrozenArguments]
    error: NotRequired[str]


class DiagnosticCase(TypedDict):
    input: str
    output: list[str]


class StartupCase(TypedDict):
    attempt: FrozenAttempt
    output: bool


class Fixture(TypedDict):
    projects: list[dict[str, str]]
    controls: list[dict[str, object]]
    templates: dict[str, str]
    classifications: list[Classification]
    argumentsCases: list[ArgumentCase]
    diagnosticsCases: list[DiagnosticCase]
    startupCases: list[StartupCase]


ROOT = Path(__file__).resolve().parents[2]
FIXTURE = cast(
    "Fixture",
    json.loads(
        (Path(__file__).parent / "fixtures/typecheck-controls-original.json").read_text(
            encoding="utf-8"
        )
    ),
)
PROJECTS = {project.id: project for project in controls.load_projects(ROOT)}
CONTROL_BY_ID = {control.id: control for control in controls.CONTROLS}


def as_mapping(value: object) -> dict[str, object]:
    assert isinstance(value, dict)
    return cast("dict[str, object]", value)


def as_list(value: object) -> list[object]:
    assert isinstance(value, list)
    return cast("list[object]", value)


def workflow(file: str) -> dict[str, object]:
    return as_mapping(
        yaml.safe_load((ROOT / ".github/workflows" / file).read_text(encoding="utf-8"))
    )


def steps(job: object) -> list[dict[str, object]]:
    return [as_mapping(step) for step in as_list(as_mapping(job).get("steps", []))]


def test_original_metadata_and_rendered_control_bodies_are_preserved() -> None:
    assert len(PROJECTS) == len(FIXTURE["projects"]) == 5
    assert len(CONTROL_BY_ID) == len(FIXTURE["controls"]) == 3
    for project_metadata in FIXTURE["projects"]:
        project = PROJECTS[project_metadata["id"]]
        assert (project.tree, project.project, project.anchor, project.anchor_file) == (
            project_metadata["tree"],
            project_metadata["project"],
            project_metadata["anchor"],
            project_metadata["anchorFile"],
        )
    for control_metadata in FIXTURE["controls"]:
        control = CONTROL_BY_ID[cast("str", control_metadata["id"])]
        assert control.file_name == control_metadata["fileName"]
        assert control.meaning == control_metadata["meaning"]
        assert list(control.expected) == control_metadata["expected"]
        assert list(control.production_expected) == control_metadata.get("productionExpected", [])
        assert list(control.project_ids) == control_metadata.get("projectIds", [])
        assert control.property_name == control_metadata.get("property", "WallstopCheckControl")
        original_body = FIXTURE["templates"][control.id]
        equality_only_body = original_body.replace(
            "public struct ControlMissingEquality", "public readonly struct ControlMissingEquality"
        )
        assert controls.render(control, "Example.Anchor") == equality_only_body


@pytest.mark.parametrize("case", FIXTURE["classifications"])
def test_original_classification_observations(case: Classification) -> None:
    attempt = controls.Attempt(case["attempt"]["exitCode"], case["attempt"]["output"])
    assert (
        controls.classify(PROJECTS[case["project"]], CONTROL_BY_ID[case["control"]], attempt)
        == case["output"]
    )


@pytest.mark.parametrize("case", FIXTURE["argumentsCases"])
def test_original_argument_observations(case: ArgumentCase) -> None:
    if "error" in case:
        with pytest.raises(ValueError, match=re.escape(case["error"])):
            controls.parse_arguments(case["args"])
        return
    actual = controls.parse_arguments(case["args"])
    expected = case.get("output")
    assert expected is not None
    assert list(actual.requested) == expected["requested"]
    assert actual.verbose == expected["verbose"]
    expected_jobs = (
        expected["jobs"]
        if any(arg.startswith("--jobs=") for arg in case["args"])
        else controls.default_jobs()
    )
    assert actual.jobs == expected_jobs


@pytest.mark.parametrize("case", FIXTURE["diagnosticsCases"])
def test_original_ascii_diagnostic_boundaries(case: DiagnosticCase) -> None:
    assert sorted(controls.diagnostics_in(case["input"])) == case["output"]


@pytest.mark.parametrize("case", FIXTURE["startupCases"])
def test_original_migration_retry_classification(case: StartupCase) -> None:
    attempt = controls.Attempt(case["attempt"]["exitCode"], case["attempt"]["output"])
    assert controls.is_nuget_migration_startup_race(attempt) is case["output"]


@pytest.mark.parametrize("project", list(PROJECTS.values()), ids=lambda project: project.id)
def test_controls_carry_live_anchors_and_each_project_compiles_the_injected_file(
    project: controls.Project,
) -> None:
    body = (ROOT / project.project).read_text(encoding="utf-8")
    assert re.search(
        r'Condition="\x27\$\(WallstopCheckControl\)\x27 != \x27\x27"[\s\S]*?<Compile Include="\$\(WallstopCheckControl\)" />',
        body,
    )
    anchor_source = (ROOT / project.anchor_file).read_text(encoding="utf-8")
    assert re.search(
        r"(?:class|struct|interface)\s+" + re.escape(project.anchor.rsplit(".", 1)[-1]) + r"\b",
        anchor_source,
    )
    for control in controls.CONTROLS:
        source = controls.render(control, project.anchor)
        assert f"typeof({project.anchor})" in source
    compiler = controls.render(CONTROL_BY_ID["compiler"], project.anchor)
    assert compiler.index(f"typeof({project.anchor})") < compiler.index(
        "ControlTypeThisGateMustNotResolve"
    )


@pytest.mark.parametrize(
    ("failure", "expected_calls", "expected_failures"),
    [
        (controls.Attempt(1, "'NuGet-Migrations' errno == EEXIST"), 4, 2),
        (controls.Attempt(1, "ordinary failure"), 2, 2),
        (controls.Attempt(1, "'NuGet-Migrations' errno == EEXIST CS0246"), 2, 1),
    ],
)
def test_retry_is_bounded_and_never_discards_later_controls(
    failure: controls.Attempt, expected_calls: int, expected_failures: int, tmp_path: Path
) -> None:
    calls: list[tuple[str, Path, str]] = []

    def build(project: str, path: Path, property_name: str) -> controls.Attempt:
        calls.append((project, path, property_name))
        assert path.is_file()
        return failure

    result = controls.run_project(PROJECTS["runtime"], tmp_path, False, build)
    assert len(calls) == expected_calls
    assert len(result.failures) == expected_failures
    assert all(call[2] == "WallstopCheckControl" for call in calls)


def test_one_proven_startup_retry_can_then_pass_both_controls(tmp_path: Path) -> None:
    calls = 0

    def build(_project: str, path: Path, _property_name: str) -> controls.Attempt:
        nonlocal calls
        calls += 1
        if calls == 1:
            return controls.Attempt(1, "'NuGet-Migrations' errno == EEXIST")
        ids = (
            ("WPROTO001", "WUH003", "WUH013", "WUH020", "WUH026", "WUH019", "WUH021", "WUH023")
            if "Analyzers" in path.name
            else ("CS0246",)
        )
        return controls.Attempt(1, "\n".join(ids))

    result = controls.run_project(PROJECTS["runtime"], tmp_path, True, build)
    assert calls == 3
    assert result.failures == ()
    assert len(result.messages) == 4


def test_two_groups_overlap_while_runtime_and_integrations_remain_serial() -> None:
    gate = threading.Lock()
    editor_started = threading.Event()
    runtime_finished = threading.Event()
    active = 0
    maximum = 0

    def run(project: controls.Project) -> controls.ProjectResult:
        nonlocal active, maximum
        with gate:
            active += 1
            maximum = max(maximum, active)
        try:
            if project.id == "runtime":
                assert editor_started.wait(10)
                runtime_finished.set()
            elif project.id == "editor":
                editor_started.set()
                assert runtime_finished.wait(10)
            elif project.id == "integrations":
                assert runtime_finished.is_set()
            return controls.ProjectResult((), (project.id,))
        finally:
            with gate:
                active -= 1

    groups = [
        [PROJECTS["runtime"], PROJECTS["integrations"]],
        [PROJECTS["editor"]],
        [PROJECTS["tests"]],
    ]
    result = controls.run_project_groups(groups, 2, run)
    assert maximum == 2
    assert [[item.messages[0] for item in group] for group in result] == [
        ["runtime", "integrations"],
        ["editor"],
        ["tests"],
    ]
    assert controls.run_project_groups([], 1_000_000, run) == []
    with pytest.raises(ValueError, match="positive"):
        controls.run_project_groups(groups, 0, run)


def test_real_processes_preserve_exit_codes_utf8_and_binary_line_endings(tmp_path: Path) -> None:
    program = (
        "import os;os.write(1,b'first\\r\\n');os.write(2,b'second\\n\\xff');raise SystemExit(7)"
    )
    attempt = controls.run_command([sys.executable, "-c", program], tmp_path)
    assert attempt.exit_code == 7
    assert attempt.output == "first\r\nsecond\n\ufffd"
    missing = controls.run_command([str(tmp_path / "missing-compiler")], tmp_path)
    assert missing.exit_code == 1
    assert missing.output


@pytest.mark.parametrize("arguments", [["--only=missing"], ["--bad-option"]])
def test_real_cli_argument_failures_do_not_start_a_build(arguments: list[str]) -> None:
    import subprocess

    result = subprocess.run(
        [sys.executable, str(Path(controls.__file__)), *arguments],
        capture_output=True,
        encoding="utf-8",
        timeout=30,
        check=False,
    )
    assert result.returncode == 2
    assert result.stderr.startswith("[typecheck-controls]")
    assert "MSBuild" not in result.stdout


def test_missing_anchors_unknown_groups_and_empty_registries_cannot_pass(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    scripts = tmp_path / "scripts"
    scripts.mkdir()
    registry = scripts / "typecheck-projects.json"
    monkeypatch.setattr(controls, "ROOT", tmp_path)
    registry.write_text("[]", encoding="utf-8")
    assert controls.main([]) == 2
    assert "must contain projects" in capsys.readouterr().err
    project = dict(FIXTURE["projects"][0])
    registry.write_text(json.dumps([project]), encoding="utf-8")
    assert controls.main([]) == 2
    assert "anchor file" in capsys.readouterr().err
    (tmp_path / project["anchorFile"]).parent.mkdir(parents=True)
    (tmp_path / project["anchorFile"]).write_text("anchor", encoding="utf-8")
    project["id"] = "unassigned-project"
    registry.write_text(json.dumps([project]), encoding="utf-8")
    assert controls.main([]) == 2
    assert "No execution group" in capsys.readouterr().err


EXPECTED_UNITY_COMMANDS = (
    "typecheck:unity:legacy",
    "typecheck:unity:odin",
    "typecheck:unity:singlethreaded",
    "typecheck:unity:proto-only",
    "typecheck:unity:default",
    "typecheck:editor",
    "typecheck:tests",
    "typecheck:editor-tests",
    "typecheck:integrations",
    "typecheck:random-quality",
    "lint:doc-samples:reuse-checks",
    "typecheck:unity:odin-bases-disabled",
)
STANDALONE_TEST_COMMANDS = (
    "test:enumeration",
    "test:stable-assets",
    "test:intmap",
    "test:frame-benchmark",
)


def package_scripts() -> dict[str, object]:
    package = as_mapping(
        cast(
            "object",
            json.loads((ROOT / "package.json").read_text(encoding="utf-8")),
        )
    )
    return as_mapping(package["scripts"])


def test_source_shard_registry_covers_every_required_command_exactly_once() -> None:
    scripts = package_scripts()
    aggregate = str(scripts["typecheck:unity"])
    chained = aggregate.split(" && ")
    assert all(part.startswith("npm run ") for part in chained)
    unity_commands = [part.removeprefix("npm run ") for part in chained]
    assert tuple(unity_commands) == EXPECTED_UNITY_COMMANDS

    registered = [command for shard in shards.SHARDS for command in shard.commands]
    assert tuple(shard.name for shard in shards.SHARDS) == (
        "runtime",
        "editor",
        "tests",
        "integration-docs",
    )
    assert all(shard.commands for shard in shards.SHARDS)
    assert len(registered) == len(set(registered))
    assert sorted(registered) == sorted([*EXPECTED_UNITY_COMMANDS, *STANDALONE_TEST_COMMANDS])
    for command in registered:
        assert command in scripts
    assert {shard.name: shard for shard in shards.SHARDS} == shards.SHARDS_BY_NAME


def test_host_phases_preserve_source_shards_controls_isolation_and_cache_identity() -> None:
    jobs = as_mapping(workflow("local-gates.yml")["jobs"])
    phase = as_mapping(jobs["typecheck-phases"])
    assert as_mapping(phase["env"])["DOTNET_ROLL_FORWARD"] == "Major"
    strategy = as_mapping(phase["strategy"])
    assert strategy["fail-fast"] is False
    matrix = as_mapping(strategy["matrix"])
    assert set(matrix) == {"include"}
    entries = [as_mapping(entry) for entry in as_list(matrix["include"])]
    sources = [entry for entry in entries if entry["kind"] == "sources"]
    controls_entries = [entry for entry in entries if entry["kind"] == "controls"]
    assert len(sources) + len(controls_entries) == len(entries)
    assert [entry["phase"] for entry in sources] == [shard.name for shard in shards.SHARDS]
    assert all("project" not in entry for entry in sources)
    project_ids = list(PROJECTS)
    assert project_ids == ["runtime", "editor", "tests", "editor-tests", "integrations"]
    assert len(controls_entries) == len(project_ids)
    assert {str(entry["phase"]): str(entry["project"]) for entry in controls_entries} == {
        f"controls-{project_id}": project_id for project_id in project_ids
    }
    assert len({str(entry["phase"]) for entry in entries}) == len(entries)
    assert as_mapping(jobs["typecheck"])["needs"] == "typecheck-phases"
    assert "max-parallel" not in strategy
    assert "continue-on-error" not in phase
    phase_steps = steps(phase)
    assert all("continue-on-error" not in step for step in phase_steps)
    install = next(
        index
        for index, step in enumerate(phase_steps)
        if str(step.get("uses", "")).startswith("actions/setup-dotnet@")
    )
    sdk_version = str(as_mapping(phase_steps[install]["with"])["dotnet-version"])
    assert sdk_version == "10.0.403"
    guard = phase_steps[install + 1]
    assert as_mapping(guard["env"])["EXPECTED_DOTNET_SDK"] == (
        "${{ steps." + str(phase_steps[install]["id"]) + ".outputs.dotnet-version }}"
    )

    source = [
        step
        for step in phase_steps
        if isinstance(step.get("run"), str) and "scripts/typecheck_shards.py" in str(step["run"])
    ]
    assert len(source) == 1
    source_step = source[0]
    assert source_step["if"] == "matrix.kind == 'sources'"
    assert source_step["timeout-minutes"] == 15
    assert as_mapping(source_step["env"])["TYPECHECK_SHARD"] == "${{ matrix.phase }}"
    assert " ".join(str(source_step["run"]).split()) == (
        "uv run --project scripts/python~ --locked --no-dev "
        'python scripts/typecheck_shards.py --shard "$TYPECHECK_SHARD"'
    )

    control_steps = [
        step
        for step in phase_steps
        if isinstance(step.get("run"), str) and "typecheck:controls" in str(step["run"])
    ]
    assert len(control_steps) == 1
    control_step = control_steps[0]
    assert control_step["if"] == "matrix.kind == 'controls'"
    control_command = str(control_step["run"])
    assert control_command == (
        "npm run typecheck:controls -- --only=${{ matrix.project }} --jobs=1"
    )
    for project_id in project_ids:
        assert control_command.replace("${{ matrix.project }}", project_id) == (
            f"npm run typecheck:controls -- --only={project_id} --jobs=1"
        )
        parsed = controls.parse_arguments([f"--only={project_id}", "--jobs=1"])
        assert parsed.requested == (project_id,)
        assert parsed.jobs == 1

    runs = [str(step["run"]) for step in phase_steps if isinstance(step.get("run"), str)]
    for command in ["typecheck:unity", *EXPECTED_UNITY_COMMANDS, *STANDALONE_TEST_COMMANDS]:
        assert all(f"npm run {command}" not in run for run in runs), (
            f"{command} must run through scripts/typecheck_shards.py, not a workflow string."
        )

    cache = next(
        step for step in phase_steps if str(step.get("uses", "")).startswith("actions/cache@")
    )
    cache_with = as_mapping(cache["with"])
    assert cache_with["path"] == "~/.nuget/packages"
    key = str(cache_with["key"])
    assert "hashFiles('Generator~/**/*.csproj'" in key
    rendered = {
        str(entry["phase"]): " ".join(
            key.replace("${{ matrix.phase }}", str(entry["phase"])).split()
        )
        for entry in entries
    }
    for name, rendered_key in rendered.items():
        assert f"-typecheck-{name}-" in rendered_key
    assert len(set(rendered.values())) == len(rendered)

    text = (ROOT / ".github/workflows/local-gates.yml").read_text(encoding="utf-8")
    phase_body = re.search(r"^  typecheck-phases:\n(?:(?: {4}[^\n]*|)\n)*", text, re.MULTILINE)
    assert phase_body is not None
    body = phase_body.group()
    assert "path: ~/.nuget/packages" in body
    assert "uses: actions/checkout@" in body
    assert not re.search(r"(?:upload|download)-artifact|restore-keys:|\b(?:bin|obj)/", body)
    assert controls.parse_arguments(["--jobs=1"]).jobs == 1
    assert 1 <= controls.default_jobs() <= 2
    assert controls.parse_arguments(["--jobs=1000000"]).jobs == 1_000_000


def test_shard_cli_lists_registry_and_rejects_missing_or_ambiguous_selection() -> None:
    import subprocess

    script = ROOT / "scripts/typecheck_shards.py"
    listed = subprocess.run(
        [sys.executable, str(script), "--list"],
        cwd=ROOT,
        capture_output=True,
        encoding="utf-8",
        timeout=30,
        check=False,
    )
    assert listed.returncode == 0, listed.stderr
    assert listed.stdout.splitlines() == shards.listing()
    for arguments in ([], ["--shard", "missing"], ["--list", "--shard", "tests"]):
        rejected = subprocess.run(
            [sys.executable, str(script), *arguments],
            cwd=ROOT,
            capture_output=True,
            encoding="utf-8",
            timeout=30,
            check=False,
        )
        assert rejected.returncode == 2, rejected.stderr


def test_shard_execution_is_sequential_and_stops_on_the_first_failure() -> None:
    shard = shards.SHARDS_BY_NAME["runtime"]
    calls: list[list[str]] = []
    statuses = iter(0 for _ in shard.commands)

    def succeed(command: Sequence[str], root: Path) -> int:
        calls.append(list(command))
        assert root == shards.ROOT
        return next(statuses)

    assert shards.run_shard(shard, ["npm"], succeed) == 0
    assert calls == [["npm", "run", script] for script in shard.commands]

    calls.clear()

    def fail(command: Sequence[str], root: Path) -> int:
        calls.append(list(command))
        assert root == shards.ROOT
        return 7

    assert shards.run_shard(shard, ["npm"], fail) == 7
    assert calls == [["npm", "run", shard.commands[0]]]


def test_shard_runner_propagates_a_failed_command(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.setattr(shards, "npm_command", lambda: ["npm"])

    def fail(command: Sequence[str], root: Path) -> int:
        assert command == ["npm", "run", "typecheck:tests"]
        assert root == shards.ROOT
        return 5

    monkeypatch.setattr(shards, "run_command", fail)
    assert shards.main(["--shard", "tests"]) == 5


def test_real_shard_command_preserves_process_failures(tmp_path: Path) -> None:
    assert shards.run_command([sys.executable, "-c", "raise SystemExit(7)"], tmp_path) == 7
    assert shards.run_command([str(tmp_path / "missing")], tmp_path) == 1


@pytest.mark.parametrize("state", ["success", "failure", "cancelled", "skipped", ""])
@pytest.mark.parametrize("gate", ["typecheck", "assembly-tools-windows"])
def test_aggregate_gate_runs_and_rejects_every_non_success_state(state: str, gate: str) -> None:
    import shutil
    import subprocess

    jobs = as_mapping(workflow("local-gates.yml")["jobs"])
    job = as_mapping(jobs[gate])
    expected_name, dependency, variable = (
        ("Type-check Runtime and tests", "typecheck-phases", "TYPECHECK_PHASE_RESULT")
        if gate == "typecheck"
        else ("Assembly tools (Windows)", "windows-tool-phases", "WINDOWS_PHASE_RESULT")
    )
    assert job["name"] == expected_name
    assert job["needs"] == dependency
    assert job["if"] == "always()"
    assert "continue-on-error" not in job
    (step,) = steps(job)
    assert "if" not in step
    assert "continue-on-error" not in step
    assert step["shell"] == "bash"
    assert as_mapping(step["env"])[variable] == "${{ needs." + dependency + ".result }}"
    command = cast("str", step["run"])
    match = re.fullmatch(r"set -euo pipefail\nnode -e '([^'\n]+)'\n?", command)
    assert match is not None
    node = shutil.which("node")
    assert node is not None
    result = subprocess.run(
        [node, "-e", match.group(1)],
        env={**os.environ, variable: state},
        capture_output=True,
        timeout=30,
        check=False,
    )
    assert (result.returncode == 0) is (state == "success")


@pytest.mark.parametrize("event", ["push", "pull_request"])
def test_generator_workflow_runs_for_analyzer_placement_inputs(event: str) -> None:
    definition = cast("dict[object, object]", workflow("wproto-generator.yml"))
    triggers = as_mapping(definition.get("on", definition.get(True)))
    paths = as_list(as_mapping(triggers[event])["paths"])
    assert {
        "package.json",
        "scripts/tests/check_analyzer_placement.py",
        "scripts/tests/test-analyzer-placement.js",
    } <= set(paths)


def sdk_guards() -> list[tuple[str, str, dict[str, object], dict[str, object]]]:
    guards: list[tuple[str, str, dict[str, object], dict[str, object]]] = []
    for file in ("wproto-generator.yml", "repo-lint.yml", "local-gates.yml", "random-quality.yml"):
        for job_name, job in as_mapping(workflow(file)["jobs"]).items():
            job_steps = steps(job)
            for index, step in enumerate(job_steps):
                if str(step.get("uses", "")).startswith("actions/setup-dotnet@"):
                    guards.append((file, job_name, step, job_steps[index + 1]))
    return guards


@pytest.mark.parametrize(
    "guard", sdk_guards(), ids=lambda guard: f"{guard[0]}/{guard[1]}/{guard[2]['id']}"
)
def test_every_installed_sdk_is_selected_and_mismatches_are_rejected(
    guard: tuple[str, str, dict[str, object], dict[str, object]], tmp_path: Path
) -> None:
    import subprocess

    _, _, setup, selection = guard
    expected = as_mapping(setup["with"])["dotnet-version"]
    assert isinstance(expected, str)
    assert re.fullmatch(r"\d+\.\d+\.\d+", expected)
    installation = as_mapping(setup["env"])["DOTNET_INSTALL_DIR"]
    assert isinstance(installation, str)
    assert re.fullmatch(r"\$\{\{ runner\.temp \}\}/[a-z0-9-]+", installation)
    assert setup["id"]
    assert (
        as_mapping(selection["env"])["EXPECTED_DOTNET_SDK"]
        == "${{ steps." + str(setup["id"]) + ".outputs.dotnet-version }}"
    )
    assert selection["shell"] == "bash"
    stub = tmp_path / "dotnet"
    stub.write_text(
        '#!/bin/sh\n[ "$1" = --version ] || exit 91\nprintf "%s\\n" "$STUB_SDK_VERSION"\nexit "$STUB_SDK_STATUS"\n',
        encoding="utf-8",
        newline="\n",
    )
    stub.chmod(0o755)
    newer = f"{int(expected.split('.')[0]) + 1}.0.999"
    for selected, required, status, accepted in (
        (expected, expected, 0, True),
        (newer, expected, 0, False),
        ("", "", 0, False),
        (expected, expected, 17, False),
        (expected, "", 0, False),
    ):
        result = subprocess.run(
            [resolve_bash(), "-c", cast("str", selection["run"])],
            cwd=ROOT,
            env={
                **os.environ,
                "PATH": str(tmp_path) + os.pathsep + os.environ.get("PATH", ""),
                "EXPECTED_DOTNET_SDK": required,
                "STUB_SDK_VERSION": selected,
                "STUB_SDK_STATUS": str(status),
            },
            capture_output=True,
            timeout=30,
            check=False,
        )
        assert (result.returncode == 0) is accepted, result.stdout + result.stderr


def test_all_pinned_sdk_installations_have_controls() -> None:
    guarded = sorted((file, job, str(setup["id"])) for file, job, setup, _ in sdk_guards())
    assert guarded == [
        ("local-gates.yml", "contract-suites", "dotnet"),
        ("local-gates.yml", "contract-suites", "formatter-dotnet"),
        ("local-gates.yml", "typecheck-phases", "dotnet"),
        ("local-gates.yml", "windows-tool-phases", "windows-formatter-dotnet"),
        ("random-quality.yml", "battery", "dotnet"),
        ("random-quality.yml", "resolve", "dotnet"),
        ("random-quality.yml", "testu01", "dotnet"),
        ("repo-lint.yml", "repo-lint", "dotnet"),
        ("wproto-generator.yml", "generator", "dotnet"),
        ("wproto-generator.yml", "generator", "retained_protobuf_dotnet"),
    ]


def test_every_typecheck_phase_bootstraps_python_before_commands() -> None:
    phase = as_mapping(as_mapping(workflow("local-gates.yml")["jobs"])["typecheck-phases"])
    phase_steps = steps(phase)
    bootstrap = [
        (index, step)
        for index, step in enumerate(phase_steps)
        if step.get("uses") == "./.github/actions/setup-python-tools"
    ]
    assert len(bootstrap) == 1
    bootstrap_index, bootstrap_step = bootstrap[0]
    assert "if" not in bootstrap_step
    commands = [
        index
        for index, step in enumerate(phase_steps)
        if isinstance(step.get("run"), str)
        and (
            "scripts/typecheck_shards.py" in str(step["run"])
            or "typecheck:controls" in str(step["run"])
        )
    ]
    assert len(commands) == 2
    assert all(bootstrap_index < index for index in commands)


@pytest.mark.parametrize(
    ("filename", "job_name"),
    [("csharpier-autofix.yml", "format"), ("format-autofix.yml", "autofix")],
)
def test_autofix_workflows_use_only_trusted_pull_request_jobs(filename: str, job_name: str) -> None:
    definition = cast("dict[object, object]", workflow(filename))
    triggers = as_mapping(definition.get("on", definition.get(True)))
    assert "pull_request" in triggers
    assert "pull_request_target" not in triggers
    assert set(as_mapping(definition["jobs"])) == {job_name}
    source = (ROOT / ".github/workflows" / filename).read_text(encoding="utf-8")
    assert "pull_request_target" not in source


@pytest.mark.parametrize(
    ("extra", "must_fail"),
    [
        ("project.csproj : error MSB4018: task failed", True),
        ("project.csproj : error NU1301: feed unavailable", True),
        ("project.csproj : error : task failed", True),
        ("error: subprocess failed", True),
        ("project.csproj : warning NU1605: quoted error MSB4018: text", False),
        ("source.cs(1,1): error WUH003: quoted error MSB4018: text", False),
    ],
)
def test_expected_codes_do_not_hide_unknown_build_errors(extra: str, must_fail: bool) -> None:
    project = PROJECTS["runtime"]
    control = CONTROL_BY_ID["analyzers"]
    output = "\n".join(
        f"source.cs(1,1): error {code}: controlled defect"
        for code in controls.expected_diagnostics(project, control)
    )
    result = controls.classify(project, control, controls.Attempt(1, output + "\n" + extra))
    assert (result is not None) is must_fail


def test_retained_node_test_launcher_executes_a_selected_control() -> None:
    import shutil
    import subprocess

    node = shutil.which("node")
    assert node is not None
    launcher = ROOT / "scripts/tests/test-typecheck-controls.js"
    result = subprocess.run(
        [
            node,
            str(launcher),
            "-k",
            "test_original_metadata_and_rendered_control_bodies_are_preserved",
        ],
        cwd=ROOT,
        capture_output=True,
        encoding="utf-8",
        timeout=30,
        check=False,
    )
    assert result.returncode == 0, result.stdout + result.stderr
    assert "1 passed" in result.stdout


@pytest.mark.parametrize(
    "defect",
    ["none", "other-task", "missing-completion", "audit-fatal", "wrong-exit", "compound-command"],
)
def test_only_the_completed_excluded_audit_can_have_its_expected_exec_wrapper(defect: str) -> None:
    project = PROJECTS["editor"]
    control = CONTROL_BY_ID["excluded-loops"]
    error_lines = "\n".join(
        f"source.cs(1,1): error {code}: controlled defect" for code in control.expected
    )
    audit_project = (
        ROOT
        / "Generator~/WallstopStudios.UnityHelpers.CountingLoopAudit/WallstopStudios.UnityHelpers.CountingLoopAudit.csproj"
    )
    manifests = " ".join(
        f'"{(ROOT / project.project).parent / "obj/Debug/netstandard2.1" / name}"'
        for name in (
            "counting-loop-sources.txt",
            "counting-loop-references.txt",
            "counting-loop-symbols.txt",
            "counting-loop-subjects.txt",
        )
    )
    completion = "[counting-loop-audit] 10 excluded-source subjects, 195 references, reporting control passed, 6 findings."
    wrapper = f'{ROOT / project.project}(366,5): error MSB3073: The command "dotnet run --project "{audit_project}" -- {manifests}" exited with code 1.'
    if defect == "other-task":
        wrapper = wrapper.replace(
            "WallstopStudios.UnityHelpers.CountingLoopAudit.csproj", "Other.csproj"
        )
    elif defect == "missing-completion":
        completion = ""
    elif defect == "audit-fatal":
        completion += "\n[counting-loop-audit] unexpected failure"
    elif defect == "wrong-exit":
        wrapper = wrapper.replace("code 1.", "code 2.")
    elif defect == "compound-command":
        wrapper = wrapper.replace('" exited with code 1.', ' && other-command" exited with code 1.')
    result = controls.classify(
        project, control, controls.Attempt(1, error_lines + "\n" + completion + "\n" + wrapper)
    )
    assert (result is None) is (defect == "none")


WINDOWS_PHASES = ["metadata-validation", "metadata", "process-orchestration", "orchestration"]
WINDOWS_UV = "uv run --project scripts/python~ --locked"
NATIVE_CAPTURE_CONTROLS = "scripts/tests/test-native-fault-capture.ps1"


def test_windows_phases_preserve_bounded_concurrency_and_shared_bootstrap() -> None:
    definition = workflow("local-gates.yml")
    assert definition["permissions"] == {"contents": "read"}
    job = as_mapping(as_mapping(definition["jobs"])["windows-tool-phases"])
    assert "permissions" not in job
    assert "if" not in job
    strategy = as_mapping(job["strategy"])
    assert strategy["fail-fast"] is False
    assert strategy["max-parallel"] == len(WINDOWS_PHASES)
    assert strategy["matrix"] == {"phase": WINDOWS_PHASES}
    assert job["timeout-minutes"] == 15
    assert job["runs-on"] == "windows-latest"
    assert "continue-on-error" not in job
    assert "env" not in job
    job_steps = steps(job)
    assert all("continue-on-error" not in step for step in job_steps)
    guard, *bootstrap = job_steps[:5]
    assert guard["id"] == "checkout_git"
    assert guard["shell"] == "pwsh"
    assert guard["timeout-minutes"] == 1
    assert "if" not in guard
    assert isinstance(guard["run"], str)
    assert "GITHUB_PATH" not in guard["run"]
    assert "GITHUB_ENV" not in guard["run"]
    assert all("PATH" not in as_mapping(step.get("env", {})) for step in job_steps[2:])
    assert all("if" not in step for step in bootstrap)
    assert all("env" not in step for step in bootstrap[1:])
    assert all(step["timeout-minutes"] == 3 for step in bootstrap)
    checkout, node, install, python = bootstrap
    assert str(checkout["uses"]).startswith("actions/checkout@")
    assert "with" not in checkout
    assert checkout["env"] == {
        "PATH": "${{ steps.checkout_git.outputs.path }}",
        "GIT_HTTP_LOW_SPEED_LIMIT": "1000",
        "GIT_HTTP_LOW_SPEED_TIME": "30",
    }
    assert str(node["uses"]).startswith("actions/setup-node@")
    assert node["with"] == {
        "node-version": "22",
        "cache": "npm",
        "cache-dependency-path": "package.json",
    }
    assert install["shell"] == "pwsh"
    assert install["run"] == (
        "if (Test-Path package-lock.json) {\n"
        "  npm ci --ignore-scripts --no-audit --no-fund\n"
        "} else {\n"
        "  npm install --ignore-scripts --no-audit --no-fund\n"
        "}\n"
    )
    assert python["uses"] == "./.github/actions/setup-python-tools"
    owners = {f"matrix.phase == '{phase}'" for phase in WINDOWS_PHASES}
    assert {step["if"] for step in job_steps[5:]} == owners


def windows_phase_steps(phase: str) -> list[dict[str, object]]:
    job = as_mapping(workflow("local-gates.yml")["jobs"])["windows-tool-phases"]
    return [
        {key: value for key, value in step.items() if key not in {"name", "if"}}
        for step in steps(job)
        if step.get("if") == f"matrix.phase == '{phase}'"
    ]


def windows_command(command: str, timeout: int = 3) -> dict[str, object]:
    return {"run": command, "shell": "pwsh", "timeout-minutes": timeout}


def test_windows_long_pytest_commands_each_have_a_dedicated_phase() -> None:
    metadata_files = " ".join(
        f"scripts/tests/test_{name}.py"
        for name in (
            "agent_check",
            "release_tag",
            "release_tools",
            "npm_package",
            "release_automation",
            "version_sync",
            "hook_validation",
            "push_validation",
            "push_defaults",
            "hook_permissions",
            "github_pages_css",
            "devcontainer_config",
            "verify_devcontainer_tools",
            "devcontainer_urls",
            "mcp_config",
            "meta_lint",
            "markdown_checks",
            "runner_maintenance_matrix",
            "check_runner",
            "preserve_attributes",
            "doc_identifiers",
            "cspell_tools",
            "unity_cli_maintenance",
            "xml_doc_summaries",
            "changelog",
            "fixture_assets",
            "slow_tests",
            "production_test_hooks",
            "editmode_shards",
            "frozen_files",
            "doc_counts",
            "duplicate_usings",
            "unity_test_modules",
            "concurrent_cache_fill",
            "workflow_expression_length",
            "validate_formatting",
            "gitignore_docs",
            "drawer_multiobject",
            "check_eol",
            "normalize_eol",
            "lint_error_codes",
            "code_samples",
            "skill_sizes",
            "comment_block_form",
            "doc_links",
            "lifecycle_lint",
            "yaml_lint",
            "no_regions",
            "dependabot",
            "doc_samples",
        )
    )
    assert windows_phase_steps("metadata-validation") == [
        windows_command(
            f"{WINDOWS_UV} --group parallel-tests pytest -n 2 --dist loadfile "
            f"--max-worker-restart=0 {metadata_files} -vv --durations=20",
            timeout=7,
        )
    ]
    assert windows_phase_steps("process-orchestration") == [
        windows_command(
            f"{WINDOWS_UV} pytest scripts/tests/test_ci_modes.py scripts/tests/test_browser_consumer.py "
            "scripts/tests/test_native_build_selection.py scripts/tests/test_compatibility_renderer.py "
            "scripts/tests/test_unity_matrix_resolver.py scripts/tests/test_pwsh_invocation_asts.py "
            "-vv --durations=20",
            timeout=7,
        )
    ]


def test_windows_metadata_checks_keep_their_filters_and_native_capture() -> None:
    assert windows_phase_steps("metadata") == [
        windows_command(f"{WINDOWS_UV} python scripts/python~/check.py"),
        windows_command(f"{WINDOWS_UV} pytest scripts/tests/test_asmdef.py -q"),
        windows_command(
            f"{WINDOWS_UV} pytest scripts/tests/test_project_workspace.py "
            "scripts/tests/test_log_patterns.py -q --durations=20"
        ),
        windows_command(
            f"{WINDOWS_UV} pytest scripts/tests/test_verify_shipped_analyzers.py -q "
            '-k "not project_copy_configuration and not debug_payload_copy"'
        ),
        windows_command(f"./{NATIVE_CAPTURE_CONTROLS} -RequireWindowsRegistry"),
    ]


def test_windows_publication_formatting_and_file_sharing_keep_the_sdk_guard() -> None:
    controls = windows_phase_steps("orchestration")
    assert controls[:3] == [
        windows_command("npm run test:unity-test-filter"),
        windows_command(
            f"{WINDOWS_UV} pytest scripts/tests/test-unity-framework-evidence.py -q "
            '-k "archive_cannot_register or identical_bytes_cannot_replace or '
            'persistent_changes_after_python_verification"'
        ),
        windows_command("npm run test:il2cpp-conversion-inputs"),
    ]
    setup, guard, formatting, journal = controls[3:]
    assert str(setup["uses"]).startswith("actions/setup-dotnet@")
    assert setup["id"] == "windows-formatter-dotnet"
    assert setup["timeout-minutes"] == 3
    assert setup["with"] == {"dotnet-version": "10.0.403"}
    assert setup["env"] == {"DOTNET_INSTALL_DIR": "${{ runner.temp }}/unity-helpers-dotnet"}
    assert guard["shell"] == "bash"
    assert guard["env"] == {
        "EXPECTED_DOTNET_SDK": "${{ steps.windows-formatter-dotnet.outputs.dotnet-version }}"
    }
    assert formatting == {"shell": "pwsh", "run": "npm run format:csharp:check"}
    assert journal == {
        **windows_command(
            'dotnet test "Generator~/WallstopStudios.UnityHelpers.DurableFile.Tests" '
            '-c Release --nologo --filter ("FullyQualifiedName~DurableFileJournalTests|'
            'FullyQualifiedName~DurableFileSet|" + "'
            "FullyQualifiedName~DurableFileWindowsBackupTests|FullyQualifiedName~WindowsReplacementReturns|"
            'FullyQualifiedName~CopyKeepsItsSnapshot")'
        ),
        "env": {"DOTNET_ROLL_FORWARD": "Major"},
    }


def test_native_capture_registry_controls_stay_off_licensed_hosts() -> None:
    licensed_sources = sorted((ROOT / ".github/workflows").glob("unity-*.yml")) + sorted(
        (ROOT / ".github/actions").glob("*/action.yml")
    )
    assert any(
        path.parent.name == "print-self-hosted-runner-diagnostics" for path in licensed_sources
    )
    licensed_runs = [
        path.relative_to(ROOT).as_posix()
        for path in licensed_sources
        if NATIVE_CAPTURE_CONTROLS in path.read_text(encoding="utf-8")
    ]
    assert licensed_runs == [], "Synthetic native capture controls must stay off licensed legs."
