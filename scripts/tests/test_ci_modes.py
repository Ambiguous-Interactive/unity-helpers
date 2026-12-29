"""Exercise real worker processes, shared-session checks and complete mode outcomes."""

from __future__ import annotations

import base64
import calendar
import ctypes
import hashlib
import io
import json
import os
import shutil
import signal
import subprocess
import sys
import threading
import time
import uuid
from pathlib import Path
from typing import TYPE_CHECKING, BinaryIO, cast

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unity"))
import desktop_worker
import run_ci_modes
from credential_patterns import redact_credentials
from desktop_worker import validate_payload
from project_workspace import workspace
from run_ci_modes import (
    ROOT,
    UDS_READY,
    WORKER_LOG_TAIL_BYTES,
    ExitEvidence,
    Mode,
    Worker,
    WorkerStartup,
    await_worker_startup,
    build_modes,
    capture_exit_evidence,
    corrupted_datastore_path,
    describe_exit,
    exit_cause,
    git,
    isolate_sources,
    log_contains,
    note_worker_exit,
    project_generation_fingerprint,
    publish_isolated_evidence,
    read_log_tail,
    read_selection,
    report_failed_workers,
    run,
    stop,
    uds_failure_signature,
    wait,
)

if TYPE_CHECKING:
    from collections.abc import Callable

PROFILES = {name: f"Subject.{name}" for name in ("editmode", "playmode", "standalone")}
DEFAULT_CONTROL_HOLD_MILLISECONDS = 1000
SHORT_CONTROL_HOLD_MILLISECONDS = 200
# Worker markers enforce overlap. This host watchdog includes all serial PowerShell starts.
CONTROL_WATCHDOG_SECONDS = 120


class _WatchdogClock:
    """Keep controller time frozen until a generous real-time watchdog expires."""

    def __init__(self, deadline: float, watchdog_seconds: float = CONTROL_WATCHDOG_SECONDS) -> None:
        self._deadline = deadline
        self._watchdog_seconds = watchdog_seconds
        self._real_started = time.monotonic()
        self._now = 0.0

    def monotonic(self) -> float:
        if time.monotonic() - self._real_started > self._watchdog_seconds:
            self._now = self._deadline + 1.0
        return self._now

    def sleep(self, _seconds: float) -> None:
        time.sleep(0.01)


class _ProcessEventClock:
    """Advance controller time only after controlled workers reach the test barrier."""

    def __init__(
        self,
        ready: Callable[[], bool],
        deadline: float,
        watchdog_seconds: float = 180.0,
    ) -> None:
        self._ready = ready
        self._deadline = deadline
        self._watchdog_seconds = watchdog_seconds
        self._real_started = time.monotonic()
        self._now = 0.0

    def monotonic(self) -> float:
        if not self._ready() and time.monotonic() - self._real_started > self._watchdog_seconds:
            self._now = self._deadline + 1.0
        return self._now

    def sleep(self, _seconds: float) -> None:
        if self._ready():
            self._now = self._deadline + 1.0
        time.sleep(0.01 if not self._ready() else 0.001)


@pytest.mark.parametrize("encoded", ["", "!", "A", "AA==", "a" * 32769, "YQ==", "ANg="])
def test_private_desktop_refuses_malformed_or_oversized_payloads(encoded: str) -> None:
    with pytest.raises(ValueError, match="Worker payload"):
        validate_payload(encoded)


def test_private_desktop_accepts_utf16_payload_as_data() -> None:
    validate_payload(
        base64.b64encode("Write-Output '雪'; exit 37".encode("utf-16-le")).decode("ascii")
    )


@pytest.mark.parametrize("single", [False, True])
def test_editmode_shards_partition_every_assembly_and_keep_isolation_complete(
    tmp_path: Path, single: bool
) -> None:
    profiles = {**PROFILES, "editmode": "Subject.D;Subject.B;Subject.A;Subject.C"}
    modes = build_modes(
        "6000.6.0f1",
        list(PROFILES),
        profiles,
        repository=ROOT,
        workspace=tmp_path / "workspace",
        artifacts=tmp_path / "artifacts",
        session=tmp_path / "session",
        single_threaded=single,
        editmode_shards=2,
    )
    indexed = {mode.name: mode.parameters for mode in modes}
    assert indexed["editmode"]["AssemblyNames"] == "Subject.A;Subject.C"
    assert indexed["editmode_shard"]["AssemblyNames"] == "Subject.B;Subject.D"
    assert indexed["editmode_isolated"]["AssemblyNames"] == profiles["editmode"]
    assert indexed["editmode_shard"]["EditorPhaseGroup"] == "Main"
    assert indexed["editmode_shard"]["ProjectScope"] == (
        "single-threaded-shard-1" if single else "shard-1"
    )
    primary_capture = Path(str(indexed["editmode"]["ArtifactsPath"]))
    shard_capture = Path(str(indexed["editmode_shard"]["ArtifactsPath"]))
    assert shard_capture.parent == primary_capture.parent
    assert len(str(shard_capture)) < len(str(primary_capture))
    assert len({str(mode.parameters["ArtifactsPath"]) for mode in modes}) == len(modes)


