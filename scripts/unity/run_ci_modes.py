"""Run each selected Unity mode in its own project under one activated job lease."""

from __future__ import annotations

import argparse
import base64
import contextlib
import hashlib
import json
import math
import os
import re
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from dataclasses import dataclass, replace
from enum import StrEnum
from pathlib import Path
from typing import TYPE_CHECKING, BinaryIO, cast

from credential_patterns import redact_credentials
from desktop_worker import create_worker_job
from editmode_shards import merge_results, partition_assemblies
from project_workspace import workspace

if TYPE_CHECKING:
    from collections.abc import Callable, Generator
    from types import FrameType

    from desktop_worker import ModeProcess, WorkerJob

ROOT = Path(__file__).resolve().parents[2]
MODES = ("editmode", "playmode", "standalone")
MAX_CONCURRENT_WORKERS = 4
WORKER_LOG_TAIL_BYTES = 8192
WORKER_PRIORITY = (
    "editmode",
    "editmode_isolated",
    "standalone",
    "playmode",
    "editmode_shard",
    "proto_only",
)
WORKER = """
$ErrorActionPreference = 'Stop'
try {
    $options = Get-Content -LiteralPath $env:UH_MODE_CONFIG -Raw | ConvertFrom-Json -AsHashtable
    & $env:UH_MODE_RUNNER @options
    exit 0
} catch {
    Write-Error $_ -ErrorAction Continue
    exit 1
}
"""
Parameters = dict[str, str | bool | list[str]]


@dataclass(frozen=True)
class Mode:
    name: str
    parameters: Parameters
    output_prefix: str = ""

    @property
    def key(self) -> str:
        return self.output_prefix + self.name

    @property
    def outcome_key(self) -> str:
        if self.name in ("editmode_isolated", "editmode_shard"):
            return self.output_prefix + "editmode"
        return self.key


@dataclass
class Worker:
    mode: Mode
    process: ModeProcess
    started: float
    ended: float | None = None
    forced: bool = False
    retained: Path | None = None


def read_selection(raw: str, profiles_raw: str) -> tuple[list[str], dict[str, str]]:
    """Validate complete mode profiles before creating projects or processes."""
    if len(raw) > 1024 or len(profiles_raw) > 65536:
        raise ValueError("Unity mode selection exceeds its size limit")
    selected: object = json.loads(raw)
    profiles: object = json.loads(profiles_raw)
    if not isinstance(selected, list):
        raise ValueError("Select a nonempty list of Unity modes")
    items = cast("list[object]", selected)
    if not items or any(not isinstance(mode, str) or mode not in MODES for mode in items):
        raise ValueError("Unknown or empty Unity mode selection")
    names = cast("list[str]", items)
    if len(set(names)) != len(names):
        raise ValueError("Duplicate Unity mode selection")
    if not isinstance(profiles, dict):
        raise ValueError("Unity assembly profiles must be an object")
    values = cast("dict[str, object]", profiles)
    if set(values) != set(MODES) or any(
        not isinstance(value, str) or not value.strip() for value in values.values()
    ):
        raise ValueError("Every Unity mode needs a nonempty assembly profile")
    return names, cast("dict[str, str]", values)


def build_modes(
    version: str,
    selected: list[str],
    profiles: dict[str, str],
    *,
    repository: Path,
    workspace: Path,
    artifacts: Path,
    session: Path,
    single_threaded: bool,
    editmode_shards: int = 1,
) -> list[Mode]:
    """Keep each existing mode's assemblies, defines and build settings."""
    if re.fullmatch(r"[1-9][0-9]{3}\.[0-9]{1,2}\.[0-9]{1,3}f[1-9][0-9]{0,2}", version) is None:
        raise ValueError("Invalid Unity version")
    jobs: list[Mode] = []
    suffix = "-single-threaded" if single_threaded else ""
    for name in MODES:
        if name not in selected:
            continue
        options: Parameters = {
            "UnityVersion": version,
            "TestMode": name,
            "AssemblyNames": profiles[name],
            "RepoRoot": str(repository),
            "ProjectRoot": str(workspace),
            "ProjectRootMinimumFreeGb": "0",
            "ArtifactsPath": str(artifacts / f"{version}-{name}{suffix}"),
            "LicenseSessionPath": str(session),
            "ReleaseCodeOptimization": True,
            "ReleasePlayerBuild": True,
            "Il2CppCompilerConfiguration": "Release",
        }
        if single_threaded:
            options["ProjectScope"] = "single-threaded"
            options["AdditionalScriptingDefines"] = [
                "SINGLE_THREADED",
                "WALLSTOP_CONCAVE_HULL_STATS",
            ]
        else:
            options["IncludeIntegrations"] = True
        if name == "editmode":
            options["ShareEditorProject"] = True
            options["IsolateCompilationFixtures"] = True
            options["EditorPhaseGroup"] = "Main"
        if name == "standalone":
            options["ManagedStrippingLevel"] = "High"
        jobs.append(Mode(name, options))
    if "standalone" in selected and not single_threaded:
        options = dict(jobs[-1].parameters)
        options.pop("IncludeIntegrations", None)
        options["AssemblyNames"] = "WallstopStudios.UnityHelpers.Tests.ProtoOnly"
        options["TestCategory"] = ""
        options["ProjectScope"] = "proto-only"
        options["AdditionalScriptingDefines"] = ["WALLSTOP_PROTO_ONLY"]
        options["ArtifactsPath"] = str(artifacts / f"{version}-standalone-proto-only")
        jobs.append(Mode("proto_only", options))
    if "editmode" in selected:
        options = dict(jobs[0].parameters)
        options["EditorPhaseGroup"] = "Isolated"
        options["ProjectScope"] = "single-threaded-isolated" if single_threaded else "isolated"
        options["ArtifactsPath"] = str(Path(str(options["ArtifactsPath"])) / "isolated")
        jobs.append(Mode("editmode_isolated", options))
        partitions = partition_assemblies(profiles["editmode"], editmode_shards)
        if len(partitions) == 2:
            primary = jobs[0]
            options = dict(primary.parameters)
            jobs[0] = Mode(primary.name, {**primary.parameters, "AssemblyNames": partitions[0]})
            options["AssemblyNames"] = partitions[1]
            options["ProjectScope"] = "single-threaded-shard-1" if single_threaded else "shard-1"
            options["ArtifactsPath"] = str(artifacts / f"{version}-e1{suffix}")
            jobs.append(Mode("editmode_shard", options))
    return jobs


def git(repository: Path, *arguments: str) -> str:
    executable = shutil.which("git")
    if executable is None:
        raise RuntimeError("Git is required for isolated Unity source worktrees")
    for attempt in range(4):
        result = subprocess.run(  # noqa: S603 - fixed Git operations and validated owned cache paths.
            [executable, "-C", str(repository), *arguments],
            capture_output=True,
            text=True,
            encoding="utf-8",
            check=False,
            timeout=120,
        )
        if result.returncode == 0:
            return result.stdout.strip()
        if attempt == 3 or "index.lock" not in result.stderr:
            raise RuntimeError(f"Unity source worktree operation failed: {result.stderr.strip()}")
        time.sleep(0.25 * (2**attempt))
    raise RuntimeError("Unity source worktree retry budget expired")


