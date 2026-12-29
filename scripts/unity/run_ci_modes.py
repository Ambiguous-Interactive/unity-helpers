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
from dataclasses import dataclass, field, replace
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
    def builds_player(self) -> bool:
        return self.name in ("standalone", "proto_only")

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
    """Reap a timed-out worker's process tree before central cleanup can run.

    Refuses non-positive PIDs and, on POSIX, any process group this controller did not create.
    ``launch()`` starts every worker as its own session leader (PID == PGID), so a process
    whose group does not match its PID is not ours to signal. This keeps a malformed or
    scripted process object from ever targeting PID/PGID 1 (container init and dockerd).
    """
    process = worker.process
    pid = process.pid
    if pid <= 1:
        raise RuntimeError(f"Refusing to stop Unity mode worker with invalid process id {pid!r}")
    if process.poll() is not None:
        return
    if sys.platform == "win32":
        worker.forced = True
        taskkill = Path(os.environ["SYSTEMROOT"]) / "System32/taskkill.exe"
        result = subprocess.run(  # noqa: S603 - OS tool and the PID of our still-owned child.
            [str(taskkill), "/PID", str(pid), "/T", "/F"],
            capture_output=True,
            check=False,
            timeout=30,
        )
        if result.returncode and process.poll() is None:
            raise RuntimeError("Could not stop a Unity mode worker tree")
    else:
        try:
            process_group = os.getpgid(pid)
        except ProcessLookupError:
            process_group = None
        if process_group is not None and process_group != pid:
            raise RuntimeError(
                f"Refusing to signal process group {process_group} for Unity mode worker {pid}"
            )
        worker.forced = True
        if process_group is not None:
            with contextlib.suppress(ProcessLookupError):
                os.killpg(process_group, signal.SIGKILL)
    process.wait(timeout=30)


def worker_process_group_empty(worker: Worker) -> bool:
    """Report whether a reaped POSIX worker's process group has no live processes left."""
    if sys.platform == "win32":
        return True
    else:  # noqa: RET505 - mypy needs the platform-constant branch for os.killpg.
        pid = worker.process.pid
        if pid <= 1:
            return False
        try:
            os.killpg(pid, 0)
        except ProcessLookupError:
            return True
        except OSError:
            return False
        return False


def file_stamp(path: Path) -> tuple[int, int] | None:
    """Return a file's modification stamp, or None when it does not exist."""
    try:
        stat = path.stat()
    except OSError:
        return None
    return stat.st_mtime_ns, stat.st_size


META_GUID = re.compile(r"^guid:\s*[0-9a-fA-F]{32}\s*$", re.MULTILINE)