@pytest.mark.parametrize("failed", [False, True])
def test_real_shard_worker_is_required_for_editmode_outcome(
    tmp_path: Path, failed: bool, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, environment, shell = make_control(
        tmp_path, hold_milliseconds=SHORT_CONTROL_HOLD_MILLISECONDS
    )
    runner = Path(environment["UH_MODE_RUNNER"])
    script = runner.read_text(encoding="utf-8")
    script = script.replace(
        "$workerName = if ($EditorPhaseGroup -eq 'Isolated')",
        "$workerName = if ($ProjectScope -eq 'shard-1') { 'editmode_shard' } elseif ($EditorPhaseGroup -eq 'Isolated')",
    )
    marker = "        [IO.File]::WriteAllText((Join-Path $ArtifactsPath 'fixture-options.json')"
    assert marker in script
    xml = '<test-run result="Passed" total="1" passed="1" failed="0" skipped="0" inconclusive="0" duration="1"><test-suite type="Assembly" name="ASSEMBLY" result="Passed"><test-case fullname="ASSEMBLY.Case" result="Passed" /></test-suite></test-run>'
    injection = f"""
        if ($env:CONTROL_FAIL_WORKER -eq $workerName) {{ throw 'Controlled shard failure.' }}
        if ($TestMode -eq 'editmode') {{
            $assembly = if ($ProjectScope -eq 'shard-1') {{ 'Shard.dll' }} else {{ 'Main.dll' }}
            $xml = '{xml}'.Replace('ASSEMBLY', $assembly)
            [IO.File]::WriteAllText((Join-Path $ArtifactsPath 'results.xml'), $xml)
        }}
"""
    script = script.replace(marker, injection + marker)
    runner.write_text(script, encoding="utf-8")
    primary = modes[0]
    modes[0] = Mode(primary.name, {**primary.parameters, "AssemblyNames": "Main"})
    shard = Mode(
        "editmode_shard",
        {
            **primary.parameters,
            "ProjectScope": "shard-1",
            "AssemblyNames": "Shard",
            "ArtifactsPath": str(tmp_path / "editmode-shard"),
        },
    )
    environment["CONTROL_MODE_COUNT"] = "4"
    environment["CONTROL_FAIL_WORKER"] = "editmode_shard" if failed else ""
    success = run(
        [*modes, shard],
        preparation,
        private=tmp_path,
        shell=shell,
        environment=environment,
        timeout=CONTROL_WATCHDOG_SECONDS,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=5,
    )
    assert success is not failed
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"]["editmode"] == ("failure" if failed else "success")
    assert "editmode_shard" not in receipt["Outcomes"]
    output = capsys.readouterr().out
    if failed:
        # The shard folder moved under the primary before reporting; the report follows it.
        retained_log = tmp_path / "editmode/shards/1/mode-controller.log"
        assert "Unity mode worker editmode_shard exited 1" in output
        assert f"Worker log: {retained_log}\n" in output
        assert "worker log is unavailable" not in output
        assert "Controlled shard failure." in output
    if not failed:
        import xml.etree.ElementTree as ET

        root = ET.parse(tmp_path / "editmode/results.xml").getroot()  # noqa: S314 - local NUnit output or generated test fixtures.
        assert root.get("passed") == "2"
        assert (tmp_path / "editmode/shards/main-results.xml").is_file()


@pytest.mark.parametrize("single", [False, True])
def test_mode_configuration_retains_profiles_builds_and_independent_projects(
    tmp_path: Path, single: bool
) -> None:
    modes = build_modes(
        "6000.6.0f1",
        list(PROFILES),
        PROFILES,
        repository=ROOT,
        workspace=tmp_path / "workspace",
        artifacts=tmp_path / "artifacts",
        session=tmp_path / "session",
        single_threaded=single,
    )
    assert [mode.name for mode in modes] == (
        list(PROFILES) + ([] if single else ["proto_only"]) + ["editmode_isolated"]
    )
    assert len({str(mode.parameters["ArtifactsPath"]) for mode in modes}) == len(modes)
    for mode in modes[:3]:
        options = mode.parameters
        assert options["AssemblyNames"] == PROFILES[mode.name]
        assert options["ProjectRoot"] == str(tmp_path / "workspace")
        assert options["ProjectRootMinimumFreeGb"] == "0"
        assert options["ReleaseCodeOptimization"] is True
        assert options["ReleasePlayerBuild"] is True
        assert options["Il2CppCompilerConfiguration"] == "Release"
        assert options.get("ShareEditorProject", False) == (mode.name == "editmode")
        assert options.get("IsolateCompilationFixtures", False) == (mode.name == "editmode")
        if single:
            assert options["ProjectScope"] == "single-threaded"
            assert options["AdditionalScriptingDefines"] == [
                "SINGLE_THREADED",
                "WALLSTOP_CONCAVE_HULL_STATS",
            ]
            assert "IncludeIntegrations" not in options
        else:
            assert options["IncludeIntegrations"] is True
    assert modes[0].parameters["EditorPhaseGroup"] == "Main"
    isolated = modes[-1].parameters
    assert isolated["EditorPhaseGroup"] == "Isolated"
    assert isolated["AssemblyNames"] == PROFILES["editmode"]
    assert isolated["TestMode"] == "editmode"
    assert isolated["ArtifactsPath"] == str(
        Path(str(modes[0].parameters["ArtifactsPath"])) / "isolated"
    )
    assert isolated["ProjectScope"] == ("single-threaded-isolated" if single else "isolated")
    assert isolated["RepoRoot"] == modes[0].parameters["RepoRoot"]
    assert isolated.get("AdditionalScriptingDefines") == modes[0].parameters.get(
        "AdditionalScriptingDefines"
    )
    assert modes[2].parameters["ManagedStrippingLevel"] == "High"
    if not single:
        proto = modes[3].parameters
        assert proto["TestMode"] == "standalone"
        assert proto["AssemblyNames"] == "WallstopStudios.UnityHelpers.Tests.ProtoOnly"
        assert proto["ProjectScope"] == "proto-only"
        assert proto["AdditionalScriptingDefines"] == ["WALLSTOP_PROTO_ONLY"]
        assert proto["TestCategory"] == ""
        assert "IncludeIntegrations" not in proto


@pytest.mark.parametrize(
    ("selected", "profiles"),
    [
        ([], PROFILES),
        (["editmode", "editmode"], PROFILES),
        (["export"], PROFILES),
        ([False], PROFILES),
        ("editmode", PROFILES),
        (["editmode"], {}),
        (["editmode"], {**PROFILES, "playmode": " "}),
        (["editmode"], {**PROFILES, "extra": "Unexpected"}),
        (["editmode"], {**PROFILES, "playmode": False}),
    ],
)
def test_bad_selection_is_rejected(selected: object, profiles: object) -> None:
    with pytest.raises(ValueError, match="Unity"):
        read_selection(json.dumps(selected), json.dumps(profiles))


def test_selection_limits_and_order() -> None:
    assert read_selection('["standalone","editmode"]', json.dumps(PROFILES))[0] == [
        "standalone",
        "editmode",
    ]
    for raw, profiles in [(" " * 1025, "{}"), ("[]", " " * 65537)]:
        with pytest.raises(ValueError, match="size limit"):
            read_selection(raw, profiles)


def make_control(
    tmp_path: Path,
    unity_version: str = "6000.6.0f1",
    hold_milliseconds: int = DEFAULT_CONTROL_HOLD_MILLISECONDS,
) -> tuple[list[Mode], Mode, dict[str, str], str]:
    shell = shutil.which("pwsh")
    assert shell is not None
    runner = tmp_path / "worker with spaces.ps1"
    helper = str(ROOT / "scripts/unity/lib/license-session.ps1").replace("'", "''")
    runner.write_text(
        """[CmdletBinding()] param([string]$LicenseSessionPath, [switch]$PrepareLicenseOnly, [string]$ArtifactsPath,
        [string]$UnityVersion, [string]$TestMode, [string]$AssemblyNames, [string]$RepoRoot,
        [string]$ProjectRoot, [switch]$ReleaseCodeOptimization, [switch]$ReleasePlayerBuild,
        [string]$Il2CppCompilerConfiguration, [switch]$IncludeIntegrations, [switch]$ShareEditorProject,
        [switch]$IsolateCompilationFixtures, [string]$ManagedStrippingLevel, [string]$ProjectScope,
        [string[]]$AdditionalScriptingDefines, [string]$TestCategory, [switch]$GenerateOnly,
        [double]$ProjectRootMinimumFreeGb = 60, [string]$EditorPhaseGroup = 'All')
        $ErrorActionPreference = 'Stop'
        . 'HELPER'
        $workerName = if ($EditorPhaseGroup -eq 'Isolated') { 'editmode_isolated' } elseif ($ProjectScope -eq 'proto-only') { 'proto_only' } else { $TestMode }
        $expectedWorkers = [int]$env:CONTROL_MODE_COUNT
        if ($GenerateOnly) {
            $null = Read-UnityLicenseSession -Path $LicenseSessionPath -UnityVersion $UnityVersion -EditorPath $env:UNITY_EDITOR_PATH -State activated
            if ($env:CONTROL_INITIALIZATION_FAILURE -eq $TestMode) { throw 'Controlled project initialization failure.' }
            if ($ProjectRootMinimumFreeGb -ne 0) { throw 'Initializer can prune sibling projects.' }
            [IO.File]::WriteAllText((Join-Path $env:CONTROL_EVENTS ($workerName + '.initialized')), '')
            return
        }
        $state = if ($PrepareLicenseOnly) { 'requested' } else { 'activated' }
        $session = Read-UnityLicenseSession -Path $LicenseSessionPath -UnityVersion $UnityVersion -EditorPath $env:UNITY_EDITOR_PATH -State $state
        if ($PrepareLicenseOnly) {
            if ($ProjectRootMinimumFreeGb -ne 60) { throw 'Preparation must prune once before workers start.' }
            if ($env:CONTROL_PREPARATION_FAILURE -eq '1') { throw 'Controlled preparation failure.' }
            Complete-UnityLicenseSession -Path $LicenseSessionPath -Session $session
            return
        }
        if ($ProjectRootMinimumFreeGb -ne 0) { throw 'Worker can prune sibling projects.' }
        if (@(Get-ChildItem -LiteralPath $env:CONTROL_EVENTS -Filter '*.initialized').Count -ne $expectedWorkers) { throw 'Workers started before all projects were prepared.' }
        Write-Host ('Mode diagnostics: ' + $TestMode)
        Write-Host ('Startup cache: ' + $env:XDG_CACHE_HOME)
        Write-Host 'Initialising UDS system complete:'
        [IO.File]::WriteAllText((Join-Path $env:CONTROL_EVENTS ($workerName + '.started')), [string]$PID)
        # Launches serialise to the UDS marker above, so the last starter is legitimately later.
        $watchdog = [Diagnostics.Stopwatch]::StartNew()
        while (@(Get-ChildItem -LiteralPath $env:CONTROL_EVENTS -Filter '*.started').Count -lt [Math]::Min(4, $expectedWorkers)) {
            if ($watchdog.Elapsed.TotalSeconds -ge [int]$env:CONTROL_WATCHDOG_SECONDS) { throw 'Workers did not overlap.' }
            Start-Sleep -Milliseconds 10
        }
        # Stay running briefly after the gate releases, so concurrent workers genuinely
        # overlap now that exits are stamped promptly during startup barriers.
        $holdMilliseconds = if ($env:CONTROL_HOLD_MILLISECONDS) { [int]$env:CONTROL_HOLD_MILLISECONDS } else { 1000 }
        Start-Sleep -Milliseconds $holdMilliseconds
        if ($env:CONTROL_HANG -eq $TestMode) {
            $start = [Diagnostics.ProcessStartInfo]::new($env:CONTROL_PYTHON)
            $start.UseShellExecute = $false
            $start.ArgumentList.Add($env:CONTROL_SLEEPER)
            $child = [Diagnostics.Process]::Start($start)
            [IO.File]::WriteAllText((Join-Path $env:CONTROL_EVENTS ($workerName + '.child')), [string]$child.Id)
            $child.WaitForExit()
        }
        if ($env:CONTROL_KILLED -eq $TestMode) { [Diagnostics.Process]::GetCurrentProcess().Kill() }
        if ($env:CONTROL_SLOW -eq $TestMode) { Start-Sleep -Seconds 5 }
        if ($env:CONTROL_FAIL -eq $TestMode) { throw 'Controlled mode failure.' }
        if ($env:CONTROL_FAIL_PHASE -eq $EditorPhaseGroup) { throw 'Controlled editor phase failure.' }
        if ($EditorPhaseGroup -eq 'Isolated') {
            $parts = @('compilation', 'migration')
            if ([int]$UnityVersion.Split('.')[0] -ge 6000) { $parts += 'idle-editor' }
            foreach ($part in $parts) {
                if ($env:CONTROL_MISSING_EVIDENCE -eq $part) { continue }
                $folder = Join-Path $ArtifactsPath $part
                $null = New-Item -ItemType Directory -Path $folder -Force
                [IO.File]::WriteAllText((Join-Path $folder 'control.txt'), $part)
            }
            if ($env:CONTROL_EXIT_AFTER_EVIDENCE) {
                Write-Host 'Controlled isolated exit after evidence.'
                [Environment]::Exit([int]$env:CONTROL_EXIT_AFTER_EVIDENCE)
            }
        }
        [IO.File]::WriteAllText((Join-Path $ArtifactsPath 'fixture-options.json'), (@{
            RepoRoot = $RepoRoot; AssemblyNames = $AssemblyNames; Mode = $TestMode;
            Scope = $ProjectScope; ShareEditor = [bool]$ShareEditorProject; Defines = $AdditionalScriptingDefines
        } | ConvertTo-Json))
        [IO.File]::WriteAllText((Join-Path $env:CONTROL_EVENTS ($workerName + '.completed')), 'done')
        """.replace("HELPER", helper),
        encoding="utf-8",
    )
    session_path = tmp_path / "session.json"
    identity = {
        name: os.environ.get(name) for name in ("GITHUB_RUN_ID", "GITHUB_RUN_ATTEMPT", "GITHUB_JOB")
    }
    session_path.write_text(
        json.dumps(
            {
                "SchemaVersion": 1,
                "State": "requested",
                "OwnerProcessId": os.getpid(),
                "UnityVersion": unity_version,
                "EditorPath": str(tmp_path / "editor with spaces.exe"),
                "Identity": identity,
            }
        ),
        encoding="utf-8",
    )
    events = tmp_path / "events"
    events.mkdir()
    sleeper = tmp_path / "sleeper with spaces.py"
    sleeper.write_text("import time\ntime.sleep(60)\n", encoding="utf-8")
    environment = dict(
        os.environ,
        UH_MODE_RUNNER=str(runner),
        UH_CENTRAL_LICENSE_RETURN="true",
        UH_UNITY_SESSION_OWNER_PID=str(os.getpid()),
        UNITY_EDITOR_PATH=str(tmp_path / "editor with spaces.exe"),
        CONTROL_EVENTS=str(events),
        CONTROL_PYTHON=sys.executable,
        CONTROL_SLEEPER=str(sleeper),
        CONTROL_MODE_COUNT="3",
        CONTROL_WATCHDOG_SECONDS=str(CONTROL_WATCHDOG_SECONDS),
        CONTROL_HOLD_MILLISECONDS=str(hold_milliseconds),
    )
    modes = [
        Mode(
            name,
            {
                "LicenseSessionPath": str(session_path),
                "ArtifactsPath": str(tmp_path / name),
                "UnityVersion": unity_version,
                "TestMode": name,
                "ProjectRootMinimumFreeGb": "0",
            },
        )
        for name in PROFILES
    ]
    preparation = Mode(
        "prepare",
        {
            key: value
            for key, value in modes[0].parameters.items()
            if key != "ProjectRootMinimumFreeGb"
        }
        | {"PrepareLicenseOnly": True},
    )
    return modes, preparation, environment, shell


@pytest.mark.parametrize("failed", ["", "playmode"])
def test_real_workers_overlap_and_keep_every_outcome(tmp_path: Path, failed: str) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    environment["CONTROL_FAIL"] = failed
    shared_cache = tmp_path / "shared cache"
    environment["XDG_CACHE_HOME"] = str(shared_cache)
    output = tmp_path / "github-output"
    output.write_text("previous=value\n", encoding="utf-8")
    success = run(
        modes,
        preparation,
        private=tmp_path,
        shell=shell,
        environment=environment,
        timeout=CONTROL_WATCHDOG_SECONDS,
        receipt=tmp_path / "receipt.json",
        output=output,
    )
    assert success == (failed == "")
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    expected = {mode.name: "failure" if mode.name == failed else "success" for mode in modes}
    assert receipt["Outcomes"] == expected
    assert receipt["ControllerCompleted"] is True
    startup_caches: set[str] = set()
    for mode in modes:
        diagnostic = (tmp_path / mode.name / "mode-controller.log").read_text(encoding="utf-8")
        assert "#< CLIXML" not in diagnostic
        assert diagnostic.count("Mode diagnostics: " + mode.name) == 1
        if sys.platform == "linux":
            cache = next(
                line.removeprefix("Startup cache: ")
                for line in diagnostic.splitlines()
                if line.startswith("Startup cache: ")
            )
            assert cache != str(shared_cache)
            assert cache not in startup_caches
            assert Path(cache).is_dir()
            startup_caches.add(cache)
    assert environment["XDG_CACHE_HOME"] == str(shared_cache)
    assert receipt["CleanupFailed"] is False
    workers = receipt["Workers"]
    assert len(workers) == 3
    assert all(not worker["Forced"] for worker in workers)
    assert max(worker["StartedAfterSeconds"] for worker in workers) < min(
        worker["EndedAfterSeconds"] for worker in workers
    )
    assert len(list((tmp_path / "events").glob("*.completed"))) == (2 if failed else 3)
    assert output.read_text(encoding="utf-8") == "previous=value\n" + "".join(
        f"{name}={outcome}\n" for name, outcome in expected.items()
    )


@pytest.mark.parametrize("unity_version", ["2022.3.45f1", "6000.6.0f1"])
@pytest.mark.parametrize("failed", ["", "Main", "Isolated"])
@pytest.mark.parametrize("include_proto", [False, True])
def test_editor_halves_require_both_and_publish_fixture_evidence(
    tmp_path: Path,
    failed: str,
    include_proto: bool,
    unity_version: str,
    capsys: pytest.CaptureFixture[str],
) -> None:
    modes, preparation, environment, shell = make_control(tmp_path, unity_version)
    modes[0] = Mode("editmode", {**modes[0].parameters, "EditorPhaseGroup": "Main"})
    isolated = Mode(
        "editmode_isolated",
        {
            **modes[0].parameters,
            "EditorPhaseGroup": "Isolated",
            "ArtifactsPath": str(tmp_path / "editmode/isolated"),
        },
    )
    environment["CONTROL_FAIL_PHASE"] = failed
    selected = [*modes, isolated]
    if include_proto:
        selected.append(
            Mode(
                "proto_only",
                {
                    **modes[2].parameters,
                    "ProjectScope": "proto-only",
                    "ArtifactsPath": str(tmp_path / "proto_only"),
                },
            )
        )
    environment["CONTROL_MODE_COUNT"] = str(len(selected))
    success = run(
        selected,
        preparation,
        private=tmp_path,
        shell=shell,
        environment=environment,
        timeout=CONTROL_WATCHDOG_SECONDS,
        receipt=tmp_path / "receipt.json",
        output=None,
    )
    assert success == (failed == "")
    output = capsys.readouterr().out
    failed_key = {"": "", "Main": "editmode", "Isolated": "editmode_isolated"}[failed]
    if failed_key:
        assert f"::error::Unity mode worker {failed_key} exited 1, " in output
        assert output.count("::error::Unity mode worker ") == 1
        assert "Controlled editor phase failure." in output
    else:
        assert "::error::Unity mode worker " not in output
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    expected = {
        "editmode": "failure" if failed else "success",
        "playmode": "success",
        "standalone": "success",
    }
    if include_proto:
        expected["proto_only"] = "success"
    assert receipt["Outcomes"] == expected
    assert len(receipt["Workers"]) == len(selected)
    assert receipt["ControllerCompleted"] is True
    intervals = sorted(
        [(worker["StartedAfterSeconds"], 1) for worker in receipt["Workers"]]
        + [(worker["EndedAfterSeconds"], -1) for worker in receipt["Workers"]]
    )
    active = 0
    peak = 0
    for _, change in intervals:
        active += change
        peak = max(peak, active)
    assert peak == 4
    assert [worker["Mode"] for worker in receipt["Workers"][:4]] == [
        "editmode",
        "editmode_isolated",
        "standalone",
        "playmode",
    ]
    assert {path.stem for path in (tmp_path / "events").glob("*.started")} == {
        mode.name for mode in selected
    }
    if failed != "Isolated":
        for name in (
            "compilation",
            "migration",
            *(["idle-editor"] if unity_version.startswith("6000") else []),
        ):
            assert (tmp_path / "editmode" / name / "control.txt").read_text(
                encoding="utf-8"
            ) == name
            assert not (tmp_path / "editmode/isolated" / name).exists()


@pytest.mark.parametrize("part", ["compilation", "migration", "idle-editor"])
@pytest.mark.parametrize("damage", ["missing", "conflict"])
def test_isolated_evidence_cannot_be_missing_or_replace_existing_results(
    tmp_path: Path, damage: str, part: str, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    isolated = Mode(
        "editmode_isolated",
        {
            **modes[0].parameters,
            "EditorPhaseGroup": "Isolated",
            "ArtifactsPath": str(tmp_path / "editmode/isolated"),
        },
    )
    environment["CONTROL_MODE_COUNT"] = "4"
    if damage == "missing":
        environment["CONTROL_MISSING_EVIDENCE"] = part
    else:
        destination = tmp_path / "editmode" / part
        destination.mkdir(parents=True)
        (destination / "canary.txt").write_text("preserve", encoding="utf-8")
    watchdog = _WatchdogClock(deadline=600)
    with pytest.raises(RuntimeError, match="evidence is missing or conflicts"):
        run(
            [*modes, isolated],
            preparation,
            private=tmp_path,
            shell=shell,
            environment=environment,
            timeout=600,
            receipt=tmp_path / "receipt.json",
            output=None,
            clock=watchdog.monotonic,
            sleep=watchdog.sleep,
        )
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert set(receipt["Outcomes"].values()) == {"failure"}
    assert {worker["ExitCode"] for worker in receipt["Workers"]} == {0}
    assert "::error::Unity mode worker " not in capsys.readouterr().out
    if damage == "conflict":
        assert (tmp_path / "editmode" / part / "canary.txt").read_text(
            encoding="utf-8"
        ) == "preserve"


@pytest.mark.parametrize("exit_code", [1, 37, -1])
def test_failed_isolated_worker_is_named_before_outcomes_and_publishes_its_evidence(
    tmp_path: Path, exit_code: int, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, environment, shell = make_control(
        tmp_path, hold_milliseconds=SHORT_CONTROL_HOLD_MILLISECONDS
    )
    isolated = Mode(
        "editmode_isolated",
        {
            **modes[0].parameters,
            "EditorPhaseGroup": "Isolated",
            "ArtifactsPath": str(tmp_path / "editmode/isolated"),
        },
    )
    environment["CONTROL_MODE_COUNT"] = "4"
    environment["CONTROL_EXIT_AFTER_EVIDENCE"] = str(exit_code)
    watchdog = _WatchdogClock(deadline=600)
    success = run(
        [*modes, isolated],
        preparation,
        private=tmp_path,
        shell=shell,
        environment=environment,
        timeout=600,
        receipt=tmp_path / "receipt.json",
        output=None,
        clock=watchdog.monotonic,
        sleep=watchdog.sleep,
    )
    assert success is False
    # The Windows worker job reads GetExitCodeProcess as a signed 32-bit value (desktop_worker).
    observed = exit_code if os.name == "nt" else exit_code % 256
    status = f"exited {observed}"
    if observed < 0:
        status += f" (0x{observed & 0xFFFFFFFF:08X})"
    cause = exit_cause(observed)
    if cause:
        status += f" ({cause})"
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["ControllerCompleted"] is True
    assert receipt["Outcomes"] == {
        "editmode": "failure",
        "playmode": "success",
        "standalone": "success",
    }
    worker = next(item for item in receipt["Workers"] if item["Mode"] == "editmode_isolated")
    assert (worker["ExitCode"], worker["Forced"]) == (observed, False)
    output = capsys.readouterr().out
    log = tmp_path / "editmode/isolated/mode-controller.log"
    diagnostic = output.index(
        f"::error::Unity mode worker editmode_isolated {status}, so the editmode "
        f"outcome failed whatever results it saved. Worker log: {log}\n"
    )
    assert output.count("::error::Unity mode worker ") == 1
    assert diagnostic < output.index("Controlled isolated exit after evidence.")
    assert output.index("Controlled isolated exit after evidence.") < output.index(
        "Unity mode outcomes:"
    )
    for part in ("compilation", "migration", "idle-editor"):
        assert (tmp_path / "editmode" / part / "control.txt").read_text(encoding="utf-8") == part
        assert not (tmp_path / "editmode/isolated" / part).exists()


def assert_preparation_rejected(
    tmp_path: Path,
    modes: list[Mode],
    preparation: Mode,
    environment: dict[str, str],
    shell: str,
    *,
    expected_reason: str,
    timeout: float,
) -> None:
    session = tmp_path / "session.json"
    before = session.read_bytes()
    with pytest.raises(RuntimeError, match="license preparation failed"):
        run(
            modes,
            preparation,
            private=tmp_path,
            shell=shell,
            environment=environment,
            timeout=timeout,
            receipt=tmp_path / "receipt.json",
            output=None,
        )
    assert expected_reason in (tmp_path / "activation.log").read_text(encoding="utf-8")
    assert session.read_bytes() == before
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Workers"] == []
    assert receipt["ControllerCompleted"] is False
    assert set(receipt["Outcomes"].values()) == {"failure"}
    assert list((tmp_path / "events").iterdir()) == []


def test_failed_preparation_never_launches_a_mode(tmp_path: Path) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    environment["CONTROL_PREPARATION_FAILURE"] = "1"
    assert_preparation_rejected(
        tmp_path,
        modes,
        preparation,
        environment,
        shell,
        expected_reason="Controlled preparation failure.",
        timeout=CONTROL_WATCHDOG_SECONDS,
    )


def test_failed_initialization_retains_diagnostics_without_launching_workers(
    tmp_path: Path,
) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    environment["CONTROL_INITIALIZATION_FAILURE"] = "playmode"
    with pytest.raises(RuntimeError, match="project initialization failed for playmode"):
        run(
            modes,
            preparation,
            private=tmp_path,
            shell=shell,
            environment=environment,
            timeout=CONTROL_WATCHDOG_SECONDS,
            receipt=tmp_path / "receipt.json",
            output=None,
        )
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Workers"] == []
    assert receipt["ControllerCompleted"] is False
    assert set(receipt["Outcomes"].values()) == {"failure"}
    assert list((tmp_path / "events").glob("*.started")) == []
    assert "Controlled project initialization failure" in (
        tmp_path / "playmode/project-initialization.log"
    ).read_text(encoding="utf-8")


def test_timeout_kills_and_reaps_owned_workers(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    environment["CONTROL_HANG"] = "playmode"
    project = tmp_path / "owned-generated-project"
    project.mkdir()
    (project / "retained.bin").write_bytes(b"workspace-timeout-control")
    holder_ready = tmp_path / "holder-ready"
    sleeper = Path(environment["CONTROL_SLEEPER"])
    sleeper.write_text(
        "import os, time\nfrom pathlib import Path\n"
        f"os.chdir({str(project)!r})\n"
        f"Path({str(holder_ready)!r}).touch()\n"
        "time.sleep(60)\n",
        encoding="utf-8",
    )

    def ready() -> bool:
        return (
            holder_ready.exists()
            and (tmp_path / "events/editmode.completed").exists()
            and (tmp_path / "events/standalone.completed").exists()
        )

    clock = _ProcessEventClock(ready, deadline=30)
    with pytest.raises(TimeoutError):
        run(
            modes,
            preparation,
            private=tmp_path,
            shell=shell,
            environment=environment,
            timeout=30,
            receipt=tmp_path / "receipt.json",
            output=None,
            clock=clock.monotonic,
            sleep=clock.sleep,
        )
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["CleanupFailed"] is False
    assert receipt["ControllerCompleted"] is False
    assert len(receipt["Workers"]) == 3
    hung = next(item for item in receipt["Workers"] if item["Mode"] == "playmode")
    assert hung["Forced"] is True
    assert hung["ExitCode"] != 0
    output = capsys.readouterr().out
    assert output.count("::error::Unity mode worker ") >= 1
    diagnostic = output.index(
        "::error::Unity mode worker playmode was stopped by the controller, so the playmode "
        f"outcome failed whatever results it saved. Worker log: {tmp_path / 'playmode'}"
    )
    assert (
        diagnostic
        < output.index("Mode diagnostics: playmode")
        < output.index("Unity mode outcomes:")
    )
    assert set(receipt["Outcomes"].values()) == {"failure"}
    assert len(list((tmp_path / "events").glob("*.completed"))) == 2
    assert holder_ready.exists()
    retained = project.rename(tmp_path / "retained-generated-project")
    assert (retained / "retained.bin").read_bytes() == b"workspace-timeout-control"
    child_id = int((tmp_path / "events/playmode.child").read_text(encoding="utf-8"))
    if os.name == "nt":
        status = subprocess.run(
            [
                shell,
                "-NoProfile",
                "-Command",
                f"if ($null -ne (Get-Process -Id {child_id} -ErrorAction SilentlyContinue)) {{ exit 1 }}",
            ],
            capture_output=True,
            check=False,
            timeout=20,
        )
        assert status.returncode == 0
    else:
        status_path = Path(f"/proc/{child_id}/stat")
        assert not status_path.exists() or status_path.read_text().rsplit(")", 1)[
            1
        ].strip().startswith("Z")


@pytest.mark.parametrize(
    ("prefix", "expected_prefix"),
    [
        (0, "first line\n"),
        (
            WORKER_LOG_TAIL_BYTES // 2,
            "\0" * (WORKER_LOG_TAIL_BYTES // 2) + "first line\n",
        ),
        (WORKER_LOG_TAIL_BYTES, ""),
        (64 * 1024 * 1024, ""),
    ],
)
def test_worker_log_tail_is_bounded_line_aligned_and_redacted(
    tmp_path: Path, prefix: int, expected_prefix: str
) -> None:
    log = tmp_path / "mode-controller.log"
    with log.open("wb") as stream:
        stream.truncate(prefix)
        stream.seek(prefix)
        stream.write(b"first line\nserial SC-ABCD-EFGH-IJKL-MNOP-QRST in use\nlast line \xff\n")
    tail = read_log_tail(log)
    assert len(tail.encode("utf-8")) <= WORKER_LOG_TAIL_BYTES
    assert tail == expected_prefix + "serial <redacted:unity-serial> in use\nlast line \ufffd\n"


@pytest.mark.parametrize(
    ("content", "expected"),
    [
        (b"x" * 9000, b"x" * WORKER_LOG_TAIL_BYTES),
        (
            b"progress-1%\r" * 1000,
            (b"progress-1%\r" * 1000)[-WORKER_LOG_TAIL_BYTES:].partition(b"\r")[2],
        ),
        (b"\n" + b"y" * WORKER_LOG_TAIL_BYTES, b"y" * WORKER_LOG_TAIL_BYTES),
    ],
    ids=[
        "one long line",
        "carriage-return progress",
        "newline just before the window",
    ],
)
def test_worker_log_tail_keeps_a_window_without_a_line_break(
    tmp_path: Path, content: bytes, expected: bytes
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(content)
    tail = read_log_tail(log)
    assert tail.encode("utf-8") == expected


CUT_VALUE = "S3cr3tValueThatMustNotAppear0123456789"


@pytest.mark.parametrize(
    ("head", "body"),
    [
        ("Access", f" token: {CUT_VALUE}\r"),
        ("UNITY_PASSWOR", f"D = {CUT_VALUE}\r"),
        ("Authorization: Bearer", f" {CUT_VALUE}\r"),
        (f'{{"token": "ghp_{"A" * 10}', f'{"A" * 26}","x":"'),
        (
            "-----BEGIN PRIVATE KEY-----\n",
            f"{CUT_VALUE}a\n{CUT_VALUE}b\n-----END PRIVATE KEY-----\n",
        ),
    ],
    ids=[
        "split prefix",
        "split variable name",
        "split bearer",
        "no whitespace",
        "key body",
    ],
)
def test_worker_log_tail_redacts_before_cutting_the_window(
    tmp_path: Path, head: str, body: str
) -> None:
    # The pattern prefix ends one byte before the printed window starts.
    filler = "z" * (WORKER_LOG_TAIL_BYTES - len(body.encode("utf-8")))
    log = tmp_path / "mode-controller.log"
    log.write_text("start\n" + head + body + filler, encoding="utf-8")
    tail = read_log_tail(log)
    assert len(tail.encode("utf-8")) <= WORKER_LOG_TAIL_BYTES
    assert CUT_VALUE not in tail
    assert "AAAA" not in tail


KEY_LINE = "MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7" + "k" * 12
KEY_LAST_LINE = "Zm9vYmFyMTIzNDU2Nzg5MA=="


@pytest.mark.parametrize(
    ("lines", "closed", "indent"),
    [
        (4, True, ""),
        (WORKER_LOG_TAIL_BYTES // 65 * 3, True, ""),
        (WORKER_LOG_TAIL_BYTES // 65 * 3, False, ""),
        (4, True, "    "),
        (WORKER_LOG_TAIL_BYTES // 69 * 3, False, "\t"),
        (WORKER_LOG_TAIL_BYTES // 65 * 3, None, ""),
    ],
    ids=[
        "begin just outside the read",
        "body crosses the read",
        "body fills the read",
        "indented body crosses the read",
        "indented body fills the read",
        "log ends inside the body",
    ],
)
def test_worker_log_tail_redacts_key_bodies_whose_begin_is_outside_the_read(
    tmp_path: Path, lines: int, closed: bool | None, indent: str
) -> None:
    body = f"{indent}{KEY_LINE}\n" * lines
    if closed is None:
        # The worker stopped mid-key: a short fragment, no END marker, nothing after it.
        log = tmp_path / "mode-controller.log"
        log.write_bytes(f"start\n-----BEGIN PRIVATE KEY-----\n{body}{KEY_LAST_LINE}".encode())
        tail = read_log_tail(log)
        assert KEY_LINE not in tail
        assert KEY_LAST_LINE not in tail
        return
    if closed:
        body += f"{indent}{KEY_LAST_LINE}\n{indent}-----END PRIVATE KEY-----\n"
    # Fill so the BEGIN marker lands before the doubled read window.
    filler = "x" * (2 * WORKER_LOG_TAIL_BYTES - len(body.encode("utf-8")) + 64)
    filler = "\n".join(filler[i : i + 100] for i in range(0, len(filler), 100)) + "\n"
    log = tmp_path / "mode-controller.log"
    log.write_bytes(
        f"start\n-----BEGIN PRIVATE KEY-----\n{filler if lines == 4 else ''}{body}tail line\n".encode()
    )
    tail = read_log_tail(log)
    assert "BEGIN PRIVATE KEY" not in tail
    assert KEY_LINE not in tail
    assert KEY_LAST_LINE not in tail
    assert tail.endswith("tail line\n")


def test_worker_log_tail_keeps_ordinary_lines_above_a_mentioned_end_marker(
    tmp_path: Path,
) -> None:
    lines = "".join(f"line {i}: NullReferenceException in Foo.Bar\n" for i in range(300))
    log = tmp_path / "mode-controller.log"
    log.write_bytes(f"{lines}parsing -----END RSA PRIVATE KEY----- ok\nfinal\n".encode())
    tail = read_log_tail(log)
    assert "line 299: NullReferenceException in Foo.Bar\n" in tail
    assert "<redacted" not in tail


def test_worker_log_tail_redacts_email_addresses(tmp_path: Path) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"Licensing user Some.Person@Example.com signed in\n")
    assert read_log_tail(log) == "Licensing user <redacted:email-address> signed in\n"


@pytest.mark.parametrize(
    "line",
    [
        "Library/PackageCache/com.unity.test-framework@7a3849e09bd0/UnityEngine.TestRunner/a.cs\n",
        "Resolved com.unity.ugui@2.0.0 from the registry\n",
    ],
)
def test_worker_log_tail_keeps_package_references(tmp_path: Path, line: str) -> None:
    log = tmp_path / "mode-controller.log"
    # Bytes, not text: text mode writes CRLF on Windows and the tail returns bytes as written.
    log.write_bytes(line.encode("utf-8"))
    assert read_log_tail(log) == line


def test_artifact_redaction_keeps_email_addresses_so_recorded_hashes_hold() -> None:
    # Retained players ship Mono's browscap.ini and help pages, which contain addresses; the
    # WProto acceptance reverify hashes them after artifact redaction.
    line = "Exabot@exava.com lluis@ximian.com\n"
    assert redact_credentials(line)[0] == line


@pytest.mark.parametrize(
    ("code", "expected"),
    [
        (1, "exited 1"),
        (0x7FFFFFFF, "exited 2147483647"),
        (0xC0000005, "exited 3221225477 (0xC0000005)"),
        (-1073741819, "exited -1073741819 (0xC0000005)"),
        (-1, "exited -1 (0xFFFFFFFF)"),
        (None, "exited None"),
    ],
)
def test_exit_description_adds_hex_for_windows_status_codes(
    code: int | None, expected: str
) -> None:
    assert describe_exit(code) == expected


class StubProcess:
    def __init__(self, returncode: int | None) -> None:
        # Far above Linux's pid_max: no accidental stop() can signal a real process or
        # process group (especially PID/PGID 1, which owns the container and dockerd).
        self.pid = 2_147_483_647
        self.returncode = returncode

    def poll(self) -> int | None:
        return self.returncode

    def wait(self, timeout: float | None = None) -> int:
        del timeout
        return cast("int", self.returncode)


def test_stop_never_signals_pid_one_or_an_unowned_process_group(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    mode = Mode("standalone", {"ArtifactsPath": str(tmp_path)})
    killed_groups: list[tuple[int, int]] = []

    def record_killpg(group: int, sig: int) -> None:
        killed_groups.append((group, sig))

    def shifted_process_group(pid: int) -> int:
        return pid + 1

    def same_process_group(pid: int) -> int:
        return pid

    monkeypatch.setattr(os, "killpg", record_killpg, raising=False)
    invalid = Worker(mode, StubProcess(None), 0.0)
    invalid.process.pid = 1
    with pytest.raises(RuntimeError, match="invalid process id"):
        stop(invalid)
    assert killed_groups == []
    assert invalid.forced is False
    exited_invalid = Worker(mode, StubProcess(0), 0.0)
    exited_invalid.process.pid = 0
    with pytest.raises(RuntimeError, match="invalid process id"):
        stop(exited_invalid)
    assert killed_groups == []
    if sys.platform != "win32":
        foreign = Worker(mode, StubProcess(None), 0.0)
        foreign.process.pid = 424_242
        monkeypatch.setattr(os, "getpgid", shifted_process_group)
        with pytest.raises(RuntimeError, match="Refusing to signal process group"):
            stop(foreign)
        assert killed_groups == []
        assert foreign.forced is False
        owned = Worker(mode, StubProcess(None), 0.0)
        owned.process.pid = 424_242
        monkeypatch.setattr(os, "getpgid", same_process_group)
        stop(owned)
        assert killed_groups == [(424_242, signal.SIGKILL)]
        assert owned.forced is True


@pytest.mark.parametrize(
    ("returncode", "forced", "status"),
    [
        (0, False, None),
        (1, False, "exited 1"),
        (-1, False, "exited -1 (0xFFFFFFFF)"),
        (0xC0000005, False, "exited 3221225477 (0xC0000005)"),
        (-9, True, "was stopped by the controller"),
    ],
)
def test_failed_worker_diagnostic_names_worker_and_fences_its_log(
    tmp_path: Path,
    returncode: int,
    forced: bool,
    status: str | None,
    capsys: pytest.CaptureFixture[str],
) -> None:
    folder = tmp_path / "editmode-single-threaded/isolated"
    folder.mkdir(parents=True)
    (folder / "mode-controller.log").write_text(
        "::error::injected by the log\nworker tail line\n", encoding="utf-8"
    )
    mode = Mode("editmode_isolated", {"ArtifactsPath": str(folder)}, output_prefix="st_")
    report_failed_workers([Worker(mode, StubProcess(returncode), 0.0, 1.0, forced)])
    output = capsys.readouterr().out
    if status is None:
        assert output == ""
        return
    lines = output.splitlines()
    cause = None if forced else exit_cause(returncode)
    if cause:
        status += f" ({cause})"
    assert lines[0] == (
        f"::error::Unity mode worker st_editmode_isolated {status}, so the st_editmode outcome "
        f"failed whatever results it saved. Worker log: {folder / 'mode-controller.log'}"
    )
    assert lines[1].startswith("::group::")
    assert lines[2].startswith("::stop-commands::uh-stop-commands-")
    token = lines[2].removeprefix("::stop-commands::")
    assert lines[3:6] == ["::error::injected by the log", "worker tail line", ""]
    assert lines[6:] == [f"::{token}::", "::endgroup::"]


@pytest.mark.parametrize(
    ("code", "platform", "expected"),
    [
        (0, "win32", None),
        (1, "win32", None),
        (3, "win32", "an exit code the worker script does not produce"),
        (None, "win32", None),
        (
            -1,
            "win32",
            "TerminateProcess records for .NET Process.Kill",
        ),
        (
            0xFFFFFFFF,
            "win32",
            "TerminateProcess records for .NET Process.Kill",
        ),
        (0xC0000005, "win32", "access violation"),
        (-1073741819, "win32", "access violation"),
        (0xC00000FD, "win32", "stack overflow"),
        (0xC0000409, "win32", "failed fast"),
        (0xC0000142, "win32", "failed to initialize"),
        (0xE0434352, "win32", "unhandled .NET exception"),
        (0, "linux", None),
        (1, "linux", None),
        (37, "linux", "an exit code the worker script does not produce"),
        (-9, "linux", "killed it with SIGKILL"),
        (-15, "linux", "killed it with SIGTERM"),
        (-200, "linux", "killed it with signal 200"),
    ],
)
def test_exit_cause_names_codes_the_worker_script_cannot_produce(
    code: int | None, platform: str, expected: str | None
) -> None:
    cause = exit_cause(code, platform)
    if expected is None:
        assert cause is None
    else:
        assert cause is not None
        assert expected in cause


class ScriptedProcess(StubProcess):
    """Running for `polls` polls, then exited with `final`."""

    returncode: int | None

    def __init__(self, final: int, polls: int) -> None:
        super().__init__(None)
        self.final = final
        self.polls = polls

    def poll(self) -> int | None:
        if self.polls > 0:
            self.polls -= 1
            return None
        self.returncode = self.final
        return self.final


def test_wait_reports_each_exit_once_while_other_workers_still_run(
    tmp_path: Path,
) -> None:
    early = Worker(
        Mode("standalone", {"ArtifactsPath": str(tmp_path)}),
        ScriptedProcess(-1, 1),
        0.0,
    )
    late = Worker(Mode("playmode", {"ArtifactsPath": str(tmp_path)}), ScriptedProcess(0, 12), 0.0)
    seen: list[tuple[str, bool]] = []

    def on_exit(worker: Worker) -> None:
        running = late.ended is None
        seen.append((worker.mode.key, running))

    wait([early, late], time.monotonic() + 30, on_exit=on_exit)
    assert seen == [("standalone", True), ("playmode", False)]
    assert early.ended is not None
    assert late.ended is not None
    assert early.ended <= late.ended


@pytest.mark.parametrize(
    ("returncode", "reported", "captured"),
    [
        (0, False, False),
        (1, True, False),
        (-1, True, True),
        (0xC0000005, True, True),
    ],
)
def test_worker_exit_is_reported_when_it_happens(
    tmp_path: Path,
    returncode: int,
    reported: bool,
    captured: bool,
    capsys: pytest.CaptureFixture[str],
) -> None:
    worker = Worker(
        Mode("standalone", {"ArtifactsPath": str(tmp_path)}),
        StubProcess(returncode),
        5.0,
        19.0,
    )
    seen: list[Worker] = []
    note_worker_exit(worker, seen.append)
    output = capsys.readouterr().out
    assert seen == ([worker] if captured else [])
    if not reported:
        assert output == ""
        return
    line = output.splitlines()[0]
    assert line.startswith(f"Unity mode worker standalone {describe_exit(returncode)} at ")
    assert ", 14 s after it started" in line
    cause = exit_cause(returncode)
    assert line.endswith(f": {cause}." if cause else "started.")


def test_a_failing_evidence_capture_never_escapes_the_exit_note(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    worker = Worker(Mode("standalone", {"ArtifactsPath": str(tmp_path)}), StubProcess(-1), 0.0, 1.0)

    def capture(_worker: Worker) -> None:
        raise UnicodeEncodeError("cp1252", "\u2603", 0, 1, "unmappable")

    note_worker_exit(worker, capture)
    assert capsys.readouterr().out.splitlines()[-1] == (
        "Host evidence for standalone failed: UnicodeEncodeError"
    )


def test_wait_launches_every_pending_mode_when_workers_exit_at_once(
    tmp_path: Path,
) -> None:
    pending = ["editmode", "editmode_isolated", "playmode", "standalone"]
    workers: list[Worker] = []

    def refill() -> bool:
        while pending:
            if sum(worker.ended is None for worker in workers) >= 1:
                return True
            mode = Mode(pending.pop(0), {"ArtifactsPath": str(tmp_path)})
            # Exits before wait() records anything, like a worker that fails at startup.
            workers.append(Worker(mode, StubProcess(0), 0.0))
        return False

    wait(workers, time.monotonic() + 30, refill)
    assert pending == []
    assert [worker.mode.name for worker in workers] == [
        "editmode",
        "editmode_isolated",
        "playmode",
        "standalone",
    ]
    assert all(worker.ended is not None for worker in workers)


class FakeStartupClock:
    """Monotonic time advanced only by the sleeps handed to await_worker_startup."""

    def __init__(self) -> None:
        self.now = 0.0
        self.sleeps: list[float] = []

    def monotonic(self) -> float:
        return self.now

    def sleep(self, seconds: float) -> None:
        self.sleeps.append(seconds)
        self.now += seconds


class FlushRefusingStream(io.BytesIO):
    def flush(self) -> None:
        raise OSError("controlled flush fault")


def startup_worker(tmp_path: Path, process: StubProcess) -> Worker:
    return Worker(Mode("editmode", {"ArtifactsPath": str(tmp_path)}), process, 0.0)


def test_worker_startup_is_ready_at_once_when_marker_already_present(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_text(f"Library Redirect Path: Library/\n{UDS_READY} done\n", encoding="utf-8")
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        stream=FlushRefusingStream(),
        budget_seconds=5,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.READY
    assert clock.sleeps == []
    assert worker.ended is None


def test_worker_startup_waits_for_the_marker_before_returning(tmp_path: Path) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"Library Redirect Path: Library/\nstarting\n")
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()

    def sleep(seconds: float) -> None:
        clock.sleep(seconds)
        if len(clock.sleeps) == 3:
            with log.open("ab") as stream:
                stream.write(f"{UDS_READY} done\n".encode())

    result = await_worker_startup(
        worker, log, budget_seconds=30, clock=clock.monotonic, sleep=sleep
    )
    assert result is WorkerStartup.READY
    # Three sleeps prove the helper polled on while the marker was absent.
    assert clock.sleeps == [0.25, 0.25, 0.25]
    assert log_contains(log, UDS_READY)
    assert worker.process.poll() is None
    assert worker.ended is None


def test_worker_startup_returns_exited_without_burning_its_budget(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"starting\n")
    worker = startup_worker(tmp_path, ScriptedProcess(1, 2))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker, log, budget_seconds=30, clock=clock.monotonic, sleep=clock.sleep
    )
    assert result is WorkerStartup.EXITED
    assert clock.sleeps == [0.25, 0.25]
    assert clock.now < 30
    assert worker.ended is None


def phase_id(value: int) -> str:
    return f"{value:032x}"


def phase_begin(ordinal: int, phase: str, invocation: str, uds: str = "required") -> str:
    return f"[uh-editor-phase-v1] begin ordinal={ordinal} id={invocation} phase={phase} uds={uds}\n"


def phase_end(ordinal: int, phase: str, invocation: str) -> str:
    return f"[uh-editor-phase-v1] end ordinal={ordinal} id={invocation} phase={phase}\n"


COMPATIBILITY_BUILDS = (
    ("2021.3.45f1", "0da89fac8e79"),
    ("2022.3.45f1", "a13dfa44d684"),
    ("6000.5.2f1", "eb73d3b415a1"),
)
REFRESH_START = "Application.AssetDatabase Initial Refresh Start\n"
REFRESH_END = "Application.AssetDatabase Initial Refresh End\n"
COMPATIBILITY_BANNER = "Initialize engine version: 2021.3.45f1 (0da89fac8e79)\n"
COMPATIBILITY_REFRESH = COMPATIBILITY_BANNER + REFRESH_START + REFRESH_END


@pytest.mark.parametrize(("version", "revision"), COMPATIBILITY_BUILDS)
def test_compatibility_startup_requires_a_complete_initial_refresh_line(
    tmp_path: Path, version: str, revision: str
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_text(
        phase_begin(1, "test", phase_id(1))
        + f"Initialize engine version: {version} ({revision})\n"
        + REFRESH_START
        + "Compiling scripts\n"
        + REFRESH_END.rstrip(),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    worker.mode.parameters["UnityVersion"] = version
    clock = FakeStartupClock()

    def sleep(seconds: float) -> None:
        clock.sleep(seconds)
        with log.open("ab") as stream:
            stream.write(b"\r\n")

    result = await_worker_startup(worker, log, budget_seconds=1, clock=clock.monotonic, sleep=sleep)
    assert result is WorkerStartup.READY
    assert clock.sleeps == [0.25]


@pytest.mark.parametrize(
    ("version", "lines"),
    [
        (
            "6000.6.0f1",
            "Initialize engine version: 6000.6.0f1 (f7f8ed4d1e24)\n" + REFRESH_START + REFRESH_END,
        ),
        ("6000.5.2f1", COMPATIBILITY_REFRESH),
        ("2021.3.45f1", COMPATIBILITY_REFRESH.replace("0da89fac8e79", "aaaaaaaaaaaa")),
        ("2021.3.45f1", REFRESH_START + REFRESH_END),
        ("2021.3.45f1", COMPATIBILITY_BANNER + REFRESH_END + REFRESH_START),
        ("2021.3.45f1", COMPATIBILITY_BANNER + REFRESH_START + "message: " + REFRESH_END),
        ("2021.3.45f1", COMPATIBILITY_REFRESH + phase_begin(2, "build", phase_id(2))),
        (
            "2021.3.45f1",
            COMPATIBILITY_BANNER
            + REFRESH_START
            + phase_begin(2, "build", phase_id(2))
            + REFRESH_END,
        ),
        ("2021.3.45f1", phase_end(1, "test", phase_id(1)) + COMPATIBILITY_REFRESH),
        (
            "2021.3.45f1",
            phase_begin(2, "native-startup-probe", phase_id(2), "none") + COMPATIBILITY_REFRESH,
        ),
        ("2021.3.45f1", "MDB_CORRUPTED\n" + COMPATIBILITY_REFRESH),
        ("2021.3.45f1", COMPATIBILITY_REFRESH + "Failed to initialise UDS client\n"),
    ],
    ids=[
        "latest-needs-uds",
        "wrong-editor",
        "wrong-revision",
        "missing-banner",
        "out-of-order",
        "quoted",
        "previous-phase",
        "split-phases",
        "after-end",
        "native-probe",
        "corrupt",
        "client-failed",
    ],
)
def test_compatibility_startup_rejects_untrusted_refresh_evidence(
    tmp_path: Path, version: str, lines: str
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_text(phase_begin(1, "test", phase_id(1)) + lines, encoding="utf-8")
    worker = startup_worker(tmp_path, StubProcess(None))
    worker.mode.parameters["UnityVersion"] = version
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker, log, budget_seconds=1, clock=clock.monotonic, sleep=clock.sleep
    )
    assert result is WorkerStartup.TIMED_OUT
    assert clock.now == 1
    # Only a genuine UDS startup marker changes DataStore repair eligibility.
    for signature in run_ci_modes.UDS_FAILURE_SIGNATURES:
        if signature in lines:
            assert uds_failure_signature(log) == signature


def test_compatibility_native_startup_crash_waits_for_the_recovery_phase(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    # The PowerShell watchdog owns Asset Database recovery. A retry has its own
    # invocation, and a native lock failure does not qualify for a DataStore repair.
    log.write_text(
        phase_begin(1, "build", phase_id(1))
        + COMPATIBILITY_BANNER
        + REFRESH_START
        + "[Error] Failed to initialise lock:\nucommand_buffer_connect\n"
        + "[Error] Tried to create a new semaphore handle\n"
        + "uds_sharedmutex_init\nInitializeAssetDatabaseV2\n"
        + phase_end(1, "build", phase_id(1))
        + phase_begin(2, "build", phase_id(2)),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    worker.mode.parameters["UnityVersion"] = "2021.3.45f1"
    clock = FakeStartupClock()

    def sleep(seconds: float) -> None:
        clock.sleep(seconds)
        with log.open("ab") as stream:
            stream.write(
                (REFRESH_END if len(clock.sleeps) == 1 else COMPATIBILITY_REFRESH).encode()
            )

    result = await_worker_startup(worker, log, budget_seconds=1, clock=clock.monotonic, sleep=sleep)
    assert result is WorkerStartup.READY
    assert clock.sleeps == [0.25, 0.25]
    assert uds_failure_signature(log) is None


def test_worker_startup_does_not_reuse_an_earlier_editor_phases_ready_marker(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    first = phase_id(1)
    second = phase_id(2)
    log.write_text(
        phase_begin(1, "configure", first)
        + f"{UDS_READY} configure ready\n"
        + phase_end(1, "configure", first)
        + phase_begin(2, "build", second),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()

    def sleep(seconds: float) -> None:
        clock.sleep(seconds)
        if len(clock.sleeps) == 3:
            with log.open("ab") as stream:
                stream.write(f"{UDS_READY} build ready\n".encode())

    result = await_worker_startup(
        worker, log, budget_seconds=30, clock=clock.monotonic, sleep=sleep
    )
    assert result is WorkerStartup.READY
    assert clock.sleeps == [0.25, 0.25, 0.25]


def test_worker_startup_times_out_when_only_an_earlier_phase_was_ready(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    first = phase_id(1)
    second = phase_id(2)
    log.write_text(
        phase_begin(1, "configure", first)
        + f"{UDS_READY} configure ready\n"
        + phase_end(1, "configure", first)
        + phase_begin(2, "build", second),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        budget_seconds=1.0,
        poll_seconds=0.25,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.TIMED_OUT
    assert clock.sleeps == [0.25] * 4


def test_worker_startup_auxiliary_ready_marker_does_not_satisfy_required_barrier(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    invocation = phase_id(1)
    log.write_text(
        phase_begin(1, "license-return", invocation, "none")
        + f"{UDS_READY} auxiliary ready\n"
        + phase_end(1, "license-return", invocation),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        budget_seconds=1.0,
        poll_seconds=0.25,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.TIMED_OUT


def test_worker_startup_keeps_required_phase_ready_after_auxiliary_phase_begins(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    configure = phase_id(1)
    cleanup = phase_id(2)
    log.write_text(
        phase_begin(1, "configure", configure)
        + f"{UDS_READY} configure ready\n"
        + phase_end(1, "configure", configure)
        + phase_begin(2, "license-return", cleanup, "none"),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        budget_seconds=30,
        poll_seconds=0.25,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.READY
    assert clock.sleeps == []


def test_worker_startup_waits_for_a_project_phase_after_auxiliary_editor_phases(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    probe = phase_id(1)
    configure = phase_id(2)
    log.write_text(
        phase_begin(1, "native-startup-probe", probe, "none")
        + phase_end(1, "native-startup-probe", probe)
        + phase_begin(2, "configure", configure),
        encoding="utf-8",
    )
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()

    def sleep(seconds: float) -> None:
        clock.sleep(seconds)
        if len(clock.sleeps) == 2:
            with log.open("ab") as stream:
                stream.write(f"{UDS_READY} configure ready\n".encode())

    result = await_worker_startup(
        worker, log, budget_seconds=30, clock=clock.monotonic, sleep=sleep
    )
    assert result is WorkerStartup.READY
    assert clock.sleeps == [0.25, 0.25]


def test_worker_startup_times_out_after_its_budget_without_the_marker(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"starting\n")
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        budget_seconds=1.0,
        poll_seconds=0.25,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.TIMED_OUT
    assert clock.now == pytest.approx(1.0)
    assert clock.sleeps == [0.25] * 4
    assert worker.process.poll() is None


def test_worker_startup_raises_when_the_overall_deadline_expires_first(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"starting\n")
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    with pytest.raises(TimeoutError, match="Unity mode deadline expired"):
        await_worker_startup(
            worker,
            log,
            budget_seconds=30,
            deadline=0.5,
            poll_seconds=0.25,
            clock=clock.monotonic,
            sleep=clock.sleep,
        )
    assert clock.now == pytest.approx(0.5)


def test_worker_startup_treats_an_unreadable_log_as_not_ready(tmp_path: Path) -> None:
    log = tmp_path / "mode-controller.log"
    log.mkdir()
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        budget_seconds=0.5,
        poll_seconds=0.25,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.TIMED_OUT
    assert clock.sleeps == [0.25, 0.25]


@pytest.mark.parametrize("poll_seconds", [0.0, -1.0])
def test_worker_startup_rejects_a_nonpositive_poll_interval(
    tmp_path: Path, poll_seconds: float
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"starting\n")
    worker = startup_worker(tmp_path, StubProcess(None))
    with pytest.raises(ValueError, match="poll interval"):
        await_worker_startup(worker, log, poll_seconds=poll_seconds)


def test_worker_startup_runs_on_poll_before_raising_at_the_deadline(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"starting\n")
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    calls: list[float] = []

    def on_poll() -> None:
        calls.append(clock.now)

    with pytest.raises(TimeoutError, match="Unity mode deadline expired"):
        await_worker_startup(
            worker,
            log,
            budget_seconds=30,
            deadline=0.5,
            poll_seconds=0.25,
            clock=clock.monotonic,
            sleep=clock.sleep,
            on_poll=on_poll,
        )
    # The deadline iteration polls first and again immediately before raising, so
    # exits are recorded before the raise even if one lands during that iteration.
    assert calls == [0.0, 0.25, 0.5, 0.5]


def test_worker_startup_deadline_beats_a_marker_present_at_the_deadline(
    tmp_path: Path,
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_text(f"{UDS_READY} done\n", encoding="utf-8")
    worker = startup_worker(tmp_path, StubProcess(None))
    clock = FakeStartupClock()
    calls: list[float] = []

    def on_poll() -> None:
        calls.append(clock.now)

    with pytest.raises(TimeoutError, match="Unity mode deadline expired"):
        await_worker_startup(
            worker,
            log,
            budget_seconds=30,
            deadline=0.0,
            clock=clock.monotonic,
            sleep=clock.sleep,
            on_poll=on_poll,
        )
    assert calls == [0.0, 0.0]
    assert clock.sleeps == []


def test_worker_startup_exited_beats_the_deadline(tmp_path: Path) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"starting\n")
    worker = startup_worker(tmp_path, StubProcess(1))
    clock = FakeStartupClock()
    result = await_worker_startup(
        worker,
        log,
        budget_seconds=30,
        deadline=0.0,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert result is WorkerStartup.EXITED
    assert clock.sleeps == []


class StartupScriptedProcess(StubProcess):
    """Runs for `exit_polls` polls, writing the UDS marker at `marker_polls` if it has one."""

    returncode: int | None

    def __init__(
        self,
        write_marker: Callable[[], None],
        marker_polls: int | None,
        exit_polls: int,
        exit_code: int = 0,
        on_exit: Callable[[], None] | None = None,
    ) -> None:
        super().__init__(None)
        self._write_marker = write_marker
        self._marker_polls = marker_polls
        self._exit_polls = exit_polls
        self._exit_code = exit_code
        self._on_exit = on_exit
        self.polls = 0
        self.marker_written = False

    def poll(self) -> int | None:
        self.polls += 1
        if (
            not self.marker_written
            and self._marker_polls is not None
            and self.polls >= self._marker_polls
        ):
            self.marker_written = True
            self._write_marker()
        if self.polls >= self._exit_polls:
            if self.returncode is None and self._on_exit is not None:
                self._on_exit()
            self.returncode = self._exit_code
            return self._exit_code
        return None


class FakeLaunches:
    """Stand-in launch() for run(): scripted real workers follow `scripts` in launch order.

    Each script is (marker_polls, exit_polls, exit_code) for one StartupScriptedProcess;
    real workers beyond the scripts exit at once. Snapshots at every launch record whether
    the editmode and standalone logs held the marker yet, and each scripted worker's poll
    count so far.
    """

    def __init__(
        self,
        tmp_path: Path,
        scripts: list[tuple[int | None, int, int]],
        clock: Callable[[], float] = time.monotonic,
    ) -> None:
        self._tmp_path = tmp_path
        self._scripts = scripts
        self._clock = clock
        self.modes: list[str] = []
        self.launch_times: list[float] = []
        self.marker_seen_at_launch: list[bool] = []
        self.second_marker_seen_at_launch: list[bool] = []
        self.first_polls_at_launch: list[int] = []
        self.second_polls_at_launch: list[int] = []
        self.first_ended_at_launch: list[bool] = []
        self.processes: list[StartupScriptedProcess] = []
        self.first_process: StartupScriptedProcess | None = None
        self.second_process: StartupScriptedProcess | None = None
        self.second_marker_written_with_first_ended: bool | None = None
        self._first_worker: Worker | None = None
        self._second_worker: Worker | None = None

    @property
    def first_worker(self) -> Worker | None:
        return self._first_worker

    @property
    def second_worker(self) -> Worker | None:
        return self._second_worker

    def _log_has_marker(self, folder: str) -> bool:
        log = self._tmp_path / folder / "mode-controller.log"
        if not log.is_file():
            return False
        try:
            return UDS_READY in log.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            return False

    def launch(
        self,
        mode: Mode,
        _directory: Path,
        _shell: str,
        _environment: dict[str, str],
        stream: BinaryIO,
        _job: object,
    ) -> Worker:
        self.modes.append(mode.key)
        self.launch_times.append(self._clock())
        self.marker_seen_at_launch.append(self._log_has_marker("editmode"))
        self.second_marker_seen_at_launch.append(self._log_has_marker("standalone"))
        self.first_polls_at_launch.append(
            self.first_process.polls if self.first_process is not None else 0
        )
        self.second_polls_at_launch.append(
            self.second_process.polls if self.second_process is not None else 0
        )
        self.first_ended_at_launch.append(
            self._first_worker.ended is not None if self._first_worker is not None else False
        )
        if mode.name == "prepare" or mode.name.startswith("initialize-"):
            return Worker(mode, StubProcess(0), self._clock())
        if len(self.processes) < len(self._scripts):
            marker_polls, exit_polls, exit_code = self._scripts[len(self.processes)]
            scripted: list[StartupScriptedProcess] = []

            def write_marker() -> None:
                stream.write(f"{UDS_READY} done\n".encode())
                stream.flush()
                if scripted and scripted[0] is self.second_process:
                    self.second_marker_written_with_first_ended = (
                        self._first_worker.ended is not None
                        if self._first_worker is not None
                        else False
                    )

            process = StartupScriptedProcess(write_marker, marker_polls, exit_polls, exit_code)
            scripted.append(process)
            self.processes.append(process)
            if self.first_process is None:
                self.first_process = process
            if len(self.processes) == 2:
                self.second_process = process
            worker = Worker(mode, process, self._clock())
        else:
            worker = Worker(mode, StubProcess(0), self._clock())
        if self._first_worker is None:
            self._first_worker = worker
        elif self._second_worker is None:
            self._second_worker = worker
        return worker


def fake_run_inputs(
    tmp_path: Path, names: tuple[str, ...] = ("editmode", "playmode")
) -> tuple[list[Mode], Mode, Path]:
    private = tmp_path / "private"
    private.mkdir()
    session = private / "session.json"
    session.write_text(
        json.dumps({"State": "activated", "OwnerProcessId": os.getpid()}),
        encoding="utf-8",
    )
    modes = [
        Mode(
            name,
            {
                "LicenseSessionPath": str(session),
                "ArtifactsPath": str(tmp_path / name),
                "UnityVersion": "6000.6.0f1",
            },
        )
        for name in names
    ]
    preparation = Mode(
        "prepare",
        {
            "LicenseSessionPath": str(session),
            "ArtifactsPath": str(tmp_path / "editmode"),
        },
    )
    return modes, preparation, private


def test_run_gates_the_next_launch_on_the_first_workers_startup_marker(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path)
    launches = FakeLaunches(tmp_path, [(3, 6, 0)])
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=tmp_path / "receipt.json",
        output=None,
    )
    assert success is True
    assert launches.modes[-2:] == ["editmode", "playmode"]
    # The playmode launch happened only after the editmode worker wrote its marker.
    assert launches.marker_seen_at_launch[-2] is False
    assert launches.marker_seen_at_launch[-1] is True
    assert launches.first_polls_at_launch[-1] >= 3
    assert launches.first_process is not None
    assert launches.first_process.marker_written


def test_run_warns_and_launches_anyway_when_startup_marker_never_comes(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path)
    # Exit polls stay well past the barrier's polls, so the worker is still running
    # when the startup budget expires and the fail-open warning fires.
    launches = FakeLaunches(tmp_path, [(None, 40, 0)])
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.6)
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=tmp_path / "receipt.json",
        output=None,
    )
    assert success is True
    assert launches.modes[-2:] == ["editmode", "playmode"]
    assert launches.marker_seen_at_launch[-1] is False
    # The second launch waited out the (patched-down) startup budget, then failed open.
    assert launches.launch_times[-1] - launches.launch_times[-2] >= 0.5
    output = capsys.readouterr().out
    assert output.count("did not report UDS startup") == 1
    assert "::warning::Unity mode worker editmode did not report UDS startup" in output


@pytest.mark.parametrize("failed", ["", "playmode", "standalone", "proto_only"])
def test_isolated_player_builds_leave_editor_workers_parallel_and_keep_failures(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, failed: str
) -> None:
    names = ("proto_only", "standalone", "playmode", "editmode")
    modes, preparation, private = fake_run_inputs(tmp_path, names)
    clock = FakeStartupClock()
    order = ("editmode", "playmode", "standalone", "proto_only")
    launches = FakeLaunches(
        tmp_path,
        [(1, 12, int(name == failed)) for name in order],
        clock.monotonic,
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    receipt = tmp_path / "receipt.json"
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=receipt,
        output=None,
        isolate_player_builds=True,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    result = json.loads(receipt.read_text(encoding="utf-8"))
    assert success is (not failed)
    assert result["Outcomes"] == {
        name: "failure" if name == failed else "success" for name in order
    }
    workers = result["Workers"]
    assert [worker["Mode"] for worker in workers] == list(order)
    assert workers[1]["StartedAfterSeconds"] < workers[0]["EndedAfterSeconds"]
    for index in (2, 3):
        assert workers[index]["StartedAfterSeconds"] >= max(
            worker["EndedAfterSeconds"] for worker in workers[:index]
        )


def test_run_barriers_the_slot_filling_worker_before_the_next_launch(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    # Slot-filler hole: with max_workers=2, editmode exits during its barrier (never
    # writing a marker, unstamped when standalone launches), so standalone fills the
    # last counted slot. Its delayed marker must still gate the playmode launch.
    modes, preparation, private = fake_run_inputs(tmp_path, ("editmode", "standalone", "playmode"))
    launches = FakeLaunches(tmp_path, [(None, 2, 0), (3, 6, 0)])
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
    )
    assert success is True
    assert launches.modes[-3:] == ["editmode", "standalone", "playmode"]
    # The repro shape: editmode had exited (2+ polls) but was not yet stamped as ended
    # when standalone launched, and editmode never wrote a marker.
    assert launches.first_polls_at_launch[-2] >= 2
    assert launches.first_ended_at_launch[-2] is False
    assert launches.marker_seen_at_launch[-1] is False
    # The playmode launch happened only after standalone's delayed marker appeared.
    assert launches.second_marker_seen_at_launch[-2] is False
    assert launches.second_marker_seen_at_launch[-1] is True
    assert launches.second_polls_at_launch[-1] >= 3
    assert launches.second_process is not None
    assert launches.second_process.marker_written
    assert "did not report UDS startup" not in capsys.readouterr().out


def test_run_records_an_exit_during_another_workers_startup_barrier(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    # Editmode becomes ready, then crashes during standalone's barrier while
    # standalone's marker is still delayed; playmode must not launch until the
    # marker, and editmode must already be stamped and noted by then.
    modes, preparation, private = fake_run_inputs(tmp_path, ("editmode", "standalone", "playmode"))
    launches = FakeLaunches(tmp_path, [(1, 2, 1), (3, 50, 0)])
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
    )
    assert success is False
    assert launches.modes[-3:] == ["editmode", "standalone", "playmode"]
    # At standalone's launch editmode was still unstamped; by the time standalone
    # wrote its marker (inside its barrier) editmode was already stamped.
    assert launches.first_ended_at_launch[-2] is False
    assert launches.second_marker_written_with_first_ended is True
    assert launches.first_ended_at_launch[-1] is True
    assert launches.second_marker_seen_at_launch[-1] is True
    output = capsys.readouterr().out
    assert output.count("Unity mode worker editmode exited 1 at") == 1
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {
        "editmode": "failure",
        "playmode": "success",
        "standalone": "success",
    }


def test_run_notes_a_crashed_worker_before_the_startup_deadline_raises(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    # The overall deadline expires inside standalone's barrier (its marker never
    # comes) after editmode has crashed during that barrier; the TimeoutError
    # must surface with editmode's live exit note already printed exactly once.
    # Time is a fake clock advanced only by the controller's own sleeps, so the
    # poll-count script, not the scheduler, decides when things happen. Cleanup's
    # stop() is stubbed: no real signal may be sent for a scripted process.
    modes, preparation, private = fake_run_inputs(tmp_path, ("editmode", "standalone", "playmode"))
    clock = FakeStartupClock()
    launches = FakeLaunches(tmp_path, [(1, 5, 1), (None, 10_000, 0)], clock=clock.monotonic)
    stopped: list[Worker] = []
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "stop", stopped.append)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    shell = "pwsh"
    with pytest.raises(TimeoutError, match="Unity mode deadline expired"):
        run(
            modes,
            preparation,
            private=private,
            shell=shell,
            environment={},
            timeout=0.5,
            receipt=tmp_path / "receipt.json",
            output=None,
            max_workers=2,
            clock=clock.monotonic,
            sleep=clock.sleep,
        )
    assert launches.modes[-1] == "standalone"
    assert launches.first_worker is not None
    assert launches.first_worker.ended is not None
    assert launches.second_process is not None
    assert launches.second_process.returncode is None
    # Cleanup received the still-running standalone worker (and only real workers).
    assert launches.second_worker is not None
    assert launches.second_worker in stopped
    output = capsys.readouterr().out
    assert output.count("Unity mode worker editmode exited 1 at") == 1
    # The live note preceded the end-of-run failure report for the same worker.
    assert output.index("Unity mode worker editmode exited 1 at") < output.index(
        "::error::Unity mode worker editmode exited 1,"
    )


UDS_CORRUPTION_LOG = (
    "Failed to open ReferencesTable: MDB_CORRUPTED: Located page was wrong type\n"
    "Failed to initialise UDS client in the Editor\n"
)
FRAMEWORK_FINGERPRINT_INPUTS = (
    ".github/unity-test-framework.json",
    "scripts/unity/test-framework-evidence.cs.txt",
    "scripts/unity/test-framework-evidence.asmdef.txt",
)


def expected_wrapper_fingerprint(repository: Path) -> str:
    """Recompute the wrapper fingerprint from its documented inputs, CRLF-normalised."""
    hashes: list[str] = []
    for relative in FRAMEWORK_FINGERPRINT_INPUTS:
        text = (repository / relative).read_bytes().decode("utf-8-sig")
        normalized = text.replace("\r\n", "\n").rstrip("\r\n")
        hashes.append(hashlib.sha256(normalized.encode("utf-8")).hexdigest())
    hashes.append("player-input-manager-v1")
    return hashlib.sha256("\n".join(hashes).encode("utf-8")).hexdigest()[:16]


def make_uds_repair_inputs(
    tmp_path: Path, names: tuple[str, ...] = ("editmode", "playmode")
) -> tuple[list[Mode], Mode, Path, dict[str, Path]]:
    """Modes whose projects live under a tmp persistent root, each with a DataStore directory."""
    modes, preparation, private = fake_run_inputs(tmp_path, names)
    repository = tmp_path / "repo"
    contents = {
        FRAMEWORK_FINGERPRINT_INPUTS[0]: b'{"framework": true}\r\n\r\n',
        FRAMEWORK_FINGERPRINT_INPUTS[1]: b"evidence source\r\nline\rtwo\n\n",
        FRAMEWORK_FINGERPRINT_INPUTS[2]: b"evidence asmdef\n",
    }
    for relative, data in contents.items():
        path = repository / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    fingerprint = expected_wrapper_fingerprint(repository)
    persistent_root = tmp_path / "unity-workspace"
    datastores: dict[str, Path] = {}
    resolved_modes: list[Mode] = []
    for mode in modes:
        scope = "shard-1" if mode.name == "editmode" else ""
        parameters = {
            **mode.parameters,
            "RepoRoot": str(repository),
            "ProjectRoot": str(persistent_root),
            "TestMode": mode.name,
            "ProjectScope": scope,
        }
        resolved_modes.append(Mode(mode.name, parameters))
        project = Path(
            str(
                workspace(
                    str(repository),
                    "6000.6.0f1",
                    mode.name,
                    scope,
                    share_editor=False,
                    persistent=str(persistent_root),
                    fingerprint=fingerprint,
                )["ProjectPath"]
            )
        )
        datastore = project / "Library" / "DataStore"
        datastore.mkdir(parents=True)
        (datastore / "mdb.dat").write_text(f"{mode.name} store\n", encoding="utf-8")
        datastores[mode.key] = datastore
    return resolved_modes, preparation, private, datastores


class UdsRepairLaunches:
    """Stand-in launch() whose target mode crashes at UDS startup, then optionally recovers."""

    def __init__(
        self,
        datastores: dict[str, Path],
        *,
        target: str = "editmode",
        signature: bool = True,
        results_first: bool = False,
        second_signature: bool = False,
        peer_marker_polls: int | None = None,
        peer_exit_polls: int | None = None,
        watch_datastore: Path | None = None,
        fail_repair_launch: bool = False,
    ) -> None:
        self._datastores = datastores
        self._target = target
        self._signature = signature
        self._results_first = results_first
        self._second_signature = second_signature
        self._peer_marker_polls = peer_marker_polls
        self._peer_exit_polls = peer_exit_polls
        self._watch_datastore = watch_datastore
        self._fail_repair_launch = fail_repair_launch
        self.launches: list[str] = []
        self.datastore_present_at_target_launch: list[bool] = []
        self.peer_marker_seen_at_launch: list[bool] = []
        self.peer_polls_at_launch: list[int] = []
        self.peer_process: StartupScriptedProcess | None = None
        self.datastore_present_when_peer_exited: bool | None = None
        self._peer_log_path: Path | None = None

    def real_launches(self) -> list[str]:
        return [key for key in self.launches if key in self._datastores]

    def _peer_marker_seen(self) -> bool:
        if self._peer_log_path is None or not self._peer_log_path.is_file():
            return False
        try:
            return UDS_READY in self._peer_log_path.read_text(encoding="utf-8", errors="ignore")
        except OSError:
            return False

    def launch(
        self,
        mode: Mode,
        _directory: Path,
        _shell: str,
        _environment: dict[str, str],
        stream: BinaryIO,
        _job: object,
    ) -> Worker:
        self.launches.append(mode.key)
        self.peer_marker_seen_at_launch.append(self._peer_marker_seen())
        self.peer_polls_at_launch.append(
            self.peer_process.polls if self.peer_process is not None else 0
        )
        if mode.name == "prepare" or mode.name.startswith("initialize-"):
            return Worker(mode, StubProcess(0), time.monotonic())
        if mode.key != self._target:
            self._peer_log_path = (
                Path(str(mode.parameters["ArtifactsPath"])) / "mode-controller.log"
            )
            if self._peer_exit_polls is not None:

                def write_peer_marker() -> None:
                    stream.write(f"{UDS_READY} ok\n".encode())
                    stream.flush()

                def watch_peer_exit() -> None:
                    if self._watch_datastore is not None:
                        self.datastore_present_when_peer_exited = self._watch_datastore.is_dir()

                process = StartupScriptedProcess(
                    write_peer_marker,
                    self._peer_marker_polls,
                    self._peer_exit_polls,
                    0,
                    on_exit=watch_peer_exit,
                )
                self.peer_process = process
                return Worker(mode, process, time.monotonic())
            stream.write(f"{UDS_READY} ok\n".encode())
            stream.flush()
            return Worker(mode, StubProcess(0), time.monotonic())
        datastore = self._datastores[mode.key]
        self.datastore_present_at_target_launch.append(datastore.is_dir())
        count = len(self.datastore_present_at_target_launch)
        if count == 1:
            if self._signature:
                stream.write(UDS_CORRUPTION_LOG.encode())
            else:
                stream.write(b"Controlled startup failure without a UDS signature.\n")
            stream.flush()
            if self._results_first:
                folder = Path(str(mode.parameters["ArtifactsPath"]))
                folder.mkdir(parents=True, exist_ok=True)
                (folder / "results.xml").write_text("<test-run />\n", encoding="utf-8")
            return Worker(mode, StubProcess(1), time.monotonic())
        if count > 2:
            return Worker(mode, StubProcess(0), time.monotonic())
        if self._fail_repair_launch:
            raise OSError("controlled repair launch fault")
        if self._second_signature:
            stream.write(UDS_CORRUPTION_LOG.encode())
            stream.flush()
            datastore.mkdir(parents=True, exist_ok=True)
            (datastore / "recreated.dat").write_text("second failure store\n", encoding="utf-8")
            return Worker(mode, StubProcess(1), time.monotonic())
        stream.write(f"{UDS_READY} ok\n".encode())
        stream.flush()
        return Worker(mode, StubProcess(0), time.monotonic())


def preserved_uds_logs(folder: Path) -> list[Path]:
    return sorted(folder.glob("mode-controller-attempt-1-*.log"))


def run_uds_repair_scenario(
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    launches: UdsRepairLaunches,
    modes: list[Mode],
    preparation: Mode,
    private: Path,
    max_workers: int = 4,
    isolate_player_builds: bool = False,
) -> bool:
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)

    def stop_scripted(worker: Worker) -> None:
        # Never send a real signal for a scripted process object.
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, sig: int) -> None:
        if sig == 0:
            raise ProcessLookupError
        raise AssertionError("Scripted UDS repair scenario attempted a real process signal")

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    return run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=max_workers,
        isolate_player_builds=isolate_player_builds,
    )


class PhaseUdsRepairLaunches(UdsRepairLaunches):
    """Stand-in launch() that emits phased editor invocations for a repaired worker."""

    def __init__(
        self,
        datastores: dict[str, Path],
        *,
        first_log: str,
        second_log: str,
        peer_log: str,
    ) -> None:
        super().__init__(datastores)
        self._first_log = first_log
        self._second_log = second_log
        self._peer_log = peer_log

    def launch(
        self,
        mode: Mode,
        _directory: Path,
        _shell: str,
        _environment: dict[str, str],
        stream: BinaryIO,
        _job: object,
    ) -> Worker:
        self.launches.append(mode.key)
        if mode.name == "prepare" or mode.name.startswith("initialize-"):
            return Worker(mode, StubProcess(0), time.monotonic())
        if mode.key != self._target:
            stream.write(self._peer_log.encode())
            stream.flush()
            return Worker(mode, StubProcess(0), time.monotonic())
        datastore = self._datastores[mode.key]
        self.datastore_present_at_target_launch.append(datastore.is_dir())
        count = len(self.datastore_present_at_target_launch)
        if count == 1:
            stream.write(self._first_log.encode())
            stream.flush()
            return Worker(mode, StubProcess(1), time.monotonic())
        stream.write(self._second_log.encode())
        stream.flush()
        return Worker(mode, StubProcess(0), time.monotonic())


def test_uds_repair_relaunches_after_a_later_phase_corrupts_after_a_healthy_configure(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = PhaseUdsRepairLaunches(
        datastores,
        first_log=healthy_phase_lines(1, "configure", 1) + corrupted_phase_lines(2, "build", 2),
        second_log=healthy_phase_lines(1, "configure", 3),
        peer_log=healthy_phase_lines(1, "test", 4),
    )
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "playmode", "editmode"]
    assert launches.datastore_present_at_target_launch == [True, False]
    assert "single repair relaunch" in capsys.readouterr().out


def test_uds_repair_relaunches_when_configure_corrupts_before_its_phase_marker(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = PhaseUdsRepairLaunches(
        datastores,
        first_log=corrupted_phase_lines(1, "configure", 1),
        second_log=healthy_phase_lines(1, "configure", 3),
        peer_log=healthy_phase_lines(1, "test", 4),
    )
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "playmode", "editmode"]
    assert launches.datastore_present_at_target_launch == [True, False]


def test_uds_repair_never_relaunches_a_later_phase_post_startup_failure(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = PhaseUdsRepairLaunches(
        datastores,
        first_log=healthy_phase_lines(1, "configure", 1)
        + corrupted_phase_lines(2, "build", 2, ready_after=True),
        second_log=healthy_phase_lines(1, "configure", 3),
        peer_log=healthy_phase_lines(1, "test", 4),
    )
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is False
    assert launches.real_launches() == ["editmode", "playmode"]
    assert preserved_uds_logs(tmp_path / "editmode") == []
    assert "single repair relaunch" not in capsys.readouterr().out


class GatePhaseProcess(StubProcess):
    """Simulated wrapper editor phase that requests a controller UDS startup permit."""

    returncode: int | None

    def __init__(
        self,
        worker_key: str,
        worker_index: int,
        phases: list[tuple[str, str, int | None]],
        stream: BinaryIO,
        gate_dir: Path | None,
        activity_dir: Path,
        exit_after_event: str | None = None,
        gate_observe_delays: dict[str, int] | None = None,
        startup_log: str | None = None,
    ) -> None:
        super().__init__(None)
        self._worker_key = worker_key
        self._worker_index = worker_index
        self._phases = phases
        self._stream = stream
        self._gate_dir = gate_dir
        self._activity_dir = activity_dir
        self._exit_after_event = exit_after_event
        self._startup_log = startup_log
        self._gate_observe_delays = gate_observe_delays or {}
        self._gate_observe_remaining = 0
        self._phase_index = 0
        self._phase_started = False
        self._waiting_for_gate = False
        self._active = False
        self._polls_until_ready: int | None = 0
        self._ordinal = 0
        self._phase_name = ""
        self._invocation = ""
        self._finished = False

    @property
    def active_phase_file(self) -> Path:
        return self._activity_dir / f"active-{self._worker_key}-{self._ordinal}"

    def _record(self, line: str) -> None:
        with (self._activity_dir / "events.txt").open("a", encoding="utf-8") as output:
            output.write(line + "\n")

    def _begin_editor_launch(self) -> None:
        self._record(f"launch {self._worker_key} {self._phase_name} {self._ordinal}")
        active = sorted(self._activity_dir.glob("active-*"))
        if active:
            with (self._activity_dir / "violations.txt").open("a", encoding="utf-8") as output:
                output.write(
                    f"{self._worker_key} {self._phase_name} overlapped "
                    f"{', '.join(path.name for path in active)}\n"
                )
        self.active_phase_file.write_text(self._phase_name, encoding="utf-8")
        self._active = True

    def _finish_phase(self) -> None:
        self._write(phase_end(self._ordinal, self._phase_name, self._invocation))
        self._record(f"end {self._worker_key} {self._phase_name} {self._ordinal}")
        self._phase_index += 1
        self._phase_started = False
        self._waiting_for_gate = False
        self._active = False

    def _start_phase(self) -> None:
        self._ordinal += 1
        self._phase_name, uds, delays = self._phases[self._phase_index]
        self._invocation = phase_id(self._worker_index * 1000 + self._ordinal)
        self._polls_until_ready = delays
        self._write(phase_begin(self._ordinal, self._phase_name, self._invocation, uds))
        self._phase_started = True
        if uds == "required" and self._gate_dir is not None:
            self._waiting_for_gate = True
            self._gate_observe_remaining = self._gate_observe_delays.get(self._phase_name, 0)
            self._record(f"wait {self._worker_key} {self._phase_name} {self._ordinal}")
        else:
            self._begin_editor_launch()

    def _write(self, text: str) -> None:
        self._stream.write(text.encode())
        self._stream.flush()

    def poll(self) -> int | None:
        if self._finished:
            self.returncode = 0
            return 0
        if self._phase_index >= len(self._phases):
            self._finished = True
            self.returncode = 0
            return 0
        if not self._phase_started:
            self._start_phase()
            return None
        if self._waiting_for_gate:
            assert self._gate_dir is not None
            if self._gate_observe_remaining > 0:
                self._gate_observe_remaining -= 1
                return None
            permit = self._gate_dir / f"{self._invocation}.go"
            if not permit.is_file():
                return None
            permit.unlink()
            self._waiting_for_gate = False
            self._begin_editor_launch()
            return None
        if self._active:
            if self._polls_until_ready == -1:
                self.active_phase_file.unlink()
                self._finish_phase()
                return None
            if self._polls_until_ready is None:
                events_path = self._activity_dir / "events.txt"
                if (
                    self._exit_after_event is not None
                    and events_path.is_file()
                    and self._exit_after_event
                    in events_path.read_text(encoding="utf-8", errors="ignore")
                ):
                    self.active_phase_file.unlink(missing_ok=self._startup_log is not None)
                    self._finish_phase()
                return None
            if self._polls_until_ready > 0:
                self._polls_until_ready -= 1
                return None
            self._write(self._startup_log or f"{UDS_READY} {self._phase_name} ready\n")
            self._record(f"ready {self._worker_key} {self._phase_name} {self._ordinal}")
            self.active_phase_file.unlink()
            if self._startup_log is not None and self._exit_after_event is not None:
                # Hold the running tests past startup until the peer really launches.
                self._polls_until_ready = None
            else:
                self._finish_phase()
        return None


class PhaseGateLaunches:
    """Multi-editor worker launches that require controller UDS startup permits."""

    def __init__(
        self,
        activity_dir: Path,
        phase_map: dict[str, list[tuple[str, str, int | None]]] | None = None,
        exit_after_events: dict[str, str] | None = None,
        gate_observe_delays: dict[str, int] | None = None,
        startup_log: str | None = None,
        clock: Callable[[], float] = time.monotonic,
    ) -> None:
        self._activity_dir = activity_dir
        self._phase_map = phase_map or {
            "standalone": [("configure", "required", 1), ("build", "required", 1)],
            "playmode": [("test", "required", 1)],
        }
        self._exit_after_events = exit_after_events or {}
        self._gate_observe_delays = gate_observe_delays or {}
        self._startup_log = startup_log
        self._clock = clock
        self.launches: list[str] = []

    def real_launches(self) -> list[str]:
        return [
            key for key in self.launches if key not in ("prepare",) and "initialize-" not in key
        ]

    def launch(
        self,
        mode: Mode,
        _directory: Path,
        _shell: str,
        environment: dict[str, str],
        stream: BinaryIO,
        _job: object,
    ) -> Worker:
        self.launches.append(mode.key)
        if mode.name == "prepare" or mode.name.startswith("initialize-"):
            return Worker(mode, StubProcess(0), self._clock())
        phases = self._phase_map.get(mode.name)
        if phases is None:
            return Worker(mode, StubProcess(0), self._clock())
        gate_value = environment.get("UH_EDITOR_PHASE_GATE_DIR")
        gate_dir = Path(gate_value) if gate_value else None
        worker_index = {
            "standalone": 1,
            "playmode": 2,
            "editmode_shard": 3,
            "proto_only": 5,
            "editmode_isolated": 6,
        }.get(mode.name, 4)
        process = GatePhaseProcess(
            mode.name,
            worker_index,
            phases,
            stream,
            gate_dir,
            self._activity_dir,
            exit_after_event=self._exit_after_events.get(mode.name),
            gate_observe_delays=self._gate_observe_delays,
            startup_log=self._startup_log,
        )
        return Worker(mode, process, self._clock())


def test_manual_compatibility_run_staggers_four_editor_starts_and_keeps_players_alone(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    editors = ("editmode", "editmode_isolated", "playmode", "editmode_shard")
    modes, preparation, private = fake_run_inputs(tmp_path, (*editors, "standalone", "proto_only"))
    for mode in modes:
        mode.parameters["UnityVersion"] = "2021.3.45f1"
        if mode.name in {"editmode", "editmode_shard"}:
            mode.parameters["AssemblyNames"] = mode.name
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    clock = FakeStartupClock()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            **{name: [("test", "required", 2)] for name in editors},
            "standalone": [("build", "required", 2)],
            "proto_only": [("build", "required", 1)],
        },
        exit_after_events=dict.fromkeys(editors[:-1], "ready editmode_shard test 1"),
        startup_log=COMPATIBILITY_REFRESH,
        clock=clock.monotonic,
    )

    def launch(
        mode: Mode,
        directory: Path,
        shell: str,
        environment: dict[str, str],
        stream: BinaryIO,
        job: object,
    ) -> Worker:
        folder = Path(str(mode.parameters["ArtifactsPath"]))
        if mode.name == "editmode_isolated":
            for item in ("compilation", "migration"):
                (folder / item).mkdir()
        elif mode.name in {"editmode", "editmode_shard"}:
            (folder / "results.xml").write_text(
                '<test-run result="Passed" total="1" passed="1" duration="1">'
                f'<test-suite type="Assembly" name="{mode.name}.dll" result="Passed">'
                f'<test-case fullname="{mode.name}.Case" result="Passed" />'
                "</test-suite></test-run>",
                encoding="utf-8",
            )
        return launches.launch(mode, directory, shell, environment, stream, job)

    monkeypatch.setattr(run_ci_modes, "launch", launch)
    receipt = tmp_path / "receipt.json"
    shell = "pwsh"
    assert run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=60,
        receipt=receipt,
        output=None,
        max_workers=4,
        isolate_player_builds=True,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    for index, name in enumerate(editors):
        if index:
            assert events.index(f"ready {editors[index - 1]} test 1") < events.index(
                f"launch {name} test 1"
            )
        assert events.index("ready editmode_shard test 1") < events.index(f"end {name} test 1")
        assert events.index(f"end {name} test 1") < events.index("launch standalone build 1")
    assert events.index("end standalone build 1") < events.index("launch proto_only build 1")
    assert not (activity / "violations.txt").exists()
    assert "did not report UDS startup" not in capsys.readouterr().out
    timings = json.loads(receipt.read_text(encoding="utf-8"))
    assert timings["Outcomes"] == {mode.outcome_key: "success" for mode in modes}
    merged = (tmp_path / "editmode" / "results.xml").read_text(encoding="utf-8")
    assert "editmode.Case" in merged
    assert "editmode_shard.Case" in merged


def test_compatibility_overlaps_editor_tests_only_after_refresh_and_keeps_players_alone(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(
        tmp_path, ("editmode", "standalone", "playmode", "proto_only")
    )
    for mode in modes:
        mode.parameters["UnityVersion"] = "2021.3.45f1"
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    clock = FakeStartupClock()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "editmode": [("test", "required", 3)],
            "playmode": [("test", "required", 4)],
            "standalone": [("configure", "required", 2), ("build", "required", 1)],
            "proto_only": [("build", "required", 1)],
        },
        exit_after_events={"editmode": "launch playmode test 1"},
        startup_log=COMPATIBILITY_REFRESH,
        clock=clock.monotonic,
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    receipt = tmp_path / "receipt.json"
    shell = "pwsh"
    assert run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=60,
        receipt=receipt,
        output=None,
        max_workers=2,
        isolate_player_builds=True,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert events.index("ready editmode test 1") < events.index("launch playmode test 1")
    assert events.index("launch playmode test 1") < events.index("end editmode test 1")
    for editor in ("editmode", "playmode"):
        assert events.index(f"end {editor} test 1") < events.index("launch standalone configure 1")
    assert events.index("end standalone build 2") < events.index("launch proto_only build 1")
    assert not (activity / "violations.txt").exists()
    assert "did not report UDS startup" not in capsys.readouterr().out
    timings = json.loads(receipt.read_text(encoding="utf-8"))
    assert timings["Outcomes"] == {mode.key: "success" for mode in modes}
    workers = {worker["Mode"]: worker for worker in timings["Workers"]}
    assert workers["playmode"]["StartedAfterSeconds"] < workers["editmode"]["EndedAfterSeconds"]
    assert (
        workers["standalone"]["EndedAfterSeconds"] <= workers["proto_only"]["StartedAfterSeconds"]
    )


def test_concurrent_workers_serialise_every_editor_phase_uds_initialisation(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone", "playmode"))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(activity)
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.02)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=30,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
    )
    assert success is True
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "launch standalone configure 1" in events
    assert "launch standalone build 2" in events
    assert "launch playmode test 1" in events
    violations = activity / "violations.txt"
    assert not violations.exists(), violations.read_text(encoding="utf-8")
    assert any(line.startswith("wait ") for line in events)


def test_startup_timeout_fail_open_releases_the_phase_permit_for_the_next_worker(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone", "playmode"))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", None)],
            "playmode": [("test", "required", 1)],
        },
        exit_after_events={"standalone": "launch playmode test 1"},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.02)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.3)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    clock = FakeStartupClock()
    timeout = 3
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=timeout,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert clock.now < timeout
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "launch standalone configure 1" in events
    assert "wait playmode test 1" in events
    assert "launch playmode test 1" in events
    assert "ready playmode test 1" in events
    assert list((private / "editor-phase-gate").glob("*.go")) == []
    output = capsys.readouterr().out
    assert output.count("did not report UDS startup") == 1
    assert "::warning::Unity mode worker standalone did not report UDS startup" in output


def test_startup_timeout_fail_open_grants_a_queued_worker_while_another_gate_remains(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(
        tmp_path, ("standalone", "playmode", "proto_only")
    )
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", 0), ("build", "required", None)],
            "playmode": [("test", "required", 1)],
        },
        exit_after_events={"standalone": "ready playmode test 1"},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.02)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.3)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    clock = FakeStartupClock()
    timeout = 3
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=timeout,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=3,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert clock.now < timeout
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "launch standalone build 2" in events
    assert "wait playmode test 1" in events
    assert "launch playmode test 1" in events
    assert "ready playmode test 1" in events
    assert events.index("launch standalone build 2") < events.index("launch playmode test 1")
    assert events.index("launch playmode test 1") < events.index("ready playmode test 1")
    assert events.index("ready playmode test 1") < events.index("end standalone build 2")
    violations = (activity / "violations.txt").read_text(encoding="utf-8")
    assert "playmode test overlapped active-standalone-2" in violations
    assert list((private / "editor-phase-gate").glob("*.go")) == []
    output = capsys.readouterr().out
    assert output.count("did not report UDS startup") == 2
    assert output.count("::warning::Unity mode worker playmode did not report UDS startup") == 1
    assert (
        output.count(
            "::warning::Unity mode worker standalone phase build did not report UDS startup"
        )
        == 1
    )


def test_fail_open_permit_write_failure_retries_without_clearing_active_gate(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(
        tmp_path, ("standalone", "playmode", "proto_only")
    )
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", 0), ("build", "required", None)],
            "playmode": [("test", "required", 1)],
        },
        exit_after_events={"standalone": "ready playmode test 1"},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.02)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.3)
    original_write_text = Path.write_text
    playmode_permit = f"{phase_id(2001)}.go"
    failed_writes: list[int] = []

    def flaky_write_text(
        self: Path,
        data: str,
        encoding: str | None = None,
        errors: str | None = None,
        newline: str | None = None,
    ) -> int:
        if self.name == playmode_permit and len(failed_writes) < 2:
            failed_writes.append(1)
            raise OSError("transient permit write failure")
        return original_write_text(self, data, encoding=encoding, errors=errors, newline=newline)

    monkeypatch.setattr(Path, "write_text", flaky_write_text)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    clock = FakeStartupClock()
    shell = "pwsh"
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=3,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=3,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert len(failed_writes) == 2
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "launch playmode test 1" in events
    assert "ready playmode test 1" in events
    assert "end standalone build 2" in events
    assert events.index("ready playmode test 1") < events.index("end standalone build 2")
    assert list((private / "editor-phase-gate").glob("*.go")) == []
    output = capsys.readouterr().out
    assert "Could not grant fail-open UDS startup permit for playmode" in output
    assert "will retry." in output


def test_pending_fail_open_retry_waits_for_active_phase_gate_release(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone", "playmode"))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", 0), ("build", "required", None)],
            "playmode": [("test", "required", 1), ("followup", "none", 1)],
        },
        exit_after_events={"standalone": "ready playmode followup 2"},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.02)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.3)
    original_write_text = Path.write_text
    standalone_build_permit = f"{phase_id(1002)}.go"
    playmode_permit = f"{phase_id(2001)}.go"
    build_attempts: list[bool] = []
    playmode_written = False

    def recording_write_text(
        self: Path,
        data: str,
        encoding: str | None = None,
        errors: str | None = None,
        newline: str | None = None,
    ) -> int:
        nonlocal playmode_written
        if self.name == standalone_build_permit:
            events_path = activity / "events.txt"
            events_text = events_path.read_text(encoding="utf-8") if events_path.is_file() else ""
            build_attempts.append("ready playmode test 1" in events_text)
            if len(build_attempts) == 2:
                raise OSError("transient fail-open permit write failure")
        if self.name == playmode_permit:
            playmode_written = True
        return original_write_text(self, data, encoding=encoding, errors=errors, newline=newline)

    monkeypatch.setattr(Path, "write_text", recording_write_text)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    clock = FakeStartupClock()
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=3,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert playmode_written is True
    assert build_attempts == [False, False, True]
    assert "will retry." in capsys.readouterr().out


def test_later_editor_phase_timeout_releases_gate_for_queued_worker(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone", "playmode"))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", 0), ("build", "required", None)],
            "playmode": [("test", "required", 1)],
        },
        exit_after_events={"standalone": "ready playmode test 1"},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.5)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    clock = FakeStartupClock()
    timeout = 5
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=timeout,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert clock.now < timeout
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "ready standalone configure 1" in events
    assert "launch standalone build 2" in events
    assert "launch playmode test 1" in events
    assert "ready playmode test 1" in events
    assert events.index("launch standalone build 2") < events.index("launch playmode test 1")
    assert events.index("ready playmode test 1") < events.index("end standalone build 2")
    assert events.count("launch standalone build 2") == 1
    assert events.count("launch playmode test 1") == 1
    assert list((private / "editor-phase-gate").glob("*.go")) == []
    output = capsys.readouterr().out
    assert output.count("did not report UDS startup") == 1
    assert (
        "::warning::Unity mode worker standalone phase build did not report UDS startup" in output
    )


def test_later_editor_phase_timeout_grants_permit_before_releasing_gate(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone",))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", 0), ("build", "required", 0)],
        },
        gate_observe_delays={"build": 25},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.5)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    clock = FakeStartupClock()
    timeout = 5
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=timeout,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=1,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert clock.now < timeout
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "ready standalone configure 1" in events
    assert "launch standalone build 2" in events
    assert "ready standalone build 2" in events
    assert list((private / "editor-phase-gate").glob("*.go")) == []
    output = capsys.readouterr().out
    assert (
        "::warning::Unity mode worker standalone phase build did not report UDS startup" in output
    )
    assert "releasing its startup permit." in output