def linked_path(path: Path) -> bool:
    try:
        metadata = path.lstat()
    except FileNotFoundError:
        return False
    attributes = getattr(metadata, "st_file_attributes", 0)
    return path.is_symlink() or bool(attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT)


def isolate_sources(modes: list[Mode], repository: Path, cache: Path) -> list[Mode]:
    """Refresh only owned worktrees; fixtures may safely rewrite their own package files."""
    cache = cache.absolute()
    if cache.resolve().is_relative_to(repository.resolve()):
        raise ValueError("Unity source worktrees must be outside the input checkout")
    commit = git(repository, "rev-parse", "HEAD")
    common = Path(
        git(repository, "rev-parse", "--path-format=absolute", "--git-common-dir")
    ).resolve()
    isolated: list[Mode] = []
    cache.mkdir(parents=True, exist_ok=True)
    for mode in modes:
        if mode.name not in WORKER_PRIORITY:
            raise ValueError("Unknown Unity source worktree mode")
        destination = cache / mode.name
        marker = cache / f".{mode.name}.owner.json"
        identity = {
            "SchemaVersion": 1,
            "Repository": str(repository.resolve()),
            "Worktree": str(destination),
        }
        if linked_path(destination) or linked_path(cache) or linked_path(marker):
            raise ValueError("Unity source worktree paths must not be links")
        if marker.exists():
            if (
                marker.stat().st_size > 4096
                or json.loads(marker.read_text(encoding="utf-8")) != identity
            ):
                raise ValueError("Unity source worktree ownership differs; preserving it")
        elif destination.exists():
            raise ValueError("Unity source worktree has no ownership receipt; preserving it")
        else:
            marker.write_text(json.dumps(identity), encoding="utf-8")
        if not destination.exists():
            git(
                repository,
                "worktree",
                "add",
                "--force",
                "--detach",
                str(destination),
                commit,
            )
        destination_common = Path(
            git(destination, "rev-parse", "--path-format=absolute", "--git-common-dir")
        ).resolve()
        top = Path(git(destination, "rev-parse", "--show-toplevel")).resolve()
        if (
            destination_common != common
            or destination.resolve() == repository.resolve()
            or top != destination.resolve()
            or not (destination / ".git").is_file()
        ):
            raise ValueError("Unity source worktree is not an owned checkout of this repository")
        git(destination, "checkout", "--detach", "--force", commit)
        git(destination, "clean", "-ffdx")
        isolated.append(replace(mode, parameters={**mode.parameters, "RepoRoot": str(destination)}))
    return isolated


def launch(
    mode: Mode,
    directory: Path,
    shell: str,
    environment: dict[str, str],
    stream: BinaryIO,
    job: WorkerJob | None,
) -> Worker:
    config = directory / f"{mode.key}.json"
    config.write_text(json.dumps(mode.parameters), encoding="utf-8")
    child_environment = dict(environment, UH_MODE_CONFIG=str(config))
    if sys.platform == "linux":
        # Each concurrent PowerShell needs its own startup JIT profile (PowerShell#26528).
        if not child_environment.get("UV_CACHE_DIR"):
            cache_home = child_environment.get("XDG_CACHE_HOME") or str(Path.home() / ".cache")
            child_environment["UV_CACHE_DIR"] = str(Path(cache_home) / "uv")
        child_environment["XDG_CACHE_HOME"] = tempfile.mkdtemp(
            prefix=f"{mode.key}-startup-cache-", dir=directory
        )
    if mode.name != "standalone":
        child_environment.pop("UH_NATIVE_ALLOCATOR_DIAGNOSTICS", None)
    encoded = base64.b64encode(WORKER.encode("utf-16-le")).decode("ascii")
    started = time.monotonic()
    if job is not None:
        return Worker(mode, job.launch(shell, encoded, child_environment, stream), started)
    command = [
        shell,
        "-NoProfile",
        "-NonInteractive",
        "-OutputFormat",
        "Text",
        "-EncodedCommand",
        encoded,
    ]
    process = subprocess.Popen(  # noqa: S603 - fixed PowerShell program and typed options.
        command,
        env=child_environment,
        stdout=stream,
        stderr=subprocess.STDOUT,
        start_new_session=True,
    )
    return Worker(mode, process, started)


def stop(worker: Worker) -> None:
    """Reap a timed-out worker's process tree before central cleanup can run."""
    if worker.process.poll() is not None:
        return
    worker.forced = True
    if sys.platform == "win32":
        taskkill = Path(os.environ["SYSTEMROOT"]) / "System32/taskkill.exe"
        result = subprocess.run(  # noqa: S603 - OS tool and the PID of our still-owned child.
            [str(taskkill), "/PID", str(worker.process.pid), "/T", "/F"],
            capture_output=True,
            check=False,
            timeout=30,
        )
        if result.returncode and worker.process.poll() is None:
            raise RuntimeError("Could not stop a Unity mode worker tree")
    else:
        with contextlib.suppress(ProcessLookupError):
            os.killpg(worker.process.pid, signal.SIGKILL)
    worker.process.wait(timeout=30)


def publish_isolated_evidence(worker: Worker) -> None:
    """Move isolated evidence beside the main results so the verifier reads its real verdict.

    A failed worker keeps its failed outcome; whatever it saved is still published so the
    verifier reports the tests it ran instead of a missing file.
    """
    folder = Path(str(worker.mode.parameters["ArtifactsPath"]))
    names = ["compilation", "migration"]
    if int(str(worker.mode.parameters["UnityVersion"]).split(".")[0]) >= 6000:
        names.append("idle-editor")
    succeeded = worker.process.returncode == 0 and not worker.forced
    for name in names:
        source = folder / name
        destination = folder.parent / name
        if destination.exists() or not source.is_dir():
            if succeeded:
                raise RuntimeError("Isolated EditMode evidence is missing or conflicts")
            continue
        if succeeded:
            shutil.move(str(source), destination)
            continue
        try:
            shutil.move(str(source), destination)
        except OSError as error:
            print(f"::warning::Could not publish failed {worker.mode.key} {name} evidence: {error}")