def remove_malformed_meta_files(project: Path) -> list[Path]:
    """Delete .meta files without a GUID from a project's Assets tree before a repair relaunch."""
    assets = project / "Assets"
    try:
        if not assets.is_dir() or linked_path(assets):
            return []
    except OSError:
        return []
    removed: list[Path] = []
    for root, directories, files in os.walk(assets):
        kept_directories: list[str] = []
        for name in directories:
            try:
                if not linked_path(Path(root) / name):
                    kept_directories.append(name)
            except OSError:
                continue
        directories[:] = kept_directories
        for name in files:
            if not name.endswith(".meta"):
                continue
            path = Path(root) / name
            try:
                if linked_path(path):
                    continue
                text = path.read_bytes().decode("utf-8-sig", errors="replace")
                if META_GUID.search(text) is not None:
                    continue
                path.unlink()
            except OSError:
                continue
            removed.append(path)
    return removed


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
# These exact editors do not print UDS_READY. Their initial asset refresh finishes
# after startup, inside the same project invocation. Keep new editors on the UDS gate
# until their own startup logs have been checked.
REFRESH_STARTUP_REVISIONS = {
    "2021.3.45f1": "0da89fac8e79",
    "2022.3.45f1": "a13dfa44d684",
    "6000.5.2f1": "eb73d3b415a1",
}
WORKER_STARTUP_BUDGET_SECONDS = 300.0
WORKER_STARTUP_POLL_SECONDS = 0.25
EDITOR_PHASE_PREFIX = "[uh-editor-phase-v1]"
EDITOR_PHASE_BEGIN_PATTERN = re.compile(
    r"^\[uh-editor-phase-v1\] begin ordinal=(\d+) id=([0-9a-fA-F]{32}) "
    r"phase=([A-Za-z0-9_.-]+) uds=(required|none)\s*$"
)
EDITOR_PHASE_END_PATTERN = re.compile(
    r"^\[uh-editor-phase-v1\] end ordinal=(\d+) id=([0-9a-fA-F]{32}) "
    r"phase=([A-Za-z0-9_.-]+)\s*$"
)
EDITOR_PHASE_GATE_ENVIRONMENT = "UH_EDITOR_PHASE_GATE_DIR"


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

    Returns ``EXITED`` when the worker process ends (even at the deadline), ``READY`` when
    the log proves project startup, and ``TIMED_OUT`` when the startup budget expires with the worker
    still running; the caller fails open on that last result. The overall ``deadline`` beats
    ``READY``: once it is reached this raises TimeoutError like wait() instead of letting the
    caller launch past it. An unreadable log (for example Windows sharing while the child
    writes) counts as not ready and is retried until a deadline above binds. ``on_poll``, when
    given, runs at the top of every iteration and once more immediately before that raise, so
    the caller can record other workers' exits while this wait blocks the wait() loop; the
    caller guards recording on ``ended`` so each exit is noted once.
    """
    if poll_seconds <= 0:
        raise ValueError("Startup poll interval must be positive")
    budget_deadline = clock() + budget_seconds
    scanner = EditorPhaseLogScanner(log_path, worker=worker)
    while True:
        if on_poll is not None:
            on_poll()
        if stream is not None and not stream.closed:
            with contextlib.suppress(OSError):
                stream.flush()
        try:
            scanner.update()
            ready = scanner.has_ready()
        except OSError:
            ready = False
        if worker.process.poll() is not None:
            return WorkerStartup.EXITED
        now = clock()
        if deadline is not None and now >= deadline:
            # Record exits landing during this iteration's scan before aborting.
            if on_poll is not None:
                on_poll()
            raise TimeoutError("Unity mode deadline expired")
        if ready:
            return WorkerStartup.READY
        if now >= budget_deadline:
            return WorkerStartup.TIMED_OUT
        wait_for = min(poll_seconds, budget_deadline - now)
        if deadline is not None:
            wait_for = min(wait_for, deadline - now)
        sleep(max(0.0, wait_for))


# A corrupted persistent Library/DataStore aborts the editor during UDS initialisation,
# before any test runs (#1452, #1144); every warm reuse of that project then dies the same way.
UDS_FAILURE_SIGNATURES = ("MDB_CORRUPTED", "Failed to initialise UDS client")
UDS_READY_BYTES = UDS_READY.encode("utf-8")
UDS_FAILURE_SIGNATURE_BYTES = tuple(
    signature.encode("utf-8") for signature in UDS_FAILURE_SIGNATURES
)
EDITOR_PHASE_PREFIX_BYTES = EDITOR_PHASE_PREFIX.encode("utf-8")
# The wrapper's generation-fingerprint inputs, mirroring Get-UnityTestFrameworkProjectFingerprint.
FRAMEWORK_FINGERPRINT_FILES = (
    ".github/unity-test-framework.json",
    "scripts/unity/test-framework-evidence.cs.txt",
    "scripts/unity/test-framework-evidence.asmdef.txt",
)


@dataclass
class EditorPhase:
    ordinal: int
    invocation_id: str
    name: str
    uds_required: bool
    uds_ready: bool = False
    matching_engine: bool = False
    refresh_started: bool = False
    refresh_completed: bool = False
    ended: bool = False
    signatures: set[str] = field(default_factory=set[str])

    @property
    def has_ready(self) -> bool:
        return self.uds_ready or (self.refresh_completed and not self.signatures)


class EditorPhaseLogScanner:
    """Incrementally scan a worker log for editor phase boundaries and startup evidence."""

    def __init__(self, path: Path, *, worker: Worker | None = None) -> None:
        self.path = path
        self._engine_banner: bytes | None = None
        version = worker.mode.parameters.get("UnityVersion") if worker is not None else None
        if isinstance(version, str) and version in REFRESH_STARTUP_REVISIONS:
            revision = REFRESH_STARTUP_REVISIONS[version]
            self._engine_banner = f"Initialize engine version: {version} ({revision})".encode()
        self._offset = 0
        self._carry = b""
        self.saw_phases = False
        self.segments: list[EditorPhase] = []
        self.current: EditorPhase | None = None
        self.legacy_has_ready = False
        self.legacy_signatures: set[str] = set()

    def _reset(self) -> None:
        self._offset = 0
        self._carry = b""
        self.saw_phases = False
        self.segments = []
        self.current = None
        self.legacy_has_ready = False
        self.legacy_signatures = set()

    def _process_markers(self, raw_line: bytes) -> None:
        segment = self.current
        if segment is not None:
            if UDS_READY_BYTES in raw_line:
                segment.uds_ready = True
            for signature, signature_bytes in zip(
                UDS_FAILURE_SIGNATURES, UDS_FAILURE_SIGNATURE_BYTES, strict=True
            ):
                if signature_bytes in raw_line:
                    segment.signatures.add(signature)
            return
        if UDS_READY_BYTES in raw_line:
            self.legacy_has_ready = True
        for signature, signature_bytes in zip(
            UDS_FAILURE_SIGNATURES, UDS_FAILURE_SIGNATURE_BYTES, strict=True
        ):
            if signature_bytes in raw_line:
                self.legacy_signatures.add(signature)

    def _process_line(self, raw_line: bytes) -> None:
        if raw_line.startswith(EDITOR_PHASE_PREFIX_BYTES):
            text = raw_line.decode("utf-8", errors="replace")
            begin = EDITOR_PHASE_BEGIN_PATTERN.match(text)
            if begin is not None:
                self.saw_phases = True
                segment = EditorPhase(
                    ordinal=int(begin.group(1)),
                    invocation_id=begin.group(2).lower(),
                    name=begin.group(3),
                    uds_required=begin.group(4) == "required",
                )
                self.segments.append(segment)
                self.current = segment
                return
            end = EDITOR_PHASE_END_PATTERN.match(text)
            if end is not None:
                invocation = end.group(2).lower()
                for segment in reversed(self.segments):
                    if segment.invocation_id == invocation:
                        segment.ended = True
                        break
                return
        self._process_markers(raw_line)
        # Use complete lines only. Truncated output, a probe or an earlier invocation
        # must never open the next editor's startup permit.
        current = self.current
        if (
            self._engine_banner is not None
            and current is not None
            and current.uds_required
            and not current.ended
            and not current.refresh_completed
        ):
            if raw_line.startswith(b"Initialize engine version:"):
                current.matching_engine = raw_line == self._engine_banner
                current.refresh_started = False
            elif (
                current.matching_engine
                and raw_line == b"Application.AssetDatabase Initial Refresh Start"
            ):
                current.refresh_started = True
            elif (
                current.refresh_started
                and raw_line == b"Application.AssetDatabase Initial Refresh End"
            ):
                current.refresh_completed = True

    def update(self) -> None:
        size = self.path.stat().st_size
        if size < self._offset:
            self._reset()
        if size == self._offset:
            return
        with self.path.open("rb") as stream:
            stream.seek(self._offset)
            while chunk := stream.read(1 << 20):
                self._offset += len(chunk)
                lines = (self._carry + chunk).split(b"\n")
                self._carry = lines.pop()
                for raw_line in lines:
                    self._process_line(raw_line.rstrip(b"\r"))
        if self._carry:
            self._process_markers(self._carry)

    def has_ready(self) -> bool:
        if self.saw_phases:
            for segment in reversed(self.segments):
                if segment.uds_required:
                    return segment.has_ready
            return False
        return self.legacy_has_ready

    def failure_signature(self) -> str | None:
        if not self.saw_phases:
            if self.legacy_has_ready:
                return None
            for signature in UDS_FAILURE_SIGNATURES:
                if signature in self.legacy_signatures:
                    return signature
            return None
        segment = self.failing_segment()
        # The compatibility launch signal cannot change the DataStore repair decision.
        if segment is None or segment.uds_ready:
            return None
        for signature in UDS_FAILURE_SIGNATURES:
            if signature in segment.signatures:
                return signature
        return None

    def failing_segment(self) -> EditorPhase | None:
        if not self.saw_phases or not self.segments:
            return None
        for segment in reversed(self.segments):
            if segment.uds_required:
                return segment
        return None


def uds_failure_signature(log_path: Path) -> str | None:
    """Name a log's failing-editor UDS startup signature, or None when it started healthy.

    A failing phase segment that contains its own UDS_READY marker is a post-startup failure,
    never this corruption. Legacy logs with no phase markers keep the whole-log rule: any
    signature without any ready marker is eligible. An unreadable log proves no repair.
    """
    scanner = EditorPhaseLogScanner(log_path)
    try:
        scanner.update()
    except OSError:
        return None
    return scanner.failure_signature()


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
    """Hash one fingerprint input the way Get-UnityFrameworkTextHash does (CRLF-normalised text).

    Bytes are decoded directly, not via read_text: universal-newline translation would also
    rewrite interior bare CRs, which the wrapper's CRLF-only replacement preserves.
    """
    text = path.read_bytes().decode("utf-8-sig")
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


def resolved_project_path(mode: Mode, log_path: Path) -> Path | None:
    """Resolve a mode's project: explicit ProjectPath, else the single logged path, else computed.

    More than one distinct logged path is ambiguous and yields None, as does a computed
    resolution without fingerprint evidence. The DataStore need not exist yet.
    """
    explicit = mode.parameters.get("ProjectPath")
    if isinstance(explicit, str) and explicit.strip():
        return Path(explicit.strip())
    logged = logged_project_paths(log_path)
    if len(logged) > 1:
        return None
    if logged:
        return logged[0]
    return computed_project_path(mode)


def corrupted_datastore_path(mode: Mode, log_path: Path) -> Path | None:
    """Return the single DataStore directory a UDS repair may delete for this mode, or None.

    Resolution precedence follows the wrapper's own authorities (see resolved_project_path).
    A candidate whose Library/DataStore is missing or linked yields no candidate, so a wrong
    guess can never delete another project's store (or anything outside this project's Library).
    """
    project = resolved_project_path(mode, log_path)
    if project is None or not project.name:
        return None
    datastore = project / "Library" / "DataStore"
    try:
        if (
            linked_path(project)
            or linked_path(project / "Library")
            or linked_path(datastore)
            or not datastore.is_dir()
        ):
            return None
    except OSError:
        return None
    return datastore


def _same_project_path(left: Path, right: Path) -> bool:
    try:
        left_text, right_text = str(left.resolve()), str(right.resolve())
    except OSError:
        left_text, right_text = str(left), str(right)
    if os.name == "nt":
        return left_text.casefold() == right_text.casefold()
    return left_text == right_text


def active_peer_may_share_project_path(
    candidate_project: Path, workers: list[Worker], *, excluded: Worker | None = None
) -> bool:
    """Report whether an active peer might use the candidate project, so deletion must defer."""
    for peer in workers:
        if peer is excluded:
            continue
        if peer.ended is not None and worker_process_group_empty(peer):
            continue
        artifacts = peer.mode.parameters.get("ArtifactsPath")
        if not isinstance(artifacts, str) or not artifacts.strip():
            return True
        peer_project = resolved_project_path(peer.mode, Path(artifacts) / "mode-controller.log")
        if peer_project is None:
            return True
        if _same_project_path(peer_project, candidate_project):
            return True
    return False


def active_peer_may_share_project(
    candidate: Worker, candidate_project: Path, workers: list[Worker]
) -> bool:
    """Report whether an active peer might use the candidate's project, so deletion must defer.

    A peer whose project cannot be resolved (no artifacts folder, ambiguous or not-yet-logged
    paths, no fingerprint evidence) counts as potentially sharing: deleting a shared project's
    DataStore under a running editor would corrupt that editor's startup.
    """
    return active_peer_may_share_project_path(candidate_project, workers, excluded=candidate)


def prelaunch_project_path(mode: Mode) -> Path | None:
    """Resolve a mode's project before launch without trusting a possibly stale log."""
    explicit = mode.parameters.get("ProjectPath")
    if isinstance(explicit, str) and explicit.strip():
        return Path(explicit.strip())
    return computed_project_path(mode)