def test_startup_timeout_preserves_recent_phase_grant_until_its_own_budget(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone", "playmode"))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={
            "standalone": [("configure", "required", -1), ("build", "required", None)],
            "playmode": [("test", "required", 0)],
        },
        exit_after_events={"standalone": "launch playmode test 1"},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.02)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.3)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    def forbid_killpg(_group: int, _signal: int) -> None:
        raise ProcessLookupError

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    monkeypatch.setattr(os, "killpg", forbid_killpg, raising=False)
    shell = "pwsh"
    clock = FakeStartupClock()
    timeout = 5
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment={},
        timeout=timeout,
        receipt=tmp_path / "receipt.json",
        output=None,
        max_workers=2,
        clock=clock.monotonic,
        sleep=clock.sleep,
    )
    assert success is True
    assert clock.now < timeout
    events = (activity / "events.txt").read_text(encoding="utf-8").splitlines()
    assert "launch standalone build 2" in events
    assert "launch playmode test 1" in events
    assert events.index("launch standalone build 2") < events.index("launch playmode test 1")
    output = capsys.readouterr().out
    assert output.count("did not report UDS startup") == 2
    assert (
        output.count(
            "::warning::Unity mode worker standalone phase build did not report UDS startup"
        )
        == 1
    )


def test_permit_write_failure_queues_once_and_does_not_regrant_after_timeout(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("standalone",))
    activity = tmp_path / "phase-activity"
    activity.mkdir()
    launches = PhaseGateLaunches(
        activity,
        phase_map={"standalone": [("configure", "required", None)]},
    )
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.05)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_BUDGET_SECONDS", 0.5)

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    original_write_text = Path.write_text
    permit_writes: list[str] = []
    fail_once = [True]

    def controlled_write_text(
        path: Path,
        data: str,
        encoding: str | None = None,
        errors: str | None = None,
        newline: str | None = None,
    ) -> int:
        if path.suffix == ".go":
            permit_writes.append(path.stem)
            if fail_once[0]:
                fail_once[0] = False
                raise OSError("controlled permit write failure")
        return original_write_text(path, data, encoding=encoding, errors=errors, newline=newline)

    monkeypatch.setattr(Path, "write_text", controlled_write_text)
    shell = "pwsh"
    clock = FakeStartupClock()
    timeout = 2
    with pytest.raises(TimeoutError, match="Unity mode deadline expired"):
        run(
            modes,
            preparation,
            private=private,
            shell=shell,
            environment={},
            timeout=timeout,
            receipt=tmp_path / "receipt.json",
            output=None,
            max_workers=1,
            clock=clock.monotonic,
            sleep=clock.sleep,
        )
    assert clock.now >= timeout
    assert len(permit_writes) == 3
    output = capsys.readouterr().out
    assert output.count("did not report UDS startup") == 1