EMAIL_ADDRESS = re.compile(r"(?<![\w.%+-])[\w.%+-]+@(?:[^\W_]|[.-])+\.[a-z]{2,}", re.IGNORECASE)
# A key whose BEGIN marker lies before the read window leaves a bare body behind: full base64
# lines, then a short last line and the END marker. Neither carries the marker the shared
# pem-private-key pattern needs. Body lines are 64 characters (RFC 7468), at most 76 from lax
# encoders, so longer runs of letters stay readable.
ORPHAN_KEY_BODY = re.compile(
    r"(?:^[ \t]*[A-Za-z0-9+/]{1,76}={0,2}\r?\n)+[ \t]*-----END (?:[A-Z ]+ )?PRIVATE KEY-----",
    re.MULTILINE | re.ASCII,
)
# A run of full body lines takes the short line after it too, which ends the key or the cut log.
KEY_BODY_RUN = re.compile(
    r"(?:^[ \t]*[A-Za-z0-9+/]{40,76}={0,2}\r?(?:\n|\Z))+"
    r"(?:[ \t]*[A-Za-z0-9+/]{1,76}={0,2}\r?(?=\n|\Z))?",
    re.MULTILINE | re.ASCII,
)


def drop_partial_head(payload: bytes) -> bytes:
    """Drop the partial first line, or the partial first token when no line break remains."""
    boundary = payload.find(b"\n")
    if boundary < 0:
        boundary = next((i for i, byte in enumerate(payload) if byte in b" \t\r"), -1)
    return payload[boundary + 1 :] if boundary >= 0 else payload


def read_log_tail(path: Path, limit: int = WORKER_LOG_TAIL_BYTES) -> str:
    """Return at most ``limit`` redacted trailing bytes; a worker log can exceed a gigabyte.

    Redaction runs over twice the window before the cut, so a secret whose pattern prefix falls
    just outside the printed window is still recognised.
    """
    with path.open("rb") as stream:
        size = stream.seek(0, os.SEEK_END)
        stream.seek(max(0, size - 2 * limit))
        payload = stream.read(2 * limit)
    if size > len(payload):
        payload = drop_partial_head(payload)
    text = redact_credentials(payload.decode("utf-8", errors="replace"))[0]
    # Logs only, like ConvertTo-UnitySafeLogText; artifacts must keep their recorded hashes.
    # Complete blocks are already redacted, so any END marker left closes an orphaned body.
    text = ORPHAN_KEY_BODY.sub("<redacted:pem-private-key>", text)
    text = KEY_BODY_RUN.sub("<redacted:pem-private-key>\n", text)
    redacted = EMAIL_ADDRESS.sub("<redacted:email-address>", text).encode("utf-8")
    if len(redacted) > limit:
        redacted = drop_partial_head(redacted[-limit:])
    return redacted.decode("utf-8", errors="ignore")


# Unity's own message when the licensing client withdraws the editor's entitlement (#1458).
LICENSE_REVOKED = "License revoked:"
# Healthy editors print this once the Unity Data Store is initialised, and several editors
# initialising it at once raced and crashed one (#1452, #1144), so launches serialise on it.
UDS_READY = "Initialising UDS system complete:"
WORKER_STARTUP_BUDGET_SECONDS = 300.0
WORKER_STARTUP_POLL_SECONDS = 0.25


class WorkerStartup(StrEnum):
    """How a worker's UDS startup wait ended."""

    READY = "ready"
    EXITED = "exited"
    TIMED_OUT = "timed-out"


def log_contains(path: Path, marker: str, chunk_bytes: int = 1 << 20) -> bool:
    """Report whether ``marker`` occurs anywhere in the log, reading bounded chunks.

    The printed tail is only the last few KiB, and a revocation is usually followed by much more
    output, so the cause must be found in the whole log, not in the tail.
    """
    needle = marker.encode("utf-8")
    carry = b""
    with path.open("rb") as stream:
        while chunk := stream.read(chunk_bytes):
            window = carry + chunk
            if needle in window:
                return True
            carry = window[-(len(needle) - 1) :]
    return False


def await_worker_startup(
    worker: Worker,
    log_path: Path,
    *,
    stream: BinaryIO | None = None,
    budget_seconds: float = WORKER_STARTUP_BUDGET_SECONDS,
    deadline: float | None = None,
    poll_seconds: float = WORKER_STARTUP_POLL_SECONDS,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
    on_poll: Callable[[], None] | None = None,
) -> WorkerStartup:
    """Wait for one worker to finish starting Unity, so the next launch cannot race its UDS init.

    Returns ``READY`` when the log shows UDS_READY, ``EXITED`` when the worker process ends
    first, and ``TIMED_OUT`` when the startup budget expires with the worker still running;
    the caller fails open on that last result. An unreadable log (for example Windows sharing
    while the child writes) counts as not ready and is retried until a deadline above binds.
    ``on_poll``, when given, runs at the top of every iteration, before the readiness and
    deadline checks, so the caller can record other workers' exits while this wait blocks
    the wait() loop; the caller guards recording on ``ended`` so each exit is noted once.
    When the caller's overall ``deadline`` expires first, this raises TimeoutError like wait().
    """
    if poll_seconds <= 0:
        raise ValueError("Startup poll interval must be positive")
    budget_deadline = clock() + budget_seconds
    while True:
        if on_poll is not None:
            on_poll()
        if stream is not None:
            with contextlib.suppress(OSError):
                stream.flush()
        try:
            ready = log_contains(log_path, UDS_READY)
        except OSError:
            ready = False
        if ready:
            return WorkerStartup.READY
        if worker.process.poll() is not None:
            return WorkerStartup.EXITED
        now = clock()
        if deadline is not None and now >= deadline:
            raise TimeoutError("Unity mode deadline expired")
        if now >= budget_deadline:
            return WorkerStartup.TIMED_OUT
        wait_for = min(poll_seconds, budget_deadline - now)
        if deadline is not None:
            wait_for = min(wait_for, deadline - now)
        sleep(max(0.0, wait_for))


# A corrupted persistent Library/DataStore aborts the editor during UDS initialisation,
# before any test runs (#1452, #1144); every warm reuse of that project then dies the same way.
UDS_FAILURE_SIGNATURES = ("MDB_CORRUPTED", "Failed to initialise UDS client")
# The wrapper's generation-fingerprint inputs, mirroring Get-UnityTestFrameworkProjectFingerprint.
FRAMEWORK_FINGERPRINT_FILES = (
    ".github/unity-test-framework.json",
    "scripts/unity/test-framework-evidence.cs.txt",
    "scripts/unity/test-framework-evidence.asmdef.txt",
)


def uds_failure_signature(log_path: Path) -> str | None:
    """Name a log's UDS startup-corruption signature, unless the healthy UDS marker also appears.

    A worker that reached UDS_READY started its editor successfully, so a later failure is a
    test failure rather than this startup corruption and must never be repaired by relaunching.
    An unreadable log cannot prove the signature, so it yields no repair.
    """
    try:
        signature = next(
            (marker for marker in UDS_FAILURE_SIGNATURES if log_contains(log_path, marker)),
            None,
        )
        if signature is None or log_contains(log_path, UDS_READY):
            return None
    except OSError:
        return None
    return signature