def sweep_prelaunch_malformed_meta(mode: Mode, workers: list[Worker]) -> list[Path]:
    """Remove malformed .meta files before an editor launches into a safely resolved project.

    A malformed .meta can poison a healthy startup into a 300 s asset-refresh stall even when UDS
    initialises normally and no repair path runs. Skip unresolved, linked, or actively shared
    projects so a wrong guess never deletes another project's files.
    """
    project = prelaunch_project_path(mode)
    if project is None or not project.name:
        return []
    try:
        if linked_path(project):
            return []
    except OSError:
        return []
    if active_peer_may_share_project_path(project, workers):
        return []
    removed = remove_malformed_meta_files(project)
    if removed:
        print(
            f"::warning::Removed {len(removed)} malformed .meta file(s) from {project} "
            f"before launching {mode.key}.",
            flush=True,
        )
    return removed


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
                print(
                    f"Could not save {file_name} for {worker.mode.key}: {error}",
                    flush=True,
                )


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
    *,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
) -> None:
    """Poll until every worker has ended and `refill` reports no pending mode."""
    last_report = 0.0

    def record_exits() -> None:
        for worker in workers:
            if worker.ended is None and worker.process.poll() is not None:
                worker.ended = clock()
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
        now = clock()
        if deadline <= now:
            raise TimeoutError("Unity mode deadline expired")
        if now - last_report >= 15:
            print(f"Unity modes running: {', '.join(running)}", flush=True)
            last_report = now
        sleep(min(0.1, max(0.0, deadline - now)))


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
    isolate_player_builds: bool = False,
    independent_outcomes: bool = False,
    clock: Callable[[], float] = time.monotonic,
    sleep: Callable[[float], None] = time.sleep,
) -> bool:
    """Activate once, run independent projects and retain every outcome.

    Combined workflow callers gate each variant on its own published outcomes.
    Infrastructure failures still fail the controller even in that mode.
    ``clock``/``sleep`` drive every controller deadline (wait, refill, startup barrier and
    exit stamping) so tests can advance time deterministically instead of racing wall time;
    process launch stamps and host timestamps remain real-time.
    """
    if not modes or not math.isfinite(timeout) or timeout <= 0:
        raise ValueError("Select at least one mode and a positive timeout")
    if max_workers not in range(1, 6):
        raise ValueError("Select between one and five concurrent Unity workers")
    if len({mode.key for mode in modes}) != len(modes):
        raise ValueError("Unity workers require distinct controller keys")
    started = clock() if started_at is None else started_at
    workers: list[Worker] = []
    preparation_worker: Worker | None = None
    initializers: list[Worker] = []
    worker_logs: dict[str, BinaryIO] = {}
    results_before_launch: dict[str, tuple[int, int] | None] = {}
    completed = False
    cleanup_failed = False
    windows_job = None
    phase_gate_dir = private / "editor-phase-gate"
    evidence: ExitEvidence | None = None
    try:
        # Editors can connect to a licensing client started by a different
        # mode. Keep the shared process tree until all modes have finished.
        windows_job = create_worker_job()
        phase_gate_dir.mkdir(parents=True, exist_ok=True)
        worker_environment = dict(
            environment, **{EDITOR_PHASE_GATE_ENVIRONMENT: str(phase_gate_dir)}
        )
        with contextlib.ExitStack() as streams:
            preparation_log = streams.enter_context((private / "activation.log").open("wb"))
            preparation_worker = launch(
                preparation,
                private,
                shell,
                environment,
                preparation_log,
                windows_job,
            )
            wait(
                [preparation_worker],
                started + min(timeout, 600),
                clock=clock,
                sleep=sleep,
            )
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
                wait([initializer], started + timeout, clock=clock, sleep=sleep)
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
                        worker.ended = clock()
                        note_worker_exit(worker, evidence)

            phase_monitors: dict[int, EditorPhaseLogScanner] = {}
            phase_queue: list[tuple[Worker, str]] = []
            queued_phase_ids: set[str] = set()
            pending_fail_open_grants: dict[str, Worker] = {}
            pending_timeout_fail_opens: dict[int, tuple[Worker, str | None, int]] = {}
            active_phase_gate: tuple[Worker, str] | None = None
            active_phase_gate_started: float | None = None
            awaiting_startup_worker: Worker | None = None

            def fail_open_phase_permit(worker: Worker, current: EditorPhase) -> None:
                """Fail open an expired invocation while preserving other active gates."""
                nonlocal active_phase_gate, active_phase_gate_started
                invocation = current.invocation_id
                if (
                    active_phase_gate is not None
                    and active_phase_gate[0] is worker
                    and active_phase_gate[1] == invocation
                ):
                    if (
                        active_phase_gate_started is not None
                        and clock() - active_phase_gate_started < WORKER_STARTUP_BUDGET_SECONDS
                    ):
                        return
                    active_phase_gate = None
                    active_phase_gate_started = None
                if not current.uds_required or current.has_ready or current.ended:
                    return
                queued_phase_ids.add(invocation)
                phase_queue[:] = [entry for entry in phase_queue if entry[1] != invocation]
                if active_phase_gate is not None:
                    phase_queue.append((worker, invocation))
                    return
                try:
                    (phase_gate_dir / f"{invocation}.go").write_text("", encoding="utf-8")
                except OSError as error:
                    pending_fail_open_grants[invocation] = worker
                    print(
                        f"::warning::Could not grant fail-open UDS startup permit for "
                        f"{worker.mode.key}: {error}; will retry.",
                        flush=True,
                    )
                else:
                    pending_fail_open_grants.pop(invocation, None)

            def service_editor_phase_gate() -> None:
                """Grant one project editor's UDS startup at a time through phase permits."""
                nonlocal active_phase_gate, active_phase_gate_started
                for worker in workers:
                    if worker.ended is not None:
                        continue
                    monitor = phase_monitors.get(id(worker))
                    if monitor is None:
                        monitor = EditorPhaseLogScanner(
                            Path(str(worker.mode.parameters["ArtifactsPath"]))
                            / "mode-controller.log",
                            worker=worker,
                        )
                        phase_monitors[id(worker)] = monitor
                    try:
                        monitor.update()
                    except OSError:
                        continue
                    current = monitor.current
                    if (
                        current is not None
                        and current.uds_required
                        and not current.has_ready
                        and not current.ended
                        and current.invocation_id not in queued_phase_ids
                    ):
                        queued_phase_ids.add(current.invocation_id)
                        phase_queue.append((worker, current.invocation_id))
                for worker_id, (
                    timed_worker,
                    expected_invocation,
                    seen_segments,
                ) in list(pending_timeout_fail_opens.items()):
                    if timed_worker.ended is not None:
                        del pending_timeout_fail_opens[worker_id]
                        continue
                    monitor = phase_monitors.get(worker_id)
                    if monitor is None:
                        continue
                    current = monitor.current
                    if current is None:
                        continue
                    if expected_invocation is not None:
                        if current.invocation_id != expected_invocation:
                            del pending_timeout_fail_opens[worker_id]
                            continue
                    elif len(monitor.segments) > seen_segments:
                        del pending_timeout_fail_opens[worker_id]
                        continue
                    del pending_timeout_fail_opens[worker_id]
                    fail_open_phase_permit(timed_worker, current)
                for invocation, candidate in list(pending_fail_open_grants.items()):
                    if candidate.ended is not None:
                        del pending_fail_open_grants[invocation]
                        continue
                    monitor = phase_monitors.get(id(candidate))
                    phase = (
                        next(
                            (
                                segment
                                for segment in reversed(monitor.segments)
                                if segment.invocation_id == invocation
                            ),
                            None,
                        )
                        if monitor is not None
                        else None
                    )
                    if (
                        phase is None
                        or not phase.uds_required
                        or phase.has_ready
                        or phase.ended
                        or monitor is None
                        or monitor.current is None
                        or monitor.current.invocation_id != invocation
                    ):
                        del pending_fail_open_grants[invocation]
                        continue
                    if active_phase_gate is not None:
                        continue
                    try:
                        (phase_gate_dir / f"{invocation}.go").write_text("", encoding="utf-8")
                    except OSError:
                        continue
                    del pending_fail_open_grants[invocation]
                if active_phase_gate is not None:
                    granted_worker, granted_id = active_phase_gate
                    monitor = phase_monitors.get(id(granted_worker))
                    phase = (
                        next(
                            (
                                segment
                                for segment in reversed(monitor.segments)
                                if segment.invocation_id == granted_id
                            ),
                            None,
                        )
                        if monitor is not None
                        else None
                    )
                    if (
                        granted_worker.ended is not None
                        or phase is None
                        or phase.has_ready
                        or phase.ended
                    ):
                        active_phase_gate = None
                        active_phase_gate_started = None
                        with contextlib.suppress(OSError):
                            (phase_gate_dir / f"{granted_id}.go").unlink(missing_ok=True)
                    elif (
                        active_phase_gate_started is not None
                        and clock() - active_phase_gate_started >= WORKER_STARTUP_BUDGET_SECONDS
                    ):
                        try:
                            (phase_gate_dir / f"{granted_id}.go").write_text("", encoding="utf-8")
                        except OSError as error:
                            pending_fail_open_grants[granted_id] = granted_worker
                            print(
                                f"::warning::Could not grant fail-open UDS startup permit for "
                                f"{granted_worker.mode.key} phase {phase.name}: {error}; "
                                "will retry.",
                                flush=True,
                            )
                        else:
                            pending_fail_open_grants.pop(granted_id, None)
                        active_phase_gate = None
                        active_phase_gate_started = None
                        queued_phase_ids.add(granted_id)
                        if granted_worker is not awaiting_startup_worker:
                            print(
                                f"::warning::Unity mode worker {granted_worker.mode.key} phase "
                                f"{phase.name} did not report UDS startup within "
                                f"{WORKER_STARTUP_BUDGET_SECONDS:.0f} s; releasing its startup "
                                "permit.",
                                flush=True,
                            )
                while active_phase_gate is None and phase_queue:
                    candidate, invocation = phase_queue.pop(0)
                    if candidate.ended is not None:
                        continue
                    monitor = phase_monitors.get(id(candidate))
                    if monitor is None:
                        continue
                    phase = next(
                        (
                            segment
                            for segment in reversed(monitor.segments)
                            if segment.invocation_id == invocation
                        ),
                        None,
                    )
                    if (
                        phase is None
                        or not phase.uds_required
                        or phase.has_ready
                        or phase.ended
                        or monitor.current is None
                        or monitor.current.invocation_id != invocation
                    ):
                        continue
                    try:
                        (phase_gate_dir / f"{invocation}.go").write_text("", encoding="utf-8")
                    except OSError:
                        phase_queue.insert(0, (candidate, invocation))
                        break
                    active_phase_gate = (candidate, invocation)
                    active_phase_gate_started = clock()

            pending = sorted(
                modes,
                key=lambda mode: (
                    isolate_player_builds and mode.builds_player,
                    WORKER_PRIORITY.index(mode.name),
                ),
            )
            # Each mode key enters this set the first time an ended worker is judged for a
            # UDS repair, whatever the verdict, so its log is scanned and its store considered
            # exactly once and a replacement's failure can never queue a second repair.
            uds_repair_decided: set[str] = set()
            # Identities of crashed attempts a repair relaunch replaced; they leave the
            # workers list before evidence publishing and receipt generation, so only the
            # replacement worker counts for outcomes. Their logs survive as attempt-1 files.
            repaired_workers: set[int] = set()
            # Mode keys whose next launch is a repair relaunch; fill opens those logs in
            # append mode so a failed relaunch cannot truncate the original crash log.
            repair_launch_keys: set[str] = set()

            def queue_uds_datastore_repairs() -> bool:
                """Preserve and queue one repair relaunch per UDS-corrupted startup failure.

                A worker qualifies only when it exited nonzero, its log carries a UDS
                corruption signature without the UDS_READY marker, and it produced no
                results.xml in its artifacts folder (the wrapper's authoritative results
                file, so a failure after tests ran is never mistaken for startup
                corruption). The failed log is preserved before the resolved project's
                Library/DataStore is deleted; a preservation or deletion failure leaves the
                original failure standing with no relaunch into a still-corrupt store. A
                candidate whose project an active peer may share is deferred undecided -
                not deleted, not decided - and retried on later scans once the peer ends,
                so a shared project is never repaired under a running editor.
                Qualifying modes re-enter the front of pending, so the next slot refill
                launches them through the same slot accounting and startup barrier as any
                other launch, under the same overall deadline. Exits are already stamped
                exactly once by wait()'s record_exits (or the barrier's stamp_worker_exits)
                before this scan can see an ended worker.
                """
                if started + timeout <= clock():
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
                    artifacts = worker.mode.parameters.get("ArtifactsPath")
                    if not isinstance(artifacts, str) or not artifacts.strip():
                        print(
                            f"::warning::Unity mode worker {key} failed, but it has no "
                            "artifacts folder to judge a UDS repair from; not relaunching it.",
                            flush=True,
                        )
                        uds_repair_decided.add(key)
                        continue
                    folder = Path(artifacts)
                    log_path = folder / "mode-controller.log"
                    stream = worker_logs.get(key)
                    if stream is not None and not stream.closed:
                        # The process has exited, so close our end before reading the log
                        # back: scanning, copying and any relaunch append then cannot
                        # contend with a still-open writer handle. A deferred scan can
                        # inspect the same ended worker again, so a closed stream is left
                        # alone instead of flushing it again (which raises ValueError).
                        with contextlib.suppress(OSError):
                            stream.flush()
                            stream.close()
                    signature = uds_failure_signature(log_path)
                    if signature is None:
                        uds_repair_decided.add(key)
                        continue
                    current_results = file_stamp(folder / "results.xml")
                    if current_results is not None and current_results != results_before_launch.get(
                        key
                    ):
                        uds_repair_decided.add(key)
                        continue
                    datastore = corrupted_datastore_path(worker.mode, log_path)
                    if datastore is None:
                        print(
                            f"::warning::Unity mode worker {key} failed at UDS startup "
                            f"({signature}), but its project DataStore could not be determined "
                            f"safely; not relaunching {key}.",
                            flush=True,
                        )
                        uds_repair_decided.add(key)
                        continue
                    # Defer undecided while an active peer may share this project; later
                    # scans retry once the peer ends or resolves to a different project.
                    if active_peer_may_share_project(worker, datastore.parent.parent, workers):
                        continue
                    if not worker_process_group_empty(worker):
                        print(
                            f"::warning::Unity mode worker {key} failed at UDS startup "
                            f"({signature}), but its process group still has live processes; "
                            f"not deleting {datastore} or relaunching {key}.",
                            flush=True,
                        )
                        uds_repair_decided.add(key)
                        continue
                    uds_repair_decided.add(key)
                    preserved_log = (
                        folder / f"mode-controller-attempt-1-{os.getpid()}-{uuid.uuid4().hex}.log"
                    )
                    try:
                        with (
                            log_path.open("rb") as source,
                            preserved_log.open("xb") as destination,
                        ):
                            shutil.copyfileobj(source, destination)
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
                    removed_meta = remove_malformed_meta_files(datastore.parent.parent)
                    if removed_meta:
                        print(
                            f"::warning::Removed {len(removed_meta)} malformed .meta file(s) "
                            f"from {datastore.parent.parent} before repairing {key}.",
                            flush=True,
                        )
                    print(
                        f"::warning::Unity mode worker {key} failed at UDS startup ({signature}); "
                        f"deleted corrupted DataStore {datastore}; performing the single "
                        f"repair relaunch of {key}.",
                        flush=True,
                    )
                    repaired_workers.add(id(worker))
                    repair_launch_keys.add(key)
                    repaired_modes.append(worker.mode)
                pending[:0] = repaired_modes
                return bool(repaired_modes)

            # The most recently launched worker whose startup no barrier has resolved yet,
            # as (worker, log path, stream). A launch that nothing followed at the time
            # (the last scheduled worker) stays tracked here, so a later repair relaunch
            # queued behind it still awaits its startup first instead of launching unchecked.
            unresolved_startup: tuple[Worker, Path, BinaryIO] | None = None

            def poll_startup_state() -> None:
                stamp_worker_exits()
                service_editor_phase_gate()

            def release_timed_out_phase_gate(worker: Worker, log_path: Path) -> None:
                """Fail open a timed-out invocation while preserving other active gates."""
                monitor = phase_monitors.get(id(worker))
                expected_invocation = (
                    monitor.current.invocation_id
                    if monitor is not None and monitor.current is not None
                    else None
                )
                seen_segments = len(monitor.segments) if monitor is not None else 0
                if monitor is None:
                    monitor = EditorPhaseLogScanner(log_path, worker=worker)
                    phase_monitors[id(worker)] = monitor
                try:
                    monitor.update()
                except OSError:
                    pending_timeout_fail_opens[id(worker)] = (
                        worker,
                        expected_invocation,
                        seen_segments,
                    )
                    return
                current = monitor.current
                if current is None:
                    return
                if expected_invocation is not None and current.invocation_id != expected_invocation:
                    return
                fail_open_phase_permit(worker, current)

            def await_unresolved_startup() -> None:
                """Await the tracked worker's startup, warning once if its budget runs out."""
                nonlocal unresolved_startup, awaiting_startup_worker
                tracked = unresolved_startup
                if tracked is None:
                    return
                unresolved_startup = None
                launched, log_path, stream = tracked
                awaiting_startup_worker = launched
                try:
                    startup = await_worker_startup(
                        launched,
                        log_path,
                        stream=stream,
                        budget_seconds=WORKER_STARTUP_BUDGET_SECONDS,
                        deadline=started + timeout,
                        poll_seconds=WORKER_STARTUP_POLL_SECONDS,
                        clock=clock,
                        sleep=sleep,
                        on_poll=poll_startup_state,
                    )
                finally:
                    awaiting_startup_worker = None
                if startup is WorkerStartup.TIMED_OUT:
                    release_timed_out_phase_gate(launched, log_path)
                    print(
                        "::warning::Unity mode worker "
                        f"{launched.mode.key} did not report UDS startup within "
                        f"{WORKER_STARTUP_BUDGET_SECONDS:.0f} s; "
                        "launching the next worker anyway.",
                        flush=True,
                    )

            def fill_available_slots() -> bool:
                """Launch into free slots; report whether any mode still waits for one."""
                nonlocal unresolved_startup
                service_editor_phase_gate()
                queue_uds_datastore_repairs()
                while pending:
                    # Count exits wait() has recorded, so a slot frees only after the
                    # finished worker's end time is stamped and the receipt never overlaps.
                    active = [worker.mode for worker in workers if worker.ended is None]
                    if len(active) >= max_workers:
                        return True
                    # Native compilers can starve unrelated editors (#1190). Check both
                    # directions because a repair can move to the front of the queue.
                    if (
                        isolate_player_builds
                        and active
                        and (pending[0].builds_player or any(mode.builds_player for mode in active))
                    ):
                        return True
                    if started + timeout <= clock():
                        stamp_worker_exits()
                        raise TimeoutError("Unity mode deadline expired before worker launch")
                    # Resolve the previous launch's startup before this one, whatever mode
                    # this launch is - a repair queued at the front is no exception.
                    if max_workers > 1:
                        await_unresolved_startup()
                        if started + timeout <= clock():
                            stamp_worker_exits()
                            raise TimeoutError("Unity mode deadline expired before worker launch")
                    mode = pending.pop(0)
                    sweep_prelaunch_malformed_meta(mode, workers)
                    if started + timeout <= clock():
                        stamp_worker_exits()
                        raise TimeoutError("Unity mode deadline expired before worker launch")
                    folder = Path(str(mode.parameters["ArtifactsPath"]))
                    folder.mkdir(parents=True, exist_ok=True)
                    results_before_launch[mode.key] = file_stamp(folder / "results.xml")
                    is_repair = mode.key in repair_launch_keys
                    repair_launch_keys.discard(mode.key)
                    stream = streams.enter_context(
                        (folder / "mode-controller.log").open("ab" if is_repair else "wb")
                    )
                    worker_logs[mode.key] = stream
                    launched = launch(mode, private, shell, worker_environment, stream, windows_job)
                    workers.append(launched)
                    unresolved_startup = (
                        launched,
                        folder / "mode-controller.log",
                        stream,
                    )
                    # Serialise only startup; test execution stays parallel (#1452, #1144). Barrier every
                    # launch another can follow, slot-filling included, or a refill launches unchecked beside it.
                    if pending and max_workers > 1:
                        await_unresolved_startup()
                return False

            wait(
                workers,
                started + timeout,
                fill_available_slots,
                lambda worker: note_worker_exit(worker, evidence),
                clock=clock,
                sleep=sleep,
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
                    clock=clock,
                    sleep=sleep,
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
                worker.ended = clock()
        for permit in phase_gate_dir.glob("*.go"):
            with contextlib.suppress(OSError):
                permit.unlink()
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
                    "ElapsedSeconds": clock() - started,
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
    parser.add_argument(
        "--isolate-player-builds",
        action="store_true",
        help="Run editor tests in parallel, then run each Standalone worker alone.",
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
                isolate_player_builds=args.isolate_player_builds,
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