def test_preparation_and_initialization_launches_exclude_the_editor_phase_gate_environment(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("editmode",))
    environments: dict[str, dict[str, str]] = {}

    def launch(
        mode: Mode,
        _directory: Path,
        _shell: str,
        environment: dict[str, str],
        _stream: BinaryIO,
        _job: object,
    ) -> Worker:
        environments[mode.key] = dict(environment)
        return Worker(mode, StubProcess(0), time.monotonic())

    def stop_scripted(worker: Worker) -> None:
        if worker.process.poll() is None:
            worker.forced = True

    monkeypatch.setattr(run_ci_modes, "launch", launch)
    monkeypatch.setattr(run_ci_modes, "stop", stop_scripted)
    shell = "pwsh"
    environment = {"CUSTOM_CONTROL_VALUE": "preserved"}
    success = run(
        modes,
        preparation,
        private=private,
        shell=shell,
        environment=environment,
        timeout=5,
        receipt=tmp_path / "receipt.json",
        output=None,
    )
    assert success is True
    assert set(environments) == {"prepare", "initialize-editmode", "editmode"}
    gate_key = run_ci_modes.EDITOR_PHASE_GATE_ENVIRONMENT
    assert gate_key not in environments["prepare"]
    assert gate_key not in environments["initialize-editmode"]
    assert environments["editmode"][gate_key] == str(private / "editor-phase-gate")
    assert all(env.get("CUSTOM_CONTROL_VALUE") == "preserved" for env in environments.values())