def logged_project_paths(log_path: Path) -> list[Path]:
    """Return the distinct ProjectPath values the wrapper printed to this worker's own log.

    The wrapper prints its resolved project path once, before it launches the editor, so a
    UDS startup crash (which happens inside that editor launch) always follows the line.
    """
    paths: list[Path] = []
    try:
        with log_path.open("rb") as stream:
            for raw_line in stream:
                line = raw_line.strip()
                if not line.startswith(b"ProjectPath:"):
                    continue
                value = line.removeprefix(b"ProjectPath:").decode("utf-8", errors="replace").strip()
                if value:
                    candidate = Path(value)
                    if candidate not in paths:
                        paths.append(candidate)
    except OSError:
        return []
    return paths


def framework_text_hash(path: Path) -> str:
    """Hash one fingerprint input the way Get-UnityFrameworkTextHash does (CRLF-normalised text)."""
    text = path.read_text(encoding="utf-8-sig")
    normalized = text.replace("\r\n", "\n").rstrip("\r\n")
    return hashlib.sha256(normalized.encode("utf-8")).hexdigest()


def project_generation_fingerprint(repository: Path) -> str | None:
    """Replicate the wrapper's generation fingerprint, or None when its inputs are unavailable."""
    hashes: list[str] = []
    try:
        for relative in FRAMEWORK_FINGERPRINT_FILES:
            evidence = repository / relative
            if not evidence.is_file():
                return None
            hashes.append(framework_text_hash(evidence))
    except (OSError, UnicodeDecodeError):
        return None
    hashes.append("player-input-manager-v1")
    return hashlib.sha256("\n".join(hashes).encode("utf-8")).hexdigest()[:16]


def computed_project_path(mode: Mode) -> Path | None:
    """Resolve a mode's project through project_workspace, as the wrapper's workspace policy does.

    The persistent root is the mode's ProjectRoot parameter and the leaf scope is its
    ProjectScope/TestMode/ShareEditorProject parameters; the generation fingerprint is
    recomputed from the mode's RepoRoot exactly as the wrapper computes it. Without the
    fingerprint evidence files under RepoRoot the wrapper itself would fail before launching
    an editor, so no path is guessed here.
    """
    parameters = mode.parameters
    version = parameters.get("UnityVersion")
    test_mode = parameters.get("TestMode")
    repository = parameters.get("RepoRoot")
    if not isinstance(version, str) or not version.strip():
        return None
    if not isinstance(test_mode, str) or not test_mode.strip():
        return None
    if not isinstance(repository, str) or not repository.strip():
        return None
    persistent = parameters.get("ProjectRoot")
    if persistent is not None and not isinstance(persistent, str):
        return None
    scope = parameters.get("ProjectScope")
    if scope is not None and not isinstance(scope, str):
        return None
    share = parameters.get("ShareEditorProject")
    share_editor = share is True or (isinstance(share, str) and share.strip().lower() == "true")
    fingerprint = project_generation_fingerprint(Path(repository))
    if fingerprint is None:
        return None
    try:
        resolved = workspace(
            repository,
            version,
            test_mode,
            scope or "",
            share_editor=share_editor,
            persistent=persistent or "",
            fingerprint=fingerprint,
        )
    except ValueError:
        return None
    project = resolved["ProjectPath"]
    return Path(project) if isinstance(project, str) and project.strip() else None


def corrupted_datastore_path(mode: Mode, log_path: Path) -> Path | None:
    """Return the single DataStore directory a UDS repair may delete for this mode, or None.

    Resolution precedence follows the wrapper's own authorities: an explicit ProjectPath
    parameter wins; otherwise the ProjectPath the wrapper printed to the worker log is the
    project that actually ran; otherwise the workspace policy recomputes it from the mode
    parameters. More than one distinct logged path is ambiguous and yields no candidate, as
    does a candidate whose Library/DataStore is missing or linked, so a wrong guess can never
    delete another project's store (or anything outside this project's Library).
    """
    explicit = mode.parameters.get("ProjectPath")
    if isinstance(explicit, str) and explicit.strip():
        candidates = [Path(explicit.strip())]
    else:
        logged = logged_project_paths(log_path)
        if len(logged) > 1:
            return None
        if logged:
            candidates = logged
        else:
            computed = computed_project_path(mode)
            candidates = [] if computed is None else [computed]
    for project in candidates:
        if not project.name:
            continue
        datastore = project / "Library" / "DataStore"
        try:
            if (
                linked_path(project)
                or linked_path(project / "Library")
                or linked_path(datastore)
                or not datastore.is_dir()
            ):
                continue
        except OSError:
            continue
        return datastore
    return None


def describe_exit(code: int | None) -> str:
    if code is not None and (code < 0 or code >= 0x80000000):
        return f"exited {code} (0x{code & 0xFFFFFFFF:08X})"
    return f"exited {code}"


UNEXPECTED_EXIT = "an exit code the worker script does not produce"
POSIX_SIGNALS = {
    1: "SIGHUP",
    2: "SIGINT",
    6: "SIGABRT",
    9: "SIGKILL",
    11: "SIGSEGV",
    15: "SIGTERM",
}
# The worker script exits only 0 or 1, so any other Windows status names what ended it.
WINDOWS_EXIT_CAUSES = {
    0xFFFFFFFF: (
        "the code TerminateProcess records for .NET Process.Kill and Stop-Process; "
        "the worker script itself exits only 0 or 1"
    ),
    0xC0000005: "PowerShell crashed with an access violation",
    0xC00000FD: "PowerShell crashed with a stack overflow",
    0xC0000409: "PowerShell failed fast (stack buffer overrun or fail-fast request)",
    0xC0000142: "the process failed to initialize (DLL initialization failed)",
    0xE0434352: "PowerShell crashed with an unhandled .NET exception",
}


def exit_cause(code: int | None, platform: str = sys.platform) -> str | None:
    """Name what a worker exit code means when the worker script cannot produce it."""
    if code is None or code in (0, 1):
        return None
    if platform == "win32":
        return WINDOWS_EXIT_CAUSES.get(code & 0xFFFFFFFF, UNEXPECTED_EXIT)
    if code < 0:
        # Named from a fixed table: the host's signal module lacks POSIX names on Windows.
        name = POSIX_SIGNALS.get(-code, f"signal {-code}")
        return f"another process or the system killed it with {name}"
    return UNEXPECTED_EXIT


EXIT_EVIDENCE_SECONDS = 20
EVENT_LOG_QUERY = (
    "*[System[Provider[@Name='.NET Runtime' or @Name='Application Error' or "
    "@Name='Windows Error Reporting' or @Name='Application Hang'] and "
    "TimeCreated[timediff(@SystemTime) <= 1800000]]]"
)
# Command lines are left out: Unity activation passes -username and -password on them.
PROCESS_SNAPSHOT = (
    "Get-CimInstance Win32_Process -OperationTimeoutSec 15 | "
    "Select-Object ProcessId, ParentProcessId, Name, CreationDate, ExecutablePath | "
    "ConvertTo-Json -Depth 2 -EscapeHandling EscapeNonAscii"
)


def exit_evidence_commands(shell: str) -> dict[str, list[str]]:
    """Commands whose output separates a crash from a kill on the Windows host."""
    system = Path(os.environ.get("SYSTEMROOT", r"C:\Windows")) / "System32"
    return {
        "worker-exit-processes.json": [
            shell,
            "-NoProfile",
            "-NonInteractive",
            "-Command",
            PROCESS_SNAPSHOT,
        ],
        "worker-exit-events.txt": [
            str(system / "wevtutil.exe"),
            "qe",
            "Application",
            "/rd:true",
            "/c:100",
            "/f:text",
            f"/q:{EVENT_LOG_QUERY}",
        ],
    }


def run_evidence_command(command: list[str]) -> tuple[str, str]:
    """Return a command's stdout and, separately, its stderr and any failing exit code."""
    result = subprocess.run(  # noqa: S603 - fixed OS tools and the controller's own shell.
        command,
        capture_output=True,
        check=False,
        timeout=EXIT_EVIDENCE_SECONDS,
    )
    errors = result.stderr.decode("utf-8", "backslashreplace")
    if result.returncode:
        errors += f"[command exited {result.returncode}]\n"
    return result.stdout.decode("utf-8", "backslashreplace"), errors


def capture_exit_evidence(
    worker: Worker,
    commands: dict[str, list[str]],
    runner: Callable[[list[str]], tuple[str, str]] = run_evidence_command,
) -> None:
    """Save host state at the moment a worker died; a failed capture is recorded, not raised."""
    folder = Path(str(worker.mode.parameters["ArtifactsPath"]))
    for name, command in commands.items():
        try:
            output, errors = runner(command)
        except (OSError, subprocess.SubprocessError) as error:
            output, errors = "", f"[capture failed: {type(error).__name__}: {error}]\n"
        files = {name: output}
        if errors:
            files[name + ".stderr.txt"] = errors
        for file_name, text in files.items():
            try:
                folder.mkdir(parents=True, exist_ok=True)
                (folder / file_name).write_text(redact_credentials(text)[0], encoding="utf-8")
            except OSError as error:
                print(f"Could not save {file_name} for {worker.mode.key}: {error}", flush=True)


class ExitEvidence:
    """Capture host evidence once per run on its own thread, so wait() keeps polling and
    refilling while the capture runs and the capture cannot spend the workers' deadline."""

    def __init__(
        self,
        commands: dict[str, list[str]],
        runner: Callable[[list[str]], tuple[str, str]] = run_evidence_command,
    ) -> None:
        self._commands = commands
        self._runner = runner
        self._thread: threading.Thread | None = None

    def __call__(self, worker: Worker) -> None:
        if self._thread is not None:
            return
        thread = threading.Thread(
            target=self._capture, args=(worker,), name="uh-exit-evidence", daemon=True
        )
        # Kept only once started, so a failed start leaves join() a no-op.
        thread.start()
        self._thread = thread

    def _capture(self, worker: Worker) -> None:
        try:
            capture_exit_evidence(worker, self._commands, self._runner)
        except Exception as error:
            with contextlib.suppress(OSError, ValueError):
                print(
                    f"Host evidence for {worker.mode.key} failed: {type(error).__name__}",
                    flush=True,
                )

    def join(self) -> None:
        """Wait, bounded by the commands' own timeouts, before evidence folders move."""
        if self._thread is not None:
            self._thread.join(len(self._commands) * EXIT_EVIDENCE_SECONDS + 10)


def note_worker_exit(worker: Worker, capture: Callable[[Worker], None] | None = None) -> None:
    """Report a failed worker when it dies, not when the last mode finishes."""
    code = worker.process.returncode
    if code == 0:
        return
    seconds = cast("float", worker.ended) - worker.started
    when = time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())
    cause = exit_cause(code)
    detail = f": {cause}" if cause else ""
    print(
        f"Unity mode worker {worker.mode.key} {describe_exit(code)} at {when}, "
        f"{seconds:.0f} s after it started{detail}.",
        flush=True,
    )
    # Exit 1 is the worker script's own failure path; other codes need host evidence.
    if capture is not None and code != 1:
        # A diagnostic must never fail the outcomes it is explaining.
        try:
            capture(worker)
        except Exception as error:
            with contextlib.suppress(OSError, ValueError):
                print(
                    f"Host evidence for {worker.mode.key} failed: {type(error).__name__}",
                    flush=True,
                )


def report_failed_workers(workers: list[Worker]) -> None:
    """Name each failed worker; a reporting fault must never hide the outcomes that follow."""
    try:
        write_failed_worker_reports(workers)
    except Exception as error:
        with contextlib.suppress(OSError, ValueError):
            print(
                f"Could not report failed Unity mode workers: {type(error).__name__}",
                flush=True,
            )


def write_failed_worker_reports(workers: list[Worker]) -> None:
    encoding = sys.stdout.encoding or "utf-8"
    for worker in workers:
        code = worker.process.returncode
        if code == 0 and not worker.forced:
            continue
        status = "was stopped by the controller" if worker.forced else describe_exit(code)
        cause = None if worker.forced else exit_cause(code)
        if cause:
            status += f" ({cause})"
        folder = worker.retained or Path(str(worker.mode.parameters["ArtifactsPath"]))
        log = folder / "mode-controller.log"
        print(
            f"::error::Unity mode worker {worker.mode.key} {status}, so the "
            f"{worker.mode.outcome_key} outcome failed whatever results it saved. "
            f"Worker log: {log}",
            flush=True,
        )
        try:
            tail = read_log_tail(log)
        except OSError as error:
            print(f"The {worker.mode.key} worker log is unavailable: {error}", flush=True)
            continue
        # A failed cause scan must not cost the tail that was already read.
        try:
            revoked = log_contains(log, LICENSE_REVOKED)
        except OSError as error:
            print(
                f"Could not scan the {worker.mode.key} worker log for its cause: {error}",
                flush=True,
            )
            revoked = False
        if revoked:
            print(
                f"::error::Unity revoked the license of the {worker.mode.key} worker, "
                "so its failure is the license, not the tests (#1458).",
                flush=True,
            )
        token = f"uh-stop-commands-{uuid.uuid4().hex}"
        print(f"::group::Last {WORKER_LOG_TAIL_BYTES} bytes of the {worker.mode.key} worker log")
        print(f"::stop-commands::{token}")
        print(tail.encode(encoding, "backslashreplace").decode(encoding))
        print(f"::{token}::")
        print("::endgroup::", flush=True)