def test_uds_repair_relaunches_once_after_deleting_only_the_corrupted_datastore(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = UdsRepairLaunches(datastores)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    # Exactly one relaunch of the crashed mode, after the deletion took effect.
    assert launches.real_launches() == ["editmode", "playmode", "editmode"]
    assert launches.datastore_present_at_target_launch == [True, False]
    assert not datastores["editmode"].exists()
    # The other mode's store was never touched.
    assert (datastores["playmode"] / "mdb.dat").read_text(encoding="utf-8") == "playmode store\n"
    # The failed attempt's log is preserved under a unique name; the replacement
    # appends to the in-place log, so the original signature survives there too.
    preserved_logs = preserved_uds_logs(tmp_path / "editmode")
    assert len(preserved_logs) == 1
    preserved = preserved_logs[0].read_text(encoding="utf-8")
    assert "MDB_CORRUPTED" in preserved
    assert "Failed to initialise UDS client" in preserved
    replacement_log = (tmp_path / "editmode" / "mode-controller.log").read_text(encoding="utf-8")
    assert UDS_READY in replacement_log
    assert "MDB_CORRUPTED" in replacement_log
    assert replacement_log.index("MDB_CORRUPTED") < replacement_log.index(UDS_READY)
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "success", "playmode": "success"}
    assert sorted(worker["Mode"] for worker in receipt["Workers"]) == [
        "editmode",
        "playmode",
    ]
    output = capsys.readouterr().out
    repair_lines = [line for line in output.splitlines() if "single repair relaunch" in line]
    assert len(repair_lines) == 1
    assert "editmode" in repair_lines[0]
    assert "MDB_CORRUPTED" in repair_lines[0]
    assert str(datastores["editmode"]) in repair_lines[0]
    # The crashed attempt was live-noted exactly once and is not reported as a failed worker.
    assert output.count("Unity mode worker editmode exited 1 at") == 1
    assert "::error::Unity mode worker editmode" not in output


def test_uds_repair_never_relaunches_a_worker_that_produced_results(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = UdsRepairLaunches(datastores, results_first=True)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is False
    assert launches.real_launches() == ["editmode", "playmode"]
    assert (datastores["editmode"] / "mdb.dat").is_file()
    assert preserved_uds_logs(tmp_path / "editmode") == []
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "failure", "playmode": "success"}
    output = capsys.readouterr().out
    assert "single repair relaunch" not in output
    assert "::error::Unity mode worker editmode exited 1," in output