def wait(
    workers: list[Worker],
    deadline: float,
    refill: Callable[[], bool] | None = None,
    on_exit: Callable[[Worker], None] | None = None,
) -> None:
    """Poll until every worker has ended and `refill` reports no pending mode."""
    last_report = 0.0

    def record_exits() -> None:
        for worker in workers:
            if worker.ended is None and worker.process.poll() is not None:
                worker.ended = time.monotonic()
                if on_exit is not None:
                    on_exit(worker)

    while True:
        record_exits()
        pending = refill is not None and refill()
        record_exits()
        running = [worker.mode.key for worker in workers if worker.ended is None]
        # A worker refill launched can exit before this check; its slot opens next pass.
        if not running and not pending:
            return
        now = time.monotonic()
        if deadline <= now:
            raise TimeoutError("Unity mode deadline expired")
        if now - last_report >= 15:
            print(f"Unity modes running: {', '.join(running)}", flush=True)
            last_report = now
        time.sleep(min(0.1, max(0.0, deadline - now)))


def run(
    modes: list[Mode],
    preparation: Mode,
    *,
    private: Path,
    shell: str,
    environment: dict[str, str],
    timeout: float,
    receipt: Path,
    output: Path | None,
    started_at: float | None = None,
    max_workers: int = MAX_CONCURRENT_WORKERS,
    independent_outcomes: bool = False,
) -> bool:
    """Activate once, run independent projects and retain every outcome.

    Combined workflow callers gate each variant on its own published outcomes.
    Infrastructure failures still fail the controller even in that mode.
    """
    if not modes or not math.isfinite(timeout) or timeout <= 0:
        raise ValueError("Select at least one mode and a positive timeout")
    if max_workers not in range(1, 6):
        raise ValueError("Select between one and five concurrent Unity workers")
    if len({mode.key for mode in modes}) != len(modes):
        raise ValueError("Unity workers require distinct controller keys")
    started = time.monotonic() if started_at is None else started_at
    workers: list[Worker] = []
    preparation_worker: Worker | None = None
    initializers: list[Worker] = []
    worker_logs: dict[str, BinaryIO] = {}
    completed = False
    cleanup_failed = False
    windows_job = None
    evidence: ExitEvidence | None = None
    try:
        # Editors can connect to a licensing client started by a different
        # mode. Keep the shared process tree until all modes have finished.
        windows_job = create_worker_job()
        with contextlib.ExitStack() as streams:
            preparation_log = streams.enter_context((private / "activation.log").open("wb"))
            preparation_worker = launch(
                preparation, private, shell, environment, preparation_log, windows_job
            )
            wait([preparation_worker], started + min(timeout, 600))
            if preparation_worker.process.returncode != 0:
                raise RuntimeError(
                    "Unity license preparation failed; inspect the private activation log"
                )
            session_path = Path(str(preparation.parameters["LicenseSessionPath"]))
            session = cast(
                "dict[str, object]",
                json.loads(session_path.read_text(encoding="utf-8")),
            )
            if session.get("State") != "activated" or session.get("OwnerProcessId") != os.getpid():
                raise RuntimeError("Unity license preparation did not publish its owned session")
            for mode in modes:
                initialization = Mode(
                    "initialize-" + mode.key, {**mode.parameters, "GenerateOnly": True}
                )
                initialization_log = streams.enter_context(
                    (private / f"{initialization.name}.log").open("wb")
                )
                initializer = launch(
                    initialization,
                    private,
                    shell,
                    environment,
                    initialization_log,
                    windows_job,
                )
                initializers.append(initializer)
                wait([initializer], started + timeout)
                if initializer.process.returncode != 0:
                    initialization_log.flush()
                    folder = Path(str(mode.parameters["ArtifactsPath"]))
                    folder.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(
                        private / f"{initialization.name}.log",
                        folder / "project-initialization.log",
                    )
                    raise RuntimeError(f"Unity project initialization failed for {mode.key}")
            if windows_job is not None:
                evidence = ExitEvidence(exit_evidence_commands(shell))

            def stamp_worker_exits() -> None:
                """Stamp and note every exited worker not yet recorded.

                Called from the startup barrier while wait()'s loop is blocked in refill.
                The ended-is-None check-and-set is the same guard wait()'s record_exits
                uses, on this one thread, so each exit is stamped and noted exactly once
                across both paths.
                """
                for worker in workers:
                    if worker.ended is None and worker.process.poll() is not None:
                        worker.ended = time.monotonic()
                        note_worker_exit(worker, evidence)

            pending = sorted(modes, key=lambda mode: WORKER_PRIORITY.index(mode.name))
            # Each mode key enters this set the first time an ended worker is judged for a
            # UDS repair, whatever the verdict, so its log is scanned and its store considered
            # exactly once and a replacement's failure can never queue a second repair.
            uds_repair_decided: set[str] = set()
            # Identities of crashed attempts a repair relaunch replaced; they leave the
            # workers list before evidence publishing and receipt generation, so only the
            # replacement worker counts for outcomes. Their logs survive as attempt-1 files.
            repaired_workers: set[int] = set()

            def queue_uds_datastore_repairs() -> bool:
                """Preserve and queue one repair relaunch per UDS-corrupted startup failure.

                A worker qualifies only when it exited nonzero, its log carries a UDS
                corruption signature without the UDS_READY marker, and it produced no
                results.xml in its artifacts folder (the wrapper's authoritative results
                file, so a failure after tests ran is never mistaken for startup
                corruption). The failed log is preserved before the resolved project's
                Library/DataStore is deleted; a preservation or deletion failure leaves the
                original failure standing with no relaunch into a still-corrupt store.
                Qualifying modes re-enter the front of pending, so the next slot refill
                launches them through the same slot accounting and startup barrier as any
                other launch, under the same overall deadline. Exits are already stamped
                exactly once by wait()'s record_exits (or the barrier's stamp_worker_exits)
                before this scan can see an ended worker.
                """
                if started + timeout <= time.monotonic():
                    return False
                repaired_modes: list[Mode] = []
                for worker in workers:
                    key = worker.mode.key
                    if key in uds_repair_decided or worker.ended is None:
                        continue
                    code = worker.process.returncode
                    if code == 0 or code is None or worker.forced:
                        uds_repair_decided.add(key)
                        continue
                    uds_repair_decided.add(key)
                    artifacts = worker.mode.parameters.get("ArtifactsPath")
                    if not isinstance(artifacts, str) or not artifacts.strip():
                        print(
                            f"::warning::Unity mode worker {key} failed, but it has no "
                            "artifacts folder to judge a UDS repair from; not relaunching it.",
                            flush=True,
                        )
                        continue
                    folder = Path(artifacts)
                    log_path = folder / "mode-controller.log"
                    stream = worker_logs.get(key)
                    if stream is not None:
                        # The process has exited, so close our end before reading the log
                        # back: scanning, copying and any relaunch truncation then cannot
                        # contend with a still-open writer handle. Re-closing is harmless.
                        with contextlib.suppress(OSError):
                            stream.flush()
                            stream.close()
                    signature = uds_failure_signature(log_path)
                    if signature is None:
                        continue
                    try:
                        has_results = (folder / "results.xml").is_file()
                    except OSError:
                        has_results = True
                    if has_results:
                        continue
                    datastore = corrupted_datastore_path(worker.mode, log_path)
                    if datastore is None:
                        print(
                            f"::warning::Unity mode worker {key} failed at UDS startup "
                            f"({signature}), but its project DataStore could not be determined "
                            f"safely; not relaunching {key}.",
                            flush=True,
                        )
                        continue
                    preserved_log = folder / "mode-controller-attempt-1.log"
                    try:
                        if preserved_log.exists():
                            raise FileExistsError(f"preserved log already exists: {preserved_log}")
                        shutil.copyfile(log_path, preserved_log)
                    except OSError as error:
                        print(
                            f"::warning::Unity mode worker {key} failed at UDS startup "
                            f"({signature}), but its log could not be preserved at "
                            f"{preserved_log}: {error}; not relaunching {key}.",
                            flush=True,
                        )
                        continue
                    try:
                        shutil.rmtree(datastore)
                    except OSError as error:
                        print(
                            f"::warning::Unity mode worker {key} failed at UDS startup "
                            f"({signature}), but its corrupted DataStore {datastore} could not "
                            f"be deleted: {error}; not relaunching {key}, so the original "
                            "failure stands.",
                            flush=True,
                        )
                        continue
                    if datastore.exists():
                        print(
                            f"::warning::Unity mode worker {key} failed at UDS startup "
                            f"({signature}), but its corrupted DataStore {datastore} still "
                            f"exists after deletion; not relaunching {key}, so the original "
                            "failure stands.",
                            flush=True,
                        )
                        continue
                    print(
                        f"::warning::Unity mode worker {key} failed at UDS startup ({signature}); "
                        f"deleted corrupted DataStore {datastore}; performing the single "
                        f"repair relaunch of {key}.",
                        flush=True,
                    )
                    repaired_workers.add(id(worker))
                    repaired_modes.append(worker.mode)
                pending[:0] = repaired_modes
                return bool(repaired_modes)

            def fill_available_slots() -> bool:
                """Launch into free slots; report whether any mode still waits for one."""
                queue_uds_datastore_repairs()
                while pending:
                    # Count exits wait() has recorded, so a slot frees only after the
                    # finished worker's end time is stamped and the receipt never overlaps.
                    active = sum(worker.ended is None for worker in workers)
                    if active >= max_workers:
                        return True
                    if started + timeout <= time.monotonic():
                        raise TimeoutError("Unity mode deadline expired before worker launch")
                    mode = pending.pop(0)
                    folder = Path(str(mode.parameters["ArtifactsPath"]))
                    folder.mkdir(parents=True, exist_ok=True)
                    stream = streams.enter_context((folder / "mode-controller.log").open("wb"))
                    worker_logs[mode.key] = stream
                    launched = launch(mode, private, shell, environment, stream, windows_job)
                    workers.append(launched)
                    # Serialise only startup; test execution stays parallel (#1452, #1144). Barrier every
                    # launch another can follow, slot-filling included, or a refill launches unchecked beside it.
                    if pending and max_workers > 1:
                        startup = await_worker_startup(
                            launched,
                            folder / "mode-controller.log",
                            stream=stream,
                            budget_seconds=WORKER_STARTUP_BUDGET_SECONDS,
                            deadline=started + timeout,
                            poll_seconds=WORKER_STARTUP_POLL_SECONDS,
                            on_poll=stamp_worker_exits,
                        )
                        if startup is WorkerStartup.TIMED_OUT:
                            print(
                                "::warning::Unity mode worker "
                                f"{launched.mode.key} did not report UDS startup within "
                                f"{WORKER_STARTUP_BUDGET_SECONDS:.0f} s; "
                                "launching the next worker anyway.",
                                flush=True,
                            )
                return False

            wait(
                workers,
                started + timeout,
                fill_available_slots,
                lambda worker: note_worker_exit(worker, evidence),
            )
            # A worker can exit after the last refill scan but before wait() returns, too
            # late for fill_available_slots to queue its repair; sweep once more here, and
            # repeat while a sweep queues a relaunch (bounded by the once-per-mode decision
            # set). This still precedes the job close, evidence join and all publishing, so
            # replacements are the workers those steps see.
            while queue_uds_datastore_repairs():
                wait(
                    workers,
                    started + timeout,
                    fill_available_slots,
                    lambda worker: note_worker_exit(worker, evidence),
                )
            if repaired_workers:
                workers[:] = [worker for worker in workers if id(worker) not in repaired_workers]
            if evidence is not None:
                evidence.join()
            if windows_job is not None:
                job, windows_job = windows_job, None
                try:
                    job.close()
                except OSError:
                    cleanup_failed = True
                    raise
            for worker in workers:
                if worker.mode.name == "editmode_isolated":
                    publish_isolated_evidence(worker)
            primary_editmode = {
                worker.mode.output_prefix: worker
                for worker in workers
                if worker.mode.name == "editmode"
            }
            for shard in workers:
                if shard.mode.name != "editmode_shard":
                    continue
                primary = primary_editmode[shard.mode.output_prefix]
                folder = Path(str(primary.mode.parameters["ArtifactsPath"]))
                secondary_folder = Path(str(shard.mode.parameters["ArtifactsPath"]))
                retained_folder = folder / "shards/1"
                if (
                    retained_folder.exists()
                    or linked_path(retained_folder)
                    or linked_path(retained_folder.parent)
                    or linked_path(secondary_folder)
                    or not secondary_folder.is_dir()
                ):
                    raise RuntimeError("EditMode shard evidence is missing or conflicts")
                retained_folder.parent.mkdir(parents=True, exist_ok=True)
                worker_logs[shard.mode.key].close()
                shutil.move(str(secondary_folder), retained_folder)
                shard.retained = retained_folder
                if all(
                    worker.process.returncode == 0 and not worker.forced
                    for worker in (primary, shard)
                ):
                    retained = folder / "shards/main-results.xml"
                    retained.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(folder / "results.xml", retained)
                    secondary = retained_folder / "results.xml"
                    selected_assemblies = {
                        name
                        for worker in (primary, shard)
                        for name in str(worker.mode.parameters["AssemblyNames"]).split(";")
                    }
                    merge_results(
                        [retained, secondary],
                        folder / "results.xml",
                        selected_assemblies=selected_assemblies,
                    )
            completed = True
    finally:
        for worker in (
            initializers
            + ([preparation_worker] if preparation_worker is not None else [])
            + workers
        ):
            try:
                stop(worker)
            except (OSError, RuntimeError, subprocess.TimeoutExpired):
                cleanup_failed = True
            if worker.ended is None:
                worker.ended = time.monotonic()
        if windows_job is not None:
            try:
                windows_job.close()
            except OSError as error:
                cleanup_failed = True
                print(f"Could not reap the Unity controller job: {error}", file=sys.stderr)
        if evidence is not None:
            # Already joined on the normal path; after a fault, finish before the upload.
            evidence.join()
        outcomes = dict.fromkeys((mode.outcome_key for mode in modes), "failure")
        if completed and not cleanup_failed:
            for name in outcomes:
                required = [worker for worker in workers if worker.mode.outcome_key == name]
                if required and all(
                    worker.process.returncode == 0 and not worker.forced for worker in required
                ):
                    outcomes[name] = "success"
        receipt.parent.mkdir(parents=True, exist_ok=True)
        receipt.write_text(
            json.dumps(
                {
                    "SchemaVersion": 1,
                    "ElapsedSeconds": time.monotonic() - started,
                    "Outcomes": outcomes,
                    "CleanupFailed": cleanup_failed,
                    "ControllerCompleted": completed,
                    "Workers": [
                        {
                            "Mode": worker.mode.key,
                            "ProcessId": worker.process.pid,
                            "ExitCode": worker.process.returncode,
                            "Forced": worker.forced,
                            "StartedAfterSeconds": worker.started - started,
                            "EndedAfterSeconds": cast("float", worker.ended) - started,
                            "ElapsedSeconds": cast("float", worker.ended) - worker.started,
                        }
                        for worker in workers
                    ],
                },
                indent=2,
            )
            + "\n",
            encoding="utf-8",
        )
        report_failed_workers(workers)
        if output is not None:
            with output.open("a", encoding="utf-8", newline="\n") as output_stream:
                for name, outcome in outcomes.items():
                    output_stream.write(f"{name}={outcome}\n")
        if not completed:
            activation_log = private / "activation.log"
            if activation_log.exists():
                retained_log = private.parent / f"{private.name}-activation.log"
                shutil.copyfile(activation_log, retained_log)
                print(
                    f"Private activation diagnostics retained at {retained_log}",
                    flush=True,
                )
        print(f"Unity mode outcomes: {json.dumps(outcomes, sort_keys=True)}", flush=True)
    if independent_outcomes and output is not None:
        return completed and not cleanup_failed
    return all(value == "success" for value in outcomes.values())


def cancel_signal(_number: int, _frame: FrameType | None) -> None:
    raise KeyboardInterrupt("Unity mode coordinator cancelled")


@contextlib.contextmanager
def cancellation_signals() -> Generator[None, None, None]:
    signals = [signal.SIGTERM]
    if sys.platform == "win32":
        signals.append(signal.SIGBREAK)
    previous = {number: signal.getsignal(number) for number in signals}
    try:
        for number in signals:
            signal.signal(number, cancel_signal)
        yield
    finally:
        for number, handler in previous.items():
            signal.signal(number, handler)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", required=True)
    variants = parser.add_mutually_exclusive_group()
    variants.add_argument("--single-threaded", action="store_true")
    variants.add_argument("--with-single-threaded", action="store_true")
    parser.add_argument("--editmode-shards", type=int, choices=(1, 2), default=1)
    parser.add_argument(
        "--max-workers", type=int, choices=range(1, 6), default=MAX_CONCURRENT_WORKERS
    )
    parser.add_argument("--timeout-seconds", type=float, default=1800)
    parser.add_argument("--artifacts-root", type=Path, default=ROOT / ".artifacts/unity")
    args = parser.parse_args(argv)
    controller_started = time.monotonic()
    try:
        selected, profiles = read_selection(
            os.environ["UH_PARALLEL_SELECTED_MODES"],
            os.environ["UH_PARALLEL_ASSEMBLY_PROFILES"],
        )
        selections = [(args.single_threaded, selected, profiles)]
        if args.with_single_threaded:
            single_selected, single_profiles = read_selection(
                os.environ["UH_PARALLEL_SINGLE_THREADED_SELECTED_MODES"],
                os.environ["UH_PARALLEL_SINGLE_THREADED_ASSEMBLY_PROFILES"],
            )
            selections.append((True, single_selected, single_profiles))
        shell = shutil.which("pwsh")
        if shell is None:
            raise RuntimeError("PowerShell 7 is required")
        environment = dict(os.environ, UH_UNITY_SESSION_OWNER_PID=str(os.getpid()))
        environment["UH_MODE_RUNNER"] = str(ROOT / "scripts/unity/run-ci-tests.ps1")
        temporary_root = Path(environment["RUNNER_TEMP"])
        with (
            cancellation_signals(),
            tempfile.TemporaryDirectory(prefix="unity-mode-session-", dir=temporary_root) as name,
        ):
            private = Path(name)
            session = private / "session.json"
            session.write_text(
                json.dumps(
                    {
                        "SchemaVersion": 1,
                        "State": "requested",
                        "OwnerProcessId": os.getpid(),
                        "UnityVersion": args.version,
                        "EditorPath": environment["UNITY_EDITOR_PATH"],
                        "Identity": {
                            key: environment.get(key)
                            for key in (
                                "GITHUB_RUN_ID",
                                "GITHUB_RUN_ATTEMPT",
                                "GITHUB_JOB",
                            )
                        },
                    }
                ),
                encoding="utf-8",
            )
            artifacts: Path = args.artifacts_root.absolute()
            workspace = Path(environment["RUNNER_WORKSPACE"])
            modes: list[Mode] = []
            for single_threaded, names, assembly_profiles in selections:
                planned = build_modes(
                    args.version,
                    names,
                    assembly_profiles,
                    repository=ROOT,
                    workspace=workspace / "unity-workspace",
                    artifacts=artifacts,
                    session=session,
                    single_threaded=single_threaded,
                    editmode_shards=args.editmode_shards,
                )
                source_scope = args.version + ("-st" if single_threaded else "")
                isolated = isolate_sources(planned, ROOT, workspace / ".uh-src" / source_scope)
                if single_threaded and args.with_single_threaded:
                    isolated = [replace(mode, output_prefix="st_") for mode in isolated]
                modes.extend(isolated)
            preparation_parameters = dict(modes[0].parameters)
            preparation_parameters["PrepareLicenseOnly"] = True
            preparation_parameters.pop("ProjectRootMinimumFreeGb", None)
            suffix = "-single-threaded" if args.single_threaded else ""
            success = run(
                modes,
                Mode("prepare", preparation_parameters),
                private=private,
                shell=shell,
                environment=environment,
                timeout=args.timeout_seconds,
                receipt=artifacts / f"{args.version}-editmode{suffix}" / "mode-timings.json",
                output=Path(environment["GITHUB_OUTPUT"])
                if environment.get("GITHUB_OUTPUT")
                else None,
                started_at=controller_started,
                max_workers=args.max_workers,
                independent_outcomes=args.with_single_threaded,
            )
    except KeyboardInterrupt:
        print(
            "Unity mode coordinator cancelled after stopping its workers.",
            file=sys.stderr,
        )
        return 130
    except (
        KeyError,
        OSError,
        RuntimeError,
        ValueError,
        subprocess.TimeoutExpired,
    ) as error:
        print(f"Cannot run Unity modes: {error}", file=sys.stderr)
        return 1
    return int(not success)


if __name__ == "__main__":
    sys.exit(main())