def test_uds_repair_leaves_an_ordinary_startup_failure_untouched(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = UdsRepairLaunches(datastores, signature=False)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is False
    assert launches.real_launches() == ["editmode", "playmode"]
    assert (datastores["editmode"] / "mdb.dat").is_file()
    assert preserved_uds_logs(tmp_path / "editmode") == []
    output = capsys.readouterr().out
    assert "single repair relaunch" not in output
    assert "deleted corrupted DataStore" not in output


def test_uds_repair_is_final_when_the_relaunch_fails_the_same_way(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = UdsRepairLaunches(datastores, second_signature=True)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is False
    # One repair relaunch and no second: the loop is bounded at a single repair per mode.
    assert launches.real_launches() == ["editmode", "playmode", "editmode"]
    assert launches.datastore_present_at_target_launch == [True, False]
    # The store the second launch recreated was not deleted again.
    assert (datastores["editmode"] / "recreated.dat").read_text(
        encoding="utf-8"
    ) == "second failure store\n"
    preserved_logs = preserved_uds_logs(tmp_path / "editmode")
    assert len(preserved_logs) == 1
    preserved = preserved_logs[0].read_text(encoding="utf-8")
    assert "MDB_CORRUPTED" in preserved
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "failure", "playmode": "success"}
    assert sorted(worker["Mode"] for worker in receipt["Workers"]) == [
        "editmode",
        "playmode",
    ]
    output = capsys.readouterr().out
    assert output.count("single repair relaunch") == 1
    # Each distinct worker was live-noted once; only the replacement is reported as failed.
    assert output.count("Unity mode worker editmode exited 1 at") == 2
    assert output.count("::error::Unity mode worker editmode exited 1,") == 1


def test_uds_repair_deletion_failure_keeps_the_original_failure_without_relaunching(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = UdsRepairLaunches(datastores)
    original_rmtree = shutil.rmtree

    def refusing_rmtree(source: str | Path) -> None:
        if Path(source) == datastores["editmode"]:
            raise OSError("controlled deletion fault")
        original_rmtree(source)

    monkeypatch.setattr(shutil, "rmtree", refusing_rmtree)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is False
    assert launches.real_launches() == ["editmode", "playmode"]
    assert (datastores["editmode"] / "mdb.dat").is_file()
    # The log was preserved before the deletion attempt, and never truncated by a relaunch.
    preserved_logs = preserved_uds_logs(tmp_path / "editmode")
    assert len(preserved_logs) == 1
    preserved = preserved_logs[0].read_text(encoding="utf-8")
    assert "MDB_CORRUPTED" in preserved
    assert "MDB_CORRUPTED" in (tmp_path / "editmode" / "mode-controller.log").read_text(
        encoding="utf-8"
    )
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "failure", "playmode": "success"}
    output = capsys.readouterr().out
    assert "single repair relaunch" not in output
    warning = next(line for line in output.splitlines() if "controlled deletion fault" in line)
    assert str(datastores["editmode"]) in warning
    assert "original failure stands" in warning


def with_explicit_projects(modes: list[Mode], projects: dict[str, Path]) -> list[Mode]:
    return [
        Mode(
            mode.name,
            {**mode.parameters, "ProjectPath": str(projects[mode.name])},
            output_prefix=mode.output_prefix,
        )
        for mode in modes
    ]


def test_uds_repair_defers_deletion_while_a_peer_shares_the_project(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(
        tmp_path, ("editmode", "standalone")
    )
    shared_project = tmp_path / "shared-project"
    shared_datastore = shared_project / "Library" / "DataStore"
    shared_datastore.mkdir(parents=True)
    (shared_datastore / "mdb.dat").write_text("shared store\n", encoding="utf-8")
    modes = with_explicit_projects(modes, {mode.name: shared_project for mode in modes})
    launches = UdsRepairLaunches(
        datastores,
        peer_marker_polls=1,
        peer_exit_polls=14,
        watch_datastore=shared_datastore,
    )
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "standalone", "editmode"]
    # The shared store still existed when the active peer exited; deletion and the
    # repair relaunch happened only afterwards.
    assert launches.datastore_present_when_peer_exited is True
    assert not shared_datastore.exists()
    preserved_logs = preserved_uds_logs(tmp_path / "editmode")
    assert len(preserved_logs) == 1
    assert "MDB_CORRUPTED" in preserved_logs[0].read_text(encoding="utf-8")


def test_uds_repair_proceeds_while_an_active_peer_uses_another_project(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(
        tmp_path, ("editmode", "standalone")
    )
    candidate_project = tmp_path / "candidate-project"
    candidate_datastore = candidate_project / "Library" / "DataStore"
    candidate_datastore.mkdir(parents=True)
    (candidate_datastore / "mdb.dat").write_text("candidate store\n", encoding="utf-8")
    peer_project = tmp_path / "peer-project"
    peer_datastore = peer_project / "Library" / "DataStore"
    peer_datastore.mkdir(parents=True)
    (peer_datastore / "mdb.dat").write_text("peer store\n", encoding="utf-8")
    modes = with_explicit_projects(
        modes, {"editmode": candidate_project, "standalone": peer_project}
    )
    launches = UdsRepairLaunches(
        datastores,
        peer_marker_polls=1,
        peer_exit_polls=14,
        watch_datastore=candidate_datastore,
    )
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "standalone", "editmode"]
    # A different-project peer does not block: the candidate store was already
    # deleted while the peer was still running.
    assert launches.datastore_present_when_peer_exited is False
    assert not candidate_datastore.exists()
    assert (peer_datastore / "mdb.dat").read_text(encoding="utf-8") == "peer store\n"


def test_uds_repair_preserves_under_a_unique_name_when_attempt_1_exists(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    folder = tmp_path / "editmode"
    folder.mkdir(parents=True, exist_ok=True)
    sentinel = folder / "mode-controller-attempt-1.log"
    sentinel.write_text("earlier run sentinel\n", encoding="utf-8")
    launches = UdsRepairLaunches(datastores)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "playmode", "editmode"]
    # The earlier run's preserved log is untouched; this repair used a unique name.
    assert sentinel.read_text(encoding="utf-8") == "earlier run sentinel\n"
    preserved_logs = preserved_uds_logs(folder)
    assert len(preserved_logs) == 1
    assert "MDB_CORRUPTED" in preserved_logs[0].read_text(encoding="utf-8")


def test_uds_repair_ignores_results_left_by_an_earlier_run(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    folder = tmp_path / "editmode"
    folder.mkdir(parents=True, exist_ok=True)
    (folder / "results.xml").write_text("<old-run />\n", encoding="utf-8")
    launches = UdsRepairLaunches(datastores)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "playmode", "editmode"]
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "success", "playmode": "success"}


def test_uds_repair_removes_malformed_meta_files_from_the_repaired_project(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    project = datastores["editmode"].parent.parent
    assets = project / "Assets"
    assets.mkdir(parents=True)
    malformed = assets / "Resources 1.meta"
    malformed.write_text("fileFormatVersion: 2\n", encoding="utf-8")
    valid = assets / "Keep.meta"
    valid.write_text(
        "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n",
        encoding="utf-8",
    )
    launches = UdsRepairLaunches(datastores)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert not malformed.exists()
    assert valid.is_file()
    assert "malformed .meta file(s)" in capsys.readouterr().out


class PrelaunchMetaLaunches(UdsRepairLaunches):
    """Stand-in launch() that records whether a malformed .meta survived to launch."""

    def __init__(self, malformed: Path) -> None:
        super().__init__({})
        self._malformed = malformed
        self.malformed_present_at_launch: list[bool] = []

    def real_launches(self) -> list[str]:
        return [
            key for key in self.launches if key != "prepare" and not key.startswith("initialize-")
        ]

    def launch(
        self,
        mode: Mode,
        _directory: Path,
        _shell: str,
        _environment: dict[str, str],
        stream: BinaryIO,
        _job: object,
    ) -> Worker:
        self.launches.append(mode.key)
        if mode.name == "prepare" or mode.name.startswith("initialize-"):
            return Worker(mode, StubProcess(0), time.monotonic())
        self.malformed_present_at_launch.append(self._malformed.exists())
        stream.write(healthy_phase_lines(1, "configure", 1).encode())
        stream.flush()
        return Worker(mode, StubProcess(0), time.monotonic())


@pytest.mark.parametrize("with_malformed", [True, False], ids=["malformed", "clean"])
def test_prelaunch_sweep_removes_malformed_meta_without_a_uds_repair(
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
    with_malformed: bool,
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path, ("editmode",))
    project = datastores["editmode"].parent.parent
    assets = project / "Assets"
    assets.mkdir(parents=True)
    malformed = assets / "Resources.meta"
    if with_malformed:
        malformed.write_text("fileFormatVersion: 2\n", encoding="utf-8")
    valid = assets / "Keep.meta"
    valid.write_text(
        "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\n",
        encoding="utf-8",
    )
    launches = PrelaunchMetaLaunches(malformed)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode"]
    assert launches.malformed_present_at_launch == [False]
    assert not malformed.exists()
    assert valid.is_file()
    assert preserved_uds_logs(tmp_path / "editmode") == []
    output = capsys.readouterr().out
    assert "single repair relaunch" not in output
    if with_malformed:
        assert "malformed .meta file(s)" in output
    else:
        assert "malformed .meta" not in output


def test_prelaunch_sweep_defers_while_an_active_peer_shares_the_project(
    tmp_path: Path,
) -> None:
    modes, _preparation, _private, datastores = make_uds_repair_inputs(
        tmp_path, ("editmode", "standalone")
    )
    project = datastores["editmode"].parent.parent
    assets = project / "Assets"
    assets.mkdir(parents=True)
    malformed = assets / "Resources.meta"
    malformed.write_text("fileFormatVersion: 2\n", encoding="utf-8")
    peer = Worker(
        Mode(
            "standalone",
            {**modes[1].parameters, "ProjectPath": str(project)},
        ),
        StubProcess(None),
        0.0,
    )
    removed = run_ci_modes.sweep_prelaunch_malformed_meta(modes[0], [peer])
    assert removed == []
    assert malformed.is_file()


def test_prelaunch_sweep_defers_while_ended_peer_group_has_live_processes(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, _preparation, _private, datastores = make_uds_repair_inputs(
        tmp_path, ("editmode", "standalone")
    )
    project = datastores["editmode"].parent.parent
    assets = project / "Assets"
    assets.mkdir(parents=True)
    malformed = assets / "Resources.meta"
    malformed.write_text("fileFormatVersion: 2\n", encoding="utf-8")
    peer = Worker(
        Mode(
            "standalone",
            {**modes[1].parameters, "ProjectPath": str(project)},
        ),
        StubProcess(None),
        0.0,
    )
    peer.ended = 0.0

    def live_process_group(_worker: Worker) -> bool:
        return False

    monkeypatch.setattr(run_ci_modes, "worker_process_group_empty", live_process_group)
    removed = run_ci_modes.sweep_prelaunch_malformed_meta(modes[0], [peer])
    assert removed == []
    assert malformed.is_file()


def test_uds_repair_leaves_store_when_failed_worker_group_has_live_processes(
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)

    def live_process_group(_worker: Worker) -> bool:
        return False

    launches = UdsRepairLaunches(datastores)
    monkeypatch.setattr(run_ci_modes, "worker_process_group_empty", live_process_group)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is False
    assert launches.real_launches() == ["editmode", "playmode"]
    assert (datastores["editmode"] / "mdb.dat").is_file()
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "failure", "playmode": "success"}
    assert "process group still has live processes" in capsys.readouterr().out


def test_uds_repair_launch_failure_keeps_the_original_log_in_place(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path)
    launches = UdsRepairLaunches(datastores, fail_repair_launch=True)
    with pytest.raises(OSError, match="controlled repair launch fault"):
        run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    # The replacement stream opened in append mode, so even though launch raised,
    # the original crash log survives in place for the receipt and failure report.
    log = (tmp_path / "editmode" / "mode-controller.log").read_text(encoding="utf-8")
    assert "MDB_CORRUPTED" in log
    assert "Failed to initialise UDS client" in log
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "failure", "playmode": "failure"}
    assert sorted(worker["Mode"] for worker in receipt["Workers"]) == [
        "editmode",
        "playmode",
    ]
    assert "MDB_CORRUPTED" in capsys.readouterr().out


@pytest.mark.parametrize("isolate_player_builds", [False, True])
def test_uds_repair_launch_waits_for_the_last_workers_startup(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, isolate_player_builds: bool
) -> None:
    # Standalone is the last scheduled worker (its barrier is skipped at launch
    # because nothing follows it in pending); the repair queued behind it must
    # still wait for standalone's delayed marker before launching.
    modes, preparation, private, datastores = make_uds_repair_inputs(
        tmp_path, ("editmode", "standalone")
    )
    marker, exit_polls = 6, 20
    launches = UdsRepairLaunches(datastores, peer_marker_polls=marker, peer_exit_polls=exit_polls)
    success = run_uds_repair_scenario(
        tmp_path,
        monkeypatch,
        launches,
        modes,
        preparation,
        private,
        max_workers=2,
        isolate_player_builds=isolate_player_builds,
    )
    assert success is True
    assert launches.real_launches() == ["editmode", "standalone", "editmode"]
    assert launches.peer_marker_seen_at_launch[-1] is True
    assert launches.peer_polls_at_launch[-1] >= (exit_polls if isolate_player_builds else marker)


def test_refill_does_not_launch_after_barrier_exit_past_deadline(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, private = fake_run_inputs(tmp_path, ("editmode", "standalone"))
    launches = FakeLaunches(tmp_path, [(None, 3, 1), (None, 10_000, 0)])
    clock = FakeStartupClock()
    stopped: list[Worker] = []
    monkeypatch.setattr(run_ci_modes, "launch", launches.launch)
    monkeypatch.setattr(run_ci_modes, "stop", stopped.append)
    monkeypatch.setattr(run_ci_modes, "WORKER_STARTUP_POLL_SECONDS", 0.25)
    shell = "pwsh"
    with pytest.raises(TimeoutError, match="Unity mode deadline expired"):
        run(
            modes,
            preparation,
            private=private,
            shell=shell,
            environment={},
            timeout=0.2,
            receipt=tmp_path / "receipt.json",
            output=None,
            max_workers=2,
            clock=clock.monotonic,
            sleep=clock.sleep,
        )
    assert "standalone" not in launches.modes
    assert launches.first_worker is not None
    assert launches.first_worker in stopped
    output = capsys.readouterr().out
    assert output.count("Unity mode worker editmode exited 1 at") == 1


def test_uds_repair_relaunches_a_single_last_launched_worker(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    modes, preparation, private, datastores = make_uds_repair_inputs(tmp_path, ("editmode",))
    launches = UdsRepairLaunches(datastores)
    success = run_uds_repair_scenario(tmp_path, monkeypatch, launches, modes, preparation, private)
    assert success is True
    assert launches.real_launches() == ["editmode", "editmode"]
    assert not datastores["editmode"].exists()
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {"editmode": "success"}


@pytest.mark.parametrize(
    ("log_text", "expected"),
    [
        (
            "Failed to open ReferencesTable: MDB_CORRUPTED: Located page was wrong type\n",
            "MDB_CORRUPTED",
        ),
        (
            "Failed to initialise UDS client in the Editor\n",
            "Failed to initialise UDS client",
        ),
        (UDS_CORRUPTION_LOG + f"{UDS_READY} done\n", None),
        (f"{UDS_READY} done\nordinary failure\n", None),
        ("ordinary failure\n", None),
    ],
    ids=["mdb", "uds-init", "signature-with-ready-marker", "ready-only", "ordinary"],
)
def test_uds_failure_signature_needs_a_signature_and_no_ready_marker(
    tmp_path: Path, log_text: str, expected: str | None
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_text(log_text, encoding="utf-8")
    assert uds_failure_signature(log) == expected
    assert uds_failure_signature(tmp_path / "absent.log") is None


def healthy_phase_lines(ordinal: int, phase: str, value: int, *, uds: str = "required") -> str:
    invocation = phase_id(value)
    return (
        phase_begin(ordinal, phase, invocation, uds)
        + f"{UDS_READY} {phase} ready\n"
        + phase_end(ordinal, phase, invocation)
    )


def corrupted_phase_lines(
    ordinal: int,
    phase: str,
    value: int,
    *,
    uds: str = "required",
    ready_after: bool = False,
) -> str:
    invocation = phase_id(value)
    lines = phase_begin(ordinal, phase, invocation, uds) + UDS_CORRUPTION_LOG
    if ready_after:
        lines += f"{UDS_READY} {phase} ready\n"
    return lines + phase_end(ordinal, phase, invocation)


@pytest.mark.parametrize(
    ("log_text", "expected"),
    [
        (
            healthy_phase_lines(1, "configure", 1) + corrupted_phase_lines(2, "build", 2),
            "MDB_CORRUPTED",
        ),
        (
            healthy_phase_lines(1, "configure", 1)
            + corrupted_phase_lines(2, "build", 2, ready_after=True),
            None,
        ),
        (
            corrupted_phase_lines(1, "configure", 1)
            + healthy_phase_lines(2, "license-return", 2, uds="none"),
            "MDB_CORRUPTED",
        ),
        (
            healthy_phase_lines(1, "configure", 1)
            + healthy_phase_lines(2, "build", 2)
            + corrupted_phase_lines(3, "test", 3),
            "MDB_CORRUPTED",
        ),
        (
            healthy_phase_lines(1, "configure", 1)
            + healthy_phase_lines(2, "build", 2)
            + corrupted_phase_lines(3, "test", 3, ready_after=True),
            None,
        ),
        (
            corrupted_phase_lines(1, "license-return", 1, uds="none"),
            None,
        ),
    ],
    ids=[
        "later-phase-corruption-after-healthy-configure",
        "later-phase-post-startup-failure",
        "configure-corruption-before-cleanup-return",
        "third-phase-corruption",
        "third-phase-post-startup-failure",
        "auxiliary-only-corruption-is-not-repaired",
    ],
)
def test_uds_failure_signature_judges_the_failing_editor_phase_segment(
    tmp_path: Path, log_text: str, expected: str | None
) -> None:
    log = tmp_path / "mode-controller.log"
    log.write_text(log_text, encoding="utf-8")
    assert uds_failure_signature(log) == expected


def test_project_generation_fingerprint_matches_the_wrapper_inputs(
    tmp_path: Path,
) -> None:
    modes, _preparation, _private, _datastores = make_uds_repair_inputs(tmp_path)
    assert modes
    repository = Path(str(modes[0].parameters["RepoRoot"]))
    assert project_generation_fingerprint(repository) == expected_wrapper_fingerprint(repository)
    (repository / FRAMEWORK_FINGERPRINT_INPUTS[0]).unlink()
    assert project_generation_fingerprint(repository) is None


def test_corrupted_datastore_path_uses_logged_then_computed_project(
    tmp_path: Path,
) -> None:
    modes, _preparation, _private, datastores = make_uds_repair_inputs(tmp_path)
    log = tmp_path / "mode-controller.log"
    # No logged ProjectPath: the workspace recomputation from the mode parameters decides.
    log.write_text(UDS_CORRUPTION_LOG, encoding="utf-8")
    assert corrupted_datastore_path(modes[0], log) == datastores["editmode"]
    # A logged ProjectPath is the project that actually ran and outranks the recomputation.
    other_project = tmp_path / "logged-project"
    other_datastore = other_project / "Library" / "DataStore"
    other_datastore.mkdir(parents=True)
    log.write_text(f"ProjectPath: {other_project}\n{UDS_CORRUPTION_LOG}", encoding="utf-8")
    assert corrupted_datastore_path(modes[0], log) == other_datastore
    # Two distinct logged paths are ambiguous: nothing may be deleted.
    second_project = tmp_path / "second-logged-project"
    (second_project / "Library" / "DataStore").mkdir(parents=True)
    log.write_text(
        f"ProjectPath: {other_project}\nProjectPath: {second_project}\n{UDS_CORRUPTION_LOG}",
        encoding="utf-8",
    )
    assert corrupted_datastore_path(modes[0], log) is None
    # An explicit ProjectPath parameter outranks every logged value.
    explicit_project = tmp_path / "explicit-project"
    explicit_datastore = explicit_project / "Library" / "DataStore"
    explicit_datastore.mkdir(parents=True)
    explicit_mode = Mode("editmode", {**modes[0].parameters, "ProjectPath": str(explicit_project)})
    assert corrupted_datastore_path(explicit_mode, log) == explicit_datastore
    # A candidate without an existing DataStore yields no deletion at all.
    bare_project = tmp_path / "bare-project"
    bare_project.mkdir()
    log.write_text(f"ProjectPath: {bare_project}\n{UDS_CORRUPTION_LOG}", encoding="utf-8")
    assert corrupted_datastore_path(modes[0], log) is None


def test_exit_evidence_runs_once_without_blocking_the_wait_loop(tmp_path: Path) -> None:
    release = threading.Event()
    ran: list[list[str]] = []

    def runner(command: list[str]) -> tuple[str, str]:
        ran.append(command)
        assert release.wait(10)
        return f"{command[0]} output\n", ""

    first = Worker(Mode("standalone", {"ArtifactsPath": str(tmp_path / "a")}), StubProcess(-1), 0.0)
    second = Worker(Mode("playmode", {"ArtifactsPath": str(tmp_path / "b")}), StubProcess(-1), 0.0)
    evidence = ExitEvidence({"snapshot.json": ["snapshot"]}, runner)
    started = time.monotonic()
    evidence(first)
    evidence(second)
    # The caller (wait()) returns at once while the capture is still blocked.
    assert time.monotonic() - started < 1
    assert not (tmp_path / "a/snapshot.json").exists()
    release.set()
    evidence.join()
    assert ran == [["snapshot"]]
    assert (tmp_path / "a/snapshot.json").read_text(encoding="utf-8") == "snapshot output\n"
    assert not (tmp_path / "a/snapshot.json.stderr.txt").exists()
    assert not (tmp_path / "b").exists()


def test_exit_evidence_thread_start_failure_leaves_join_a_no_op(
    monkeypatch: pytest.MonkeyPatch,
) -> None:
    def refuse(_self: threading.Thread) -> None:
        raise RuntimeError("can't start new thread")

    monkeypatch.setattr(threading.Thread, "start", refuse)
    evidence = ExitEvidence({"snapshot.json": ["snapshot"]})
    worker = Worker(Mode("standalone", {"ArtifactsPath": "unused"}), StubProcess(-1), 0.0, 1.0)
    with pytest.raises(RuntimeError):
        evidence(worker)
    evidence.join()


def test_exit_evidence_join_without_a_capture_returns() -> None:
    ExitEvidence({"snapshot.json": ["snapshot"]}).join()


def test_exit_evidence_capture_records_failures_apart_and_redacts(
    tmp_path: Path,
) -> None:
    worker = Worker(
        Mode("playmode", {"ArtifactsPath": str(tmp_path / "playmode")}),
        StubProcess(-1),
        0.0,
        1.0,
    )
    secret = "ghp_" + "a" * 36

    def runner(command: list[str]) -> tuple[str, str]:
        if command == ["broken"]:
            raise subprocess.TimeoutExpired("broken", 20)
        return (
            f'{{"Name": "tool", "Token": "{secret}"}}\n',
            "warning\n[command exited 2]\n",
        )

    capture_exit_evidence(worker, {"a.txt": ["broken"], "b.json": ["fine"]}, runner)
    folder = tmp_path / "playmode"
    assert (folder / "a.txt").read_text(encoding="utf-8") == ""
    assert (
        (folder / "a.txt.stderr.txt")
        .read_text(encoding="utf-8")
        .startswith("[capture failed: TimeoutExpired: ")
    )
    saved = (folder / "b.json").read_text(encoding="utf-8")
    assert secret not in saved
    assert saved.startswith('{"Name": "tool", ')
    assert (folder / "b.json.stderr.txt").read_text(encoding="utf-8") == (
        "warning\n[command exited 2]\n"
    )


def test_a_killed_real_worker_is_named_as_killed_when_it_dies(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    environment["CONTROL_KILLED"] = "standalone"
    environment["CONTROL_SLOW"] = "editmode"
    success = run(
        modes,
        preparation,
        private=tmp_path,
        shell=shell,
        environment=environment,
        timeout=CONTROL_WATCHDOG_SECONDS,
        receipt=tmp_path / "receipt.json",
        output=None,
    )
    assert success is False
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == {
        "editmode": "success",
        "playmode": "success",
        "standalone": "failure",
    }
    code = next(w["ExitCode"] for w in receipt["Workers"] if w["Mode"] == "standalone")
    # .NET Process.Kill is TerminateProcess(-1) on Windows: the signature of #1452.
    assert code == (-1 if sys.platform == "win32" else -9)
    lines = capsys.readouterr().out.splitlines()
    noted = [line for line in lines if line.startswith("Unity mode worker standalone ")]
    assert len(noted) == 1
    assert noted[0].endswith(f": {exit_cause(code)}.")
    # Named while editmode still ran: it completes five seconds after the kill.
    stamp = noted[0].split(" at ", 1)[1].split(",", 1)[0]
    noted_at = calendar.timegm(time.strptime(stamp, "%Y-%m-%dT%H:%M:%SZ"))
    completed_at = (tmp_path / "events/editmode.completed").stat().st_mtime
    assert noted_at < completed_at - 2
    evidence = [
        tmp_path / "standalone" / name
        for name in ("worker-exit-processes.json", "worker-exit-events.txt")
    ]
    if sys.platform == "win32":
        snapshot = json.loads(evidence[0].read_text(encoding="utf-8"))
        assert all("CommandLine" not in item for item in snapshot)
        assert any(item["ProcessId"] == os.getpid() for item in snapshot)
        assert evidence[1].is_file()
    else:
        assert not any(path.exists() for path in evidence)


@pytest.mark.parametrize(
    ("log_text", "named"),
    [
        (
            (
                "[Licensing::Client] Successfully resolved entitlement details\n"
                "License revoked: Unity Pro and Asset Store licenses have been revoked.\n"
            ),
            True,
        ),
        (
            (
                "License revoked: Unity Pro and Asset Store licenses have been revoked.\n"
                + "shutdown output\n" * (4 * WORKER_LOG_TAIL_BYTES // 16)
            ),
            True,
        ),
        (
            "[Licensing::Client] Successfully resolved entitlement details\nTests failed\n",
            False,
        ),
    ],
    ids=["revoked", "revoked before a long shutdown", "ordinary failure"],
)
def test_failed_worker_names_a_revoked_license_as_its_cause(
    tmp_path: Path, log_text: str, named: bool, capsys: pytest.CaptureFixture[str]
) -> None:
    (tmp_path / "mode-controller.log").write_bytes(log_text.encode("utf-8"))
    mode = Mode("editmode", {"ArtifactsPath": str(tmp_path)})
    report_failed_workers([Worker(mode, StubProcess(1), 0.0, 1.0)])
    lines = capsys.readouterr().out.splitlines()
    cause = (
        "::error::Unity revoked the license of the editmode worker, "
        "so its failure is the license, not the tests (#1458)."
    )
    assert (cause in lines) is named
    if named:
        # Named before the fenced tail, so it stays a live annotation.
        assert lines.index(cause) < next(
            i for i, x in enumerate(lines) if x.startswith("::group::")
        )


def test_failed_cause_scan_keeps_the_worker_log_tail(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    (tmp_path / "mode-controller.log").write_bytes(b"worker tail line\n")

    def unreadable(*_args: object, **_kwargs: object) -> bool:
        raise OSError("controlled scan fault")

    monkeypatch.setattr(run_ci_modes, "log_contains", unreadable)
    mode = Mode("editmode", {"ArtifactsPath": str(tmp_path)})
    report_failed_workers([Worker(mode, StubProcess(1), 0.0, 1.0)])
    lines = capsys.readouterr().out.splitlines()
    assert lines[1] == "Could not scan the editmode worker log for its cause: controlled scan fault"
    assert "worker tail line" in lines
    assert not any("worker log is unavailable" in line for line in lines)


@pytest.mark.parametrize("split", [0, 1, 7, 15])
def test_log_contains_finds_a_marker_split_across_chunks(tmp_path: Path, split: int) -> None:
    marker = "License revoked:"
    log = tmp_path / "mode-controller.log"
    log.write_bytes(b"x" * (64 - split) + marker.encode("utf-8") + b"y" * 64)
    assert log_contains(log, marker, chunk_bytes=64)
    assert not log_contains(log, "License restored:", chunk_bytes=64)


class RefusingStream:
    encoding = "ascii"

    def __init__(self) -> None:
        self.lines: list[str] = []

    def write(self, text: str) -> int:
        if "::error::" in text:
            raise UnicodeEncodeError("ascii", text, 0, 1, "controlled refusal")
        self.lines.append(text)
        return len(text)

    def flush(self) -> None:
        return None


def test_reporting_fault_is_contained(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    stream = RefusingStream()
    monkeypatch.setattr(sys, "stdout", stream)
    mode = Mode("playmode", {"ArtifactsPath": str(tmp_path)})
    report_failed_workers([Worker(mode, StubProcess(1), 0.0, 1.0)])
    assert "".join(stream.lines) == (
        "Could not report failed Unity mode workers: UnicodeEncodeError\n"
    )


def test_reporting_fault_never_hides_receipt_outputs_or_outcomes(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    def refuse(_workers: list[Worker]) -> None:
        raise UnicodeEncodeError("ascii", "\u00e9", 0, 1, "controlled refusal")

    monkeypatch.setattr(run_ci_modes, "write_failed_worker_reports", refuse)
    modes, preparation, environment, shell = make_control(
        tmp_path, hold_milliseconds=SHORT_CONTROL_HOLD_MILLISECONDS
    )
    environment["CONTROL_FAIL"] = "playmode"
    output = tmp_path / "github-output"
    success = run(
        modes,
        preparation,
        private=tmp_path,
        shell=shell,
        environment=environment,
        timeout=CONTROL_WATCHDOG_SECONDS,
        receipt=tmp_path / "receipt.json",
        output=output,
    )
    assert success is False
    expected = {"editmode": "success", "playmode": "failure", "standalone": "success"}
    assert output.read_text(encoding="utf-8") == "".join(
        f"{name}={outcome}\n" for name, outcome in expected.items()
    )
    receipt = json.loads((tmp_path / "receipt.json").read_text(encoding="utf-8"))
    assert receipt["Outcomes"] == expected
    printed = capsys.readouterr().out
    assert printed.index("Could not report failed Unity mode workers: UnicodeEncodeError") < (
        printed.index(f"Unity mode outcomes: {json.dumps(expected, sort_keys=True)}")
    )


@pytest.mark.parametrize(("returncode", "contained"), [(1, True), (0, False)])
def test_failed_worker_evidence_move_fault_is_contained_but_success_stays_strict(
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
    returncode: int,
    contained: bool,
) -> None:
    folder = tmp_path / "editmode/isolated"
    for part in ("compilation", "migration", "idle-editor"):
        (folder / part).mkdir(parents=True)
    original = shutil.move

    def locked_migration(source: str, destination: Path) -> object:
        if Path(source).name == "migration":
            raise PermissionError("controlled lock")
        return original(source, destination)

    monkeypatch.setattr(shutil, "move", locked_migration)
    mode = Mode(
        "editmode_isolated",
        {"ArtifactsPath": str(folder), "UnityVersion": "6000.6.0f1"},
    )
    worker = Worker(mode, StubProcess(returncode), 0.0, 1.0)
    if not contained:
        with pytest.raises(PermissionError, match="controlled lock"):
            publish_isolated_evidence(worker)
        return
    publish_isolated_evidence(worker)
    assert capsys.readouterr().out == (
        "::warning::Could not publish failed editmode_isolated migration evidence: "
        "controlled lock\n"
    )
    assert (tmp_path / "editmode/compilation").is_dir()
    assert (tmp_path / "editmode/idle-editor").is_dir()
    assert (folder / "migration").is_dir()
    assert not (tmp_path / "editmode/migration").exists()


def test_missing_worker_log_still_reports_the_failed_worker(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    mode = Mode("playmode", {"ArtifactsPath": str(tmp_path / "absent")})
    report_failed_workers([Worker(mode, StubProcess(3), 0.0, 1.0)])
    lines = capsys.readouterr().out.splitlines()
    assert lines[0].startswith(f"::error::Unity mode worker playmode exited 3 ({exit_cause(3)}), ")
    assert lines[1].startswith("The playmode worker log is unavailable: ")
    assert len(lines) == 2


@pytest.mark.skipif(sys.platform != "win32", reason="Windows worker job lifetime")
def test_windows_controller_keeps_shared_service_and_releases_owned_directory(
    tmp_path: Path,
) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    project = tmp_path / "projects" / "generated"
    evidence = {
        "Assets/Editor/UhCiTestConfigurator.cs": b"public static class UhCiTestConfigurator {}",
        "Assets/OdinLiveAddress-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/source.txt": b"source control",
        "Library/WallstopOdinMigrationApply/active.txt": b"active migration",
        "Library/WallstopOdinMigrationBackups/backup/state.json": b"backup control",
        "Library/cache.bin": b"cache control",
    }
    for relative, data in evidence.items():
        path = project / relative
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
    stop_service = tmp_path / "stop-service"
    service = tmp_path / "service.py"
    service.write_text(
        """
import os
import socket
import sys
import time
from pathlib import Path

port_path = Path(os.environ["UH_PROBE_DIRECTORY"]) / "port"
response = b"workspace-service"
if sys.argv[1] == "listen":
    stop = port_path.with_name("stop-service")
    deadline = time.monotonic() + 90
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        listener.settimeout(0.2)
        pending = port_path.with_suffix(".tmp")
        pending.write_text(str(listener.getsockname()[1]), encoding="ascii")
        pending.replace(port_path)
        while not stop.exists() and time.monotonic() < deadline:
            try:
                connection, _ = listener.accept()
            except TimeoutError:
                continue
            with connection:
                connection.settimeout(2)
                connection.sendall(response)
else:
    port = int(port_path.read_text(encoding="ascii"))
    with socket.create_connection(("127.0.0.1", port), timeout=2) as connection:
        with connection.makefile("rb") as reader:
            if reader.read(len(response) + 1) != response:
                sys.exit(2)
""",
        encoding="utf-8",
    )
    source = Path(environment["UH_MODE_RUNNER"])
    suffix = "        if ($env:CONTROL_HANG -eq $TestMode) {"
    control = r"""
        if ($TestMode -eq 'editmode') {
            [IO.File]::WriteAllText((Join-Path $env:UH_PROBE_DIRECTORY 'owner-id'), [string]$PID)
            $arguments = @(('"' + $env:UH_PROBE_SERVICE + '"'), 'listen')
            $server = Start-Process -PassThru -FilePath $env:UH_PROBE_PYTHON -ArgumentList $arguments -WorkingDirectory (Join-Path $env:UH_PROBE_DIRECTORY 'projects/generated')
            $until = [datetime]::UtcNow.AddSeconds(15)
            while (-not (Test-Path -LiteralPath (Join-Path $env:UH_PROBE_DIRECTORY 'first-request'))) {
                if ($server.HasExited -or [datetime]::UtcNow -gt $until) { throw 'Service did not receive first request.' }
                Start-Sleep -Milliseconds 25
            }
        }
        if ($TestMode -eq 'playmode') {
            $until = [datetime]::UtcNow.AddSeconds(15)
            while (-not (Test-Path -LiteralPath (Join-Path $env:UH_PROBE_DIRECTORY port))) {
                if ([datetime]::UtcNow -gt $until) { throw 'Service did not start.' }
                Start-Sleep -Milliseconds 25
            }
            & $env:UH_PROBE_PYTHON $env:UH_PROBE_SERVICE connect
            if ($LASTEXITCODE -ne 0) { throw 'Initial service use failed.' }
            [IO.File]::WriteAllText((Join-Path $env:UH_PROBE_DIRECTORY 'first-request'), 'ok')
            $ownerId = [int][IO.File]::ReadAllText((Join-Path $env:UH_PROBE_DIRECTORY 'owner-id'))
            $owner = Get-Process -Id $ownerId -ErrorAction SilentlyContinue
            if ($null -ne $owner -and -not $owner.WaitForExit(15000)) { throw 'Owner did not finish.' }
            & $env:UH_PROBE_PYTHON $env:UH_PROBE_SERVICE connect
            if ($LASTEXITCODE -ne 0) { throw 'Shared service was interrupted.' }
            [IO.File]::WriteAllText((Join-Path $env:UH_PROBE_DIRECTORY 'second-request'), 'ok')
        }
"""
    worker_script = source.read_text(encoding="utf-8")
    assert worker_script.count(suffix) == 1
    source.write_text(worker_script.replace(suffix, control + suffix), encoding="utf-8")
    environment.update(
        UH_PROBE_SERVICE=str(service),
        UH_PROBE_DIRECTORY=str(tmp_path),
        UH_PROBE_PYTHON=sys.executable,
    )
    retain = tmp_path / "retain.ps1"
    retain.write_text(
        "param([string]$Helper, [string]$Project)\n"
        "$ErrorActionPreference = 'Stop'\n"
        ". $Helper\n"
        "(Move-UnityProjectWithMigrationResidue -Project $Project).RetainedPath\n",
        encoding="utf-8",
    )
    command = [
        shell,
        "-NoProfile",
        "-File",
        str(retain),
        str(ROOT / "scripts/unity/lib/project-workspace.ps1"),
        str(project),
    ]
    try:
        success = run(
            modes,
            preparation,
            private=tmp_path,
            shell=shell,
            environment=environment,
            # The shared service must outlive the controller to prove job cleanup.
            timeout=45,
            receipt=tmp_path / "receipt.json",
            output=None,
        )
        assert success, (tmp_path / "playmode/mode-controller.log").read_text(encoding="utf-8")
        assert (tmp_path / "second-request").read_text(encoding="utf-8") == "ok"

        conflict = tmp_path / "retained-projects"
        conflict.write_bytes(b"existing conflict")
        refused = subprocess.run(command, capture_output=True, text=True, timeout=30, check=False)
        assert refused.returncode != 0
        assert conflict.read_bytes() == b"existing conflict"
        for relative, data in evidence.items():
            assert (project / relative).read_bytes() == data
        conflict.unlink()

        moved = subprocess.run(command, capture_output=True, text=True, timeout=30, check=True)
        retained = Path(moved.stdout.strip())
        assert retained.parent == conflict
        assert not project.exists()
        for relative, data in evidence.items():
            assert (retained / relative).read_bytes() == data
    finally:
        stop_service.touch()


@pytest.mark.parametrize(
    "damage", ["state", "owner", "version", "editor", "job", "central", "size"]
)
def test_invalid_session_never_activates_or_starts_tests(tmp_path: Path, damage: str) -> None:
    modes, preparation, environment, shell = make_control(tmp_path)
    path = tmp_path / "session.json"
    document = json.loads(path.read_text(encoding="utf-8"))
    if damage == "state":
        document["State"] = "activated"
    elif damage == "owner":
        document["OwnerProcessId"] += 1
    elif damage == "version":
        document["UnityVersion"] = "2021.3.45f1"
    elif damage == "editor":
        document["EditorPath"] = str(tmp_path / "different.exe")
    elif damage == "job":
        document["Identity"]["GITHUB_JOB"] = environment.get("GITHUB_JOB", "") + "-different"
    elif damage == "central":
        environment["UH_CENTRAL_LICENSE_RETURN"] = "false"
    path.write_text(" " * 16385 if damage == "size" else json.dumps(document), encoding="utf-8")
    reason = {
        "central": "A shared license session requires central return ownership.",
        "size": "Invalid shared Unity license session file.",
        "job": "Shared Unity license session belongs to another workflow job.",
    }.get(damage, "Shared Unity license session identity differs from this worker.")
    assert_preparation_rejected(
        tmp_path, modes, preparation, environment, shell, expected_reason=reason, timeout=20
    )


def test_workflow_requires_controller_and_mode_success_before_using_results() -> None:
    document = cast(
        "dict[str, object]",
        yaml.safe_load((ROOT / ".github/workflows/unity-tests.yml").read_text()),
    )
    jobs = cast("dict[str, dict[str, object]]", document["jobs"])
    for name in ("unity-tests", "unity-tests-single-threaded"):
        steps = cast("list[dict[str, object]]", jobs[name]["steps"])
        controller = next(step for step in steps if step.get("id") == "run_modes")
        assert "github.event_name != 'workflow_dispatch'" in str(controller["if"])
        assert "steps.unity_lock.outputs.acquired == 'true'" in str(controller["if"])
        controller_environment = cast("dict[str, object]", controller["env"])
        profile = (
            "core-assembly-profiles"
            if name.endswith("single-threaded")
            else "integration-assembly-profiles"
        )
        assert (
            controller_environment["UH_PARALLEL_ASSEMBLY_PROFILES"]
            == "${{ needs.matrix-config.outputs." + profile + " }}"
        )
        assert controller_environment["GIT_CONFIG_GLOBAL"] == "${{ runner.temp }}/uh-gitconfig"
        program = str(controller["run"])
        assert program.count("./scripts/unity/assert-no-active-unity-editor.ps1") == 2
        assert (
            "--single-threaded" in program
            if name.endswith("single-threaded")
            else "--single-threaded" not in program
        )
        for step in steps:
            if step.get("id") not in (
                "run_editmode",
                "run_playmode",
                "run_standalone",
                "run_proto_only",
            ):
                continue
            environment = cast("dict[str, object]", step["env"])
            assert environment["UH_MODE_CONTROLLER_OUTCOME"] == "${{ steps.run_modes.outcome }}"
            mode = str(step["id"]).removeprefix("run_")
            assert environment["UH_MODE_OUTCOME"] == "${{ steps.run_modes.outputs." + mode + " }}"
            body = str(step["run"])
            assert (
                "$env:UH_MODE_CONTROLLER_OUTCOME -cne 'success' -or $env:UH_MODE_OUTCOME -cne 'success'"
                in body
            )
            assert body.index("$env:UH_CONCURRENT_RUN") < body.index(
                "./scripts/unity/run-ci-tests.ps1"
            )


def seed_repository(path: Path) -> None:
    path.mkdir()
    git(path, "init")
    git(path, "config", "user.name", "Fixture")
    git(path, "config", "user.email", "fixture@example.invalid")
    (path / "Source.cs").write_text("original\n", encoding="utf-8")
    shell = shutil.which("pwsh")
    assert shell is not None
    helper = str(ROOT / "scripts/git-staging-helpers.ps1").replace("'", "''")
    subprocess.run(
        [
            shell,
            "-NoProfile",
            "-Command",
            f". '{helper}'; if ((Invoke-GitAddWithRetry -Items @('.')) -ne 0) {{ exit 1 }}",
        ],
        cwd=path,
        capture_output=True,
        check=True,
        timeout=30,
    )
    git(path, "commit", "-m", "Seed fixture")


def test_owned_source_worktrees_isolate_mutations_and_refresh_the_same_commit(
    tmp_path: Path,
) -> None:
    repository = tmp_path / "repository"
    seed_repository(repository)
    modes = [Mode(name, {"RepoRoot": str(repository)}) for name in ("editmode", "playmode")]
    cache = tmp_path / "cache"
    copies = isolate_sources(modes, repository, cache)
    first = Path(str(copies[0].parameters["RepoRoot"]))
    second = Path(str(copies[1].parameters["RepoRoot"]))
    (first / "Source.cs").write_text("changed by compiler fixture\n", encoding="utf-8")
    (first / "Unexpected.cs").write_text("untracked fixture residue\n", encoding="utf-8")
    assert (second / "Source.cs").read_text(encoding="utf-8") == "original\n"
    assert (repository / "Source.cs").read_text(encoding="utf-8") == "original\n"
    assert git(repository, "status", "--porcelain") == ""
    refreshed = isolate_sources(modes, repository, cache)
    assert [item.parameters["RepoRoot"] for item in refreshed] == [
        item.parameters["RepoRoot"] for item in copies
    ]
    assert (first / "Source.cs").read_text(encoding="utf-8") == "original\n"
    assert not (first / "Unexpected.cs").exists()
    assert git(first, "rev-parse", "HEAD") == git(repository, "rev-parse", "HEAD")


@pytest.mark.parametrize("damage", ["unowned", "wrong owner", "nested checkout"])
def test_unknown_source_paths_are_preserved(tmp_path: Path, damage: str) -> None:
    repository = tmp_path / "repository"
    seed_repository(repository)
    mode = Mode("editmode", {"RepoRoot": str(repository)})
    cache = repository / "nested" if damage == "nested checkout" else tmp_path / "cache"
    destination = cache / "editmode"
    destination.mkdir(parents=True)
    canary = destination / "Canary.cs"
    canary.write_text("preserve me\n", encoding="utf-8")
    if damage == "wrong owner":
        (cache / ".editmode.owner.json").write_text('{"SchemaVersion":2}', encoding="utf-8")
    with pytest.raises(ValueError, match=r"ownership|no ownership|outside"):
        isolate_sources([mode], repository, cache)
    assert canary.read_text(encoding="utf-8") == "preserve me\n"


@pytest.mark.parametrize(("combined", "failed"), [(False, False), (True, False), (True, True)])
def test_complete_cli_preserves_equivalent_isolated_mode_groups(
    tmp_path: Path, combined: bool, failed: bool
) -> None:
    _modes, _preparation, environment, _shell = make_control(
        tmp_path,
        hold_milliseconds=(
            DEFAULT_CONTROL_HOLD_MILLISECONDS if combined else SHORT_CONTROL_HOLD_MILLISECONDS
        ),
    )
    repository = tmp_path / "repository"
    seed_repository(repository)
    runner = repository / "scripts/unity/run-ci-tests.ps1"
    runner.parent.mkdir(parents=True)
    runner.write_text(
        Path(environment["UH_MODE_RUNNER"]).read_text(encoding="utf-8"),
        encoding="utf-8",
    )
    if combined:
        source = runner.read_text(encoding="utf-8")
        marker = "        $expectedWorkers = [int]$env:CONTROL_MODE_COUNT"
        assert marker in source
        source = source.replace(
            marker,
            "        if ($ProjectScope -like '*shard-1') { $workerName = 'editmode_shard' }\n"
            "        if ($ProjectScope -like 'single-threaded*') { $workerName = 'st_' + $workerName }\n"
            + marker,
        )
        source = source.replace(
            "$env:CONTROL_FAIL -eq $TestMode", "$env:CONTROL_FAIL -eq $workerName"
        )
        marker = "        [IO.File]::WriteAllText((Join-Path $ArtifactsPath 'fixture-options.json')"
        assert marker in source
        xml = '<test-run result="Passed" total="1" passed="1" failed="0" skipped="0" inconclusive="0" duration="1"><test-suite type="Assembly" name="ASSEMBLY.dll" result="Passed"><test-case fullname="ASSEMBLY.Case" result="Passed" /></test-suite></test-run>'
        source = source.replace(
            marker,
            f"        if ($EditorPhaseGroup -eq 'Main') {{\n"
            f"            $xml = '{xml}'.Replace('ASSEMBLY', $AssemblyNames)\n"
            "            [IO.File]::WriteAllText((Join-Path $ArtifactsPath 'results.xml'), $xml)\n"
            "        }\n" + marker,
        )
        runner.write_text(source, encoding="utf-8")
    helper = str(ROOT / "scripts/git-staging-helpers.ps1").replace("'", "''")
    shell = shutil.which("pwsh")
    assert shell is not None
    subprocess.run(
        [
            shell,
            "-NoProfile",
            "-Command",
            f". '{helper}'; if ((Invoke-GitAddWithRetry -Items @('.')) -ne 0) {{ exit 1 }}",
        ],
        cwd=repository,
        capture_output=True,
        check=True,
        timeout=30,
    )
    git(repository, "commit", "-m", "Add labeled worker fixture")
    private = tmp_path / "private"
    private.mkdir()
    output = tmp_path / "outputs"
    environment.update(
        RUNNER_TEMP=str(private),
        RUNNER_WORKSPACE=str(tmp_path / "workspace"),
        GITHUB_OUTPUT=str(output),
        UH_PARALLEL_SELECTED_MODES=json.dumps(list(PROFILES)),
        UH_PARALLEL_ASSEMBLY_PROFILES=json.dumps(PROFILES),
        CONTROL_MODE_COUNT="11" if combined else "5",
    )
    if combined:
        environment["UH_PARALLEL_ASSEMBLY_PROFILES"] = json.dumps(
            {**PROFILES, "editmode": "Normal.First;Normal.Second"}
        )
        environment["UH_PARALLEL_SINGLE_THREADED_SELECTED_MODES"] = json.dumps(list(PROFILES))
        environment["UH_PARALLEL_SINGLE_THREADED_ASSEMBLY_PROFILES"] = json.dumps(
            {
                "editmode": "SingleThreaded.First;SingleThreaded.Second",
                "playmode": "SingleThreaded.playmode",
                "standalone": "SingleThreaded.standalone",
            }
        )
        if failed:
            environment["CONTROL_FAIL"] = "st_playmode"
    wrapper = tmp_path / "cli-wrapper.py"
    wrapper.write_text(
        "import sys\nfrom pathlib import Path\n"
        "sys.path.insert(0, "
        + repr(str(ROOT / "scripts/unity"))
        + ")\n"
        + "import run_ci_modes\nrun_ci_modes.ROOT = Path("
        + repr(str(repository))
        + ")\n"
        + "raise SystemExit(run_ci_modes.main())\n",
        encoding="utf-8",
    )
    command = [sys.executable, str(wrapper), "--version", "6000.6.0f1"]
    if combined:
        command.extend(
            [
                "--with-single-threaded",
                "--editmode-shards",
                "2",
                "--max-workers",
                "5",
                "--isolate-player-builds",
            ]
        )
    result = subprocess.run(
        command,
        env=environment,
        capture_output=True,
        text=True,
        check=False,
        timeout=120,
    )
    assert result.returncode == 0, result.stdout + result.stderr
    expected = "editmode=success\nplaymode=success\nstandalone=success\nproto_only=success\n"
    if combined:
        playmode_outcome = "failure" if failed else "success"
        expected += f"st_editmode=success\nst_playmode={playmode_outcome}\nst_standalone=success\n"
    assert output.read_text(encoding="utf-8") == expected
    artifact_paths = list((repository / ".artifacts/unity").rglob("fixture-options.json"))
    worker_count = 11 if combined else 5
    assert len(artifact_paths) == worker_count - int(failed)
    inputs = [json.loads(path.read_text(encoding="utf-8")) for path in artifact_paths]
    assert len({item["RepoRoot"] for item in inputs}) == worker_count - int(failed)
    if combined:
        sources = {item["RepoRoot"] for item in inputs}
        libraries = {
            workspace(
                item["RepoRoot"],
                "6000.6.0f1",
                item["Mode"],
                item["Scope"],
                share_editor=item["ShareEditor"],
                persistent=str(tmp_path / "workspace/unity-workspace"),
                fingerprint="0123456789abcdef",
            )["ProjectPath"]
            for item in inputs
        }
        assert len(libraries) == len(sources)
        single_threaded_inputs = [
            item for item in inputs if "-st" in Path(item["RepoRoot"]).parent.name
        ]
        assert len(single_threaded_inputs) == 5 - int(failed)
        assert all(
            item["Defines"] == ["SINGLE_THREADED", "WALLSTOP_CONCAVE_HULL_STATS"]
            for item in single_threaded_inputs
        )
        assert all(
            item["AssemblyNames"].startswith("SingleThreaded.") for item in single_threaded_inputs
        )
        for variant, prefix in (("", "Normal"), ("-single-threaded", "SingleThreaded")):
            result_path = repository / f".artifacts/unity/6000.6.0f1-editmode{variant}/results.xml"
            xml_text = result_path.read_text(encoding="utf-8")
            assert f"{prefix}.First.dll" in xml_text
            assert f"{prefix}.Second.dll" in xml_text
    assert str(repository) not in {item["RepoRoot"] for item in inputs}
    receipt = json.loads(
        (repository / ".artifacts/unity/6000.6.0f1-editmode/mode-timings.json").read_text(
            encoding="utf-8"
        )
    )
    assert receipt["ControllerCompleted"] is True
    assert len({worker["Mode"] for worker in receipt["Workers"]}) == worker_count
    if combined:
        intervals = sorted(
            [(worker["StartedAfterSeconds"], 1) for worker in receipt["Workers"]]
            + [(worker["EndedAfterSeconds"], -1) for worker in receipt["Workers"]]
        )
        active = peak = 0
        for _, change in intervals:
            active += change
            peak = max(peak, active)
        assert peak == 5
        workers = receipt["Workers"]
        assert [worker["Mode"] for worker in workers[-3:]] == [
            "standalone",
            "st_standalone",
            "proto_only",
        ]
        for index in range(len(workers) - 3, len(workers)):
            assert workers[index]["StartedAfterSeconds"] >= max(
                worker["EndedAfterSeconds"] for worker in workers[:index]
            )
    assert receipt["ElapsedSeconds"] >= max(item["ElapsedSeconds"] for item in receipt["Workers"])


@pytest.mark.skipif(sys.platform != "win32", reason="Windows desktop resource isolation")
@pytest.mark.parametrize("exit_code", [0, 37, 2147483647, 0xC0000005])
def test_windows_workers_have_private_desktops_and_preserve_exit_and_output(
    tmp_path: Path, exit_code: int
) -> None:
    shell = shutil.which("pwsh")
    assert shell is not None
    probe = tmp_path / "desktop-probe.py"
    stages = tmp_path / "desktop-stages.txt"
    probe.write_text(
        """import ctypes
import sys
from ctypes import wintypes
from pathlib import Path

stages = Path(sys.argv[2])
with stages.open("a", encoding="utf-8") as output:
    output.write("probe-started\\n")
user = ctypes.WinDLL("user32", use_last_error=True)
user.GetThreadDesktop.argtypes = (wintypes.DWORD,)
user.GetThreadDesktop.restype = wintypes.HANDLE
user.GetUserObjectInformationW.argtypes = (
    wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p,
    wintypes.DWORD, ctypes.POINTER(wintypes.DWORD),
)
user.GetUserObjectInformationW.restype = wintypes.BOOL
desktop = user.GetThreadDesktop(int(sys.argv[1]))
if not desktop:
    raise ctypes.WinError(ctypes.get_last_error())
name = ctypes.create_unicode_buffer(256)
needed = wintypes.DWORD()
if not user.GetUserObjectInformationW(
    desktop, 2, name, ctypes.sizeof(name), ctypes.byref(needed)
):
    raise ctypes.WinError(ctypes.get_last_error())
print(name.value)
with stages.open("a", encoding="utf-8") as output:
    output.write("probe-completed\\n")
""",
        encoding="utf-8",
    )
    quoted_python = sys.executable.replace("'", "''")
    quoted_probe = str(probe).replace("'", "''")
    quoted_stages = str(stages).replace("'", "''")
    payload = f"""$ErrorActionPreference = 'Stop'
[IO.File]::AppendAllText('{quoted_stages}', "shell-started`n")
& '{quoted_python}' '{quoted_probe}' ([Diagnostics.Process]::GetCurrentProcess().Threads[0].Id) '{quoted_stages}'
if ($LASTEXITCODE -ne 0) {{ throw 'Desktop probe failed.' }}
[IO.File]::AppendAllText('{quoted_stages}', "shell-exiting`n")
[Console]::Error.WriteLine('diagnostic retained')
exit 37
"""
    signed = exit_code if exit_code < 0x80000000 else exit_code - 0x100000000
    payload = payload.replace("exit 37", f"exit {signed}")
    encoded = base64.b64encode(payload.encode("utf-16-le")).decode("ascii")
    names: set[str] = set()
    for _ in range(2):
        try:
            result = subprocess.run(
                [
                    sys.executable,
                    str(ROOT / "scripts/unity/desktop_worker.py"),
                    "--shell",
                    shell,
                    "--encoded-worker",
                    encoded,
                ],
                capture_output=True,
                text=True,
                check=False,
                timeout=20,
                cwd=tmp_path,
            )
        except subprocess.TimeoutExpired as error:
            observed = stages.read_text(encoding="utf-8-sig") if stages.exists() else "not started"
            pytest.fail(
                f"Private desktop worker exceeded 20 seconds; stages={observed!r}; "
                f"stdout={error.stdout!r}; stderr={error.stderr!r}"
            )
        assert result.returncode == exit_code, result.stdout + result.stderr
        name = result.stdout.strip()
        assert name.startswith("uh-mode-")
        assert name not in names
        names.add(name)
        assert result.stderr.strip() == "diagnostic retained"


def test_private_desktop_cli_reports_launch_failure(tmp_path: Path) -> None:
    payload = base64.b64encode("exit 0".encode("utf-16-le")).decode("ascii")
    result = subprocess.run(
        [
            sys.executable,
            str(ROOT / "scripts/unity/desktop_worker.py"),
            "--shell",
            str(tmp_path / "missing shell.exe"),
            "--encoded-worker",
            payload,
        ],
        capture_output=True,
        text=True,
        check=False,
        timeout=20,
    )
    assert result.returncode == 1
    assert "Cannot launch private Unity worker" in result.stderr


@pytest.mark.skipif(sys.platform != "win32", reason="Windows job and directory semantics")
@pytest.mark.parametrize("outcome", ["success", "failure", "cancelled"])
def test_windows_worker_releases_owned_project_and_preserves_foreign_process(
    tmp_path: Path, outcome: str
) -> None:
    shell = shutil.which("pwsh")
    assert shell is not None
    holder = tmp_path / "hold-directory.py"
    holder.write_text(
        "import sys, time\n"
        "from pathlib import Path\n"
        "ready, release = (Path(value) for value in sys.argv[1:])\n"
        "ready.touch()\n"
        "for _ in range(600):\n"
        "    if release.exists():\n"
        "        break\n"
        "    time.sleep(0.05)\n",
        encoding="utf-8",
    )
    project = tmp_path / "project"
    sibling = tmp_path / "sibling"
    for directory in (project, sibling):
        directory.mkdir()
        (directory / "data").write_bytes(b"workspace bytes")
    worker_ready = tmp_path / "worker-ready"
    worker_release = tmp_path / "worker-release"
    foreign_ready = tmp_path / "foreign-ready"
    foreign_release = tmp_path / "foreign-release"
    payload = """
$ErrorActionPreference = 'Stop'
$arguments = @('"' + $env:UH_TEST_HOLDER + '"', '"' + $env:UH_TEST_READY + '"',
               '"' + $env:UH_TEST_RELEASE + '"')
$child = Start-Process -PassThru -FilePath $env:UH_TEST_PYTHON -ArgumentList $arguments `
    -WorkingDirectory $env:UH_TEST_PROJECT
try {
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    while (-not (Test-Path -LiteralPath $env:UH_TEST_READY)) {
        if ($child.HasExited -or $deadline.Elapsed.TotalSeconds -ge 10) {
            throw 'Directory holder did not start.'
        }
        Start-Sleep -Milliseconds 25
    }
    if ($env:UH_TEST_OUTCOME -eq 'cancelled') {
        Start-Sleep -Seconds 30
        throw 'Expected controller cancellation.'
    }
    if ($env:UH_TEST_OUTCOME -eq 'failure') { exit 37 }
    exit 0
} finally { $child.Dispose() }
"""
    encoded = base64.b64encode(payload.encode("utf-16-le")).decode("ascii")
    environment = dict(
        os.environ,
        UH_TEST_HOLDER=str(holder),
        UH_TEST_PROJECT=str(project),
        UH_TEST_READY=str(worker_ready),
        UH_TEST_RELEASE=str(worker_release),
        UH_TEST_PYTHON=sys.executable,
        UH_TEST_OUTCOME=outcome,
    )
    with subprocess.Popen(
        [sys.executable, str(holder), str(foreign_ready), str(foreign_release)],
        cwd=sibling,
    ) as foreign:
        try:
            with subprocess.Popen(
                [
                    sys.executable,
                    str(ROOT / "scripts/unity/desktop_worker.py"),
                    "--shell",
                    shell,
                    "--encoded-worker",
                    encoded,
                ],
                env=environment,
            ) as launcher:
                try:
                    deadline = time.monotonic() + 15
                    while not (worker_ready.exists() and foreign_ready.exists()):
                        assert time.monotonic() < deadline, "Directory holders did not start"
                        time.sleep(0.025)
                    if outcome == "cancelled":
                        worker = Worker(Mode("editmode", {}), launcher, time.monotonic())
                        stop(worker)
                        assert worker.forced
                    else:
                        assert launcher.wait(timeout=15) == (37 if outcome == "failure" else 0)
                    retained = project.rename(tmp_path / "retained")
                    assert (retained / "data").read_bytes() == b"workspace bytes"
                    assert foreign.poll() is None
                    assert (sibling / "data").read_bytes() == b"workspace bytes"
                finally:
                    worker_release.touch()
                    if launcher.poll() is None:
                        launcher.kill()
        finally:
            foreign_release.touch()


def desktop_names() -> set[str]:
    names: set[str] = set()
    if sys.platform == "win32":
        from ctypes import wintypes

        user = ctypes.WinDLL("user32", use_last_error=True)
        callback_type = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.LPWSTR, wintypes.LPARAM)
        user.GetProcessWindowStation.argtypes = ()
        user.GetProcessWindowStation.restype = wintypes.HANDLE
        user.EnumDesktopsW.argtypes = (wintypes.HANDLE, callback_type, wintypes.LPARAM)
        user.EnumDesktopsW.restype = wintypes.BOOL

        def collect(name: str, _context: int) -> bool:
            names.add(name)
            return True

        callback = callback_type(collect)
        if not user.EnumDesktopsW(user.GetProcessWindowStation(), callback, 0):
            raise ctypes.WinError(ctypes.get_last_error())
    return names


@pytest.mark.skipif(sys.platform != "win32", reason="Windows desktop resource isolation")
def test_private_desktops_are_closed_after_success_and_failed_launch(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    identity = uuid.uuid4()
    name = "uh-mode-" + identity.hex
    assert name not in desktop_names()
    monkeypatch.setattr(uuid, "uuid4", lambda: identity)
    shell = shutil.which("pwsh")
    assert shell is not None
    encoded = base64.b64encode("exit 0".encode("utf-16-le")).decode("ascii")
    for _ in range(2):
        with pytest.raises(OSError, match=r"\[WinError 2\]"):
            desktop_worker.run(str(tmp_path / "missing shell.exe"), encoded)
        assert name not in desktop_names()
        assert desktop_worker.run(shell, encoded) == 0
        assert name not in desktop_names()


@pytest.mark.skipif(sys.platform != "win32", reason="Windows desktop compatibility launcher")
def test_powershell_desktop_compatibility_entry_point_from_another_directory(
    tmp_path: Path,
) -> None:
    shell = shutil.which("pwsh")
    assert shell is not None
    payload = "[Console]::WriteLine('compatibility worker'); exit 37"
    encoded = base64.b64encode(payload.encode("utf-16-le")).decode("ascii")
    result = subprocess.run(
        [
            shell,
            "-NoProfile",
            "-NonInteractive",
            "-File",
            str(ROOT / "scripts/unity/desktop-worker.ps1"),
            "-EncodedWorker",
            encoded,
        ],
        cwd=tmp_path,
        capture_output=True,
        text=True,
        check=False,
        timeout=20,
    )
    assert result.returncode == 37, result.stdout + result.stderr
    assert result.stdout.strip() == "compatibility worker"
    assert not result.stderr.strip()


def generate_project_settings(
    project: Path, artifacts: Path, defines: str | None, version: str = "6000.6.0f1"
) -> None:
    shell = shutil.which("pwsh")
    assert shell is not None
    command = [
        shell,
        "-NoProfile",
        "-File",
        str(ROOT / "scripts/unity/run-ci-tests.ps1"),
        "-UnityVersion",
        version,
        "-TestMode",
        "editmode",
        "-ProjectPath",
        str(project),
        "-RepoRoot",
        str(ROOT),
        "-ArtifactsPath",
        str(artifacts),
        "-AssemblyNames",
        "WallstopStudios.UnityHelpers.Tests.Core",
        "-GenerateOnly",
    ]
    if defines is not None:
        command.extend(["-AdditionalScriptingDefines", defines])
    environment = {
        key: value
        for key, value in os.environ.items()
        if key not in {"UNITY_EMAIL", "UNITY_PASSWORD", "UNITY_SERIAL"}
    }
    result = subprocess.run(
        command,
        capture_output=True,
        text=True,
        env=environment,
        timeout=30,
        check=False,
    )
    assert result.returncode == 0, result.stdout + result.stderr
    assert (project / "Assets/Editor/UhCiTestConfigurator.cs").is_file()


@pytest.mark.parametrize(
    ("defines", "expected"),
    [
        ("SINGLE_THREADED", "SINGLE_THREADED"),
        (" FIRST , SECOND;FIRST ", "FIRST;SECOND"),
        ('SYMBOL"\n  injected: value', 'SYMBOL"\n  injected: value'),
    ],
)
def test_new_project_seeds_global_defines_before_editor_import(
    tmp_path: Path, defines: str, expected: str
) -> None:
    project = tmp_path / "project with spaces"
    generate_project_settings(project, tmp_path / "artifacts", defines)
    lines = (
        (project / "ProjectSettings/ProjectSettings.asset").read_text(encoding="utf-8").splitlines()
    )
    document = cast("dict[str, object]", yaml.safe_load("\n".join(lines[3:])))
    player = cast("dict[str, object]", document["PlayerSettings"])
    assert set(player) == {
        "serializedVersion",
        "scriptingDefineSymbols",
        "activeInputHandler",
    }
    assert player["activeInputHandler"] == 0
    assert player["serializedVersion"] == 26
    assert player["scriptingDefineSymbols"] == {"Standalone": expected}


@pytest.mark.parametrize("defines", [None, " , ; "])
def test_project_without_requested_defines_keeps_default_settings_creation(
    tmp_path: Path, defines: str | None
) -> None:
    project = tmp_path / "project"
    generate_project_settings(project, tmp_path / "artifacts", defines)
    assert not (project / "ProjectSettings/ProjectSettings.asset").exists()


def test_existing_player_settings_are_preserved_byte_for_byte(tmp_path: Path) -> None:
    project = tmp_path / "project"
    settings = project / "ProjectSettings/ProjectSettings.asset"
    settings.parent.mkdir(parents=True)
    retained = b"owned settings and symbols\r\n"
    settings.write_bytes(retained)
    generate_project_settings(project, tmp_path / "artifacts", "SINGLE_THREADED")
    assert settings.read_bytes() == retained


@pytest.mark.parametrize("version", ["2021.3.45f1", "2022.3.45f1"])
def test_legacy_editors_keep_define_configuration_in_the_editor(
    tmp_path: Path, version: str
) -> None:
    project = tmp_path / "project"
    generate_project_settings(project, tmp_path / "artifacts", "SINGLE_THREADED", version)
    assert not (project / "ProjectSettings/ProjectSettings.asset").exists()
