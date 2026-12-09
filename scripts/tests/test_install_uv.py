"""Controls for the bounded pinned-uv installer (#1496)."""

from __future__ import annotations

import io
import re
import subprocess
import sys
import threading
import zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import TYPE_CHECKING, Self

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))
sys.path.insert(0, str(ROOT / "scripts" / "ci"))

import install_uv  # noqa: E402 - path setup is above.

if TYPE_CHECKING:
    from collections.abc import Sequence

TRUNCATED = (
    "ERROR: Could not install packages due to an OSError: "
    "('Connection broken: IncompleteRead(49152 bytes read, 626333 more expected)', "
    "IncompleteRead(49152 bytes read, 626333 more expected))"
)
NOT_FOUND = "ERROR: Could not find a version that satisfies the requirement uv==0.13.8"
WHEEL = "uv-0.13.8-py3-none-any.whl"


class Recorder:
    def __init__(self, results: Sequence[tuple[int, str]]) -> None:
        self.results = list(results)
        self.commands: list[list[str]] = []
        self.timeouts: list[float] = []
        self.delays: list[float] = []

    def run(self, command: Sequence[str], timeout: float) -> tuple[int, str]:
        self.commands.append(list(command))
        self.timeouts.append(timeout)
        index = min(len(self.commands) - 1, len(self.results) - 1)
        return self.results[index]

    def sleep(self, seconds: float) -> None:
        self.delays.append(seconds)


def invoke(recorder: Recorder, attempts: int = 3) -> int:
    return install_uv.install(attempts=attempts, delay=1.5, run=recorder.run, sleep=recorder.sleep)


def test_first_attempt_success_installs_without_a_retry(capsys: pytest.CaptureFixture[str]) -> None:
    recorder = Recorder([(0, "Successfully installed uv-0.13.8")])
    assert invoke(recorder) == 0
    assert len(recorder.commands) == 1
    assert recorder.delays == []
    assert "uv==0.13.8 installed on attempt 1." in capsys.readouterr().out


def test_truncated_read_retries_and_succeeds(capsys: pytest.CaptureFixture[str]) -> None:
    recorder = Recorder([(1, TRUNCATED), (0, "Successfully installed uv-0.13.8")])
    assert invoke(recorder) == 0
    assert len(recorder.commands) == 2
    assert recorder.delays == [1.5]
    output = capsys.readouterr()
    assert "Attempt 1/3" in output.out
    assert "Attempt 2/3" in output.out
    assert "Truncated download or dropped connection (incompleteread); retrying in 1.5s." in (
        output.out
    )
    assert "installed on attempt 2" in output.out


def test_persistent_truncation_fails_and_names_the_cause(
    capsys: pytest.CaptureFixture[str],
) -> None:
    recorder = Recorder([(1, TRUNCATED)])
    assert invoke(recorder) == 1
    assert len(recorder.commands) == 3
    error = capsys.readouterr().err
    assert "install failed after 3 attempt(s): incompleteread" in error
    assert "truncated download or dropped connection" in error
    assert "::error::uv==0.13.8 install failed after 3 attempts" in error
    assert "network failure, not a repository check" in error


def test_no_retry_delay_is_taken_after_the_last_attempt() -> None:
    recorder = Recorder([(1, TRUNCATED)])
    assert invoke(recorder, attempts=2) == 1
    assert len(recorder.commands) == 2
    assert recorder.delays == [1.5]


def test_non_network_failure_is_not_retried(capsys: pytest.CaptureFixture[str]) -> None:
    recorder = Recorder([(1, NOT_FOUND), (0, "Successfully installed uv-0.13.8")])
    assert invoke(recorder) == 1
    assert len(recorder.commands) == 1
    assert recorder.delays == []
    error = capsys.readouterr().err
    assert "no connection failure in its output; not retrying" in error
    assert error.count("Attempt 1/3") == 0


def test_a_recovered_retry_warning_does_not_hide_a_disk_full_failure() -> None:
    output = (
        "WARNING: Retrying (Retry(total=0)) after connection broken by "
        "'NewConnectionError(Connection refused)'\n"
        "ERROR: Could not install packages due to an OSError: [Errno 28] "
        "No space left on device"
    )
    assert install_uv.transient_marker(output) is None


def test_an_unreachable_index_that_reports_a_resolution_error_still_retries() -> None:
    output = (
        "WARNING: Retrying (Retry(total=0)) after connection broken by "
        "'NewConnectionError(Failed to establish a new connection: [Errno 111] "
        "Connection refused)'\n"
        "ERROR: Could not find a version that satisfies the requirement uv==0.13.8 "
        "(from versions: none)\n"
        "ERROR: No matching distribution found for uv==0.13.8"
    )
    assert install_uv.transient_marker(output) is not None


def test_a_missing_version_without_connection_evidence_is_not_retried() -> None:
    output = (
        "ERROR: Could not find a version that satisfies the requirement uv==0.13.8 "
        "(from versions: none)\n"
        "ERROR: No matching distribution found for uv==0.13.8"
    )
    assert install_uv.transient_marker(output) is None


def test_a_recovered_warning_does_not_hide_a_file_descriptor_failure() -> None:
    output = (
        "WARNING: Retrying (Retry(total=0)) after connection broken by "
        "'NewConnectionError(Connection refused)'\n"
        "ERROR: Could not install packages due to an OSError: "
        "[Errno 24] Too many open files"
    )
    assert install_uv.transient_marker(output) is None


def test_a_recovered_warning_does_not_hide_an_invalid_wheel() -> None:
    output = (
        "WARNING: Retrying (Retry(total=0)) after connection broken by "
        "'NewConnectionError(Connection refused)'\n"
        "ERROR: Wheel 'uv' located at /tmp/uv-0.13.8-py3-none-any.whl is invalid."
    )
    assert install_uv.transient_marker(output) is None


def test_a_negative_delay_is_rejected_without_running_pip(
    capsys: pytest.CaptureFixture[str],
) -> None:
    recorder = Recorder([(0, "")])
    code = install_uv.install(delay=-1, run=recorder.run, sleep=recorder.sleep)
    assert code == 1
    assert recorder.commands == []
    assert "negative retry delay" in capsys.readouterr().err


def test_a_certificate_failure_is_not_a_dropped_connection() -> None:
    output = (
        "WARNING: Retrying (Retry(total=0)) after connection broken by 'SSLError: "
        "CERTIFICATE_VERIFY_FAILED certificate verify failed: unable to get local issuer'\n"
        "ERROR: Could not install packages due to an OSError"
    )
    assert install_uv.transient_marker(output) is None


def test_a_timed_out_attempt_is_retried(capsys: pytest.CaptureFixture[str]) -> None:
    recorder = Recorder([(1, "pip did not finish in 40s and was stopped: timed out"), (0, "ok")])
    assert invoke(recorder) == 0
    assert len(recorder.commands) == 2
    assert "timed out" in capsys.readouterr().out


def test_a_real_slow_command_is_stopped_at_the_deadline() -> None:
    code, output = install_uv.run_command(
        [sys.executable, "-c", "import time; time.sleep(30)"], 0.3
    )
    assert code == 1
    assert "timed out" in output


def test_zero_attempts_is_rejected_without_running_pip(
    capsys: pytest.CaptureFixture[str],
) -> None:
    recorder = Recorder([(0, "")])
    assert invoke(recorder, attempts=0) == 1
    assert recorder.commands == []
    assert "pass at least one" in capsys.readouterr().err


@pytest.mark.parametrize(
    "output",
    [
        pytest.param(TRUNCATED, id="incomplete-read"),
        pytest.param(
            "error: incomplete-download\n\nDownload failed after 6 attempts because not enough "
            "bytes were received (234 bytes/703 bytes)",
            id="pip-incomplete-download",
        ),
        pytest.param("OSError: [Errno 104] Connection reset by peer", id="connection-reset"),
        pytest.param("urllib3.exceptions.ReadTimeoutError: HTTPSConnectionPool", id="read-timeout"),
        pytest.param("Temporary failure in name resolution", id="dns"),
        pytest.param("ERROR: HTTP error 500 while getting uv", id="http-500"),
        pytest.param("ERROR: HTTP error 503 while getting uv", id="http-503"),
        pytest.param("ssl.SSLError: EOF occurred in violation of protocol", id="ssl-eof"),
    ],
)
def test_connection_failures_are_retryable(output: str) -> None:
    assert install_uv.transient_marker(output) is not None


@pytest.mark.parametrize(
    "output",
    [
        pytest.param(NOT_FOUND, id="unknown-version"),
        pytest.param("ERROR: No space left on device", id="disk-full"),
        pytest.param("ERROR: Permission denied", id="permissions"),
        pytest.param("", id="no-output"),
    ],
)
def test_other_failures_are_not_retried(output: str) -> None:
    assert install_uv.transient_marker(output) is None


def test_command_pins_the_release_and_bounds_the_socket_timeout() -> None:
    command = install_uv.install_command("0.13.8", 30, (), python="python")
    assert command == [
        "python",
        "-m",
        "pip",
        "install",
        "--disable-pip-version-check",
        "--timeout",
        "30",
        "uv==0.13.8",
    ]


@pytest.mark.parametrize(("timeout", "socket"), [(5, "5"), (0.5, "1")])
def test_the_socket_timeout_is_capped_below_the_attempt_deadline(
    timeout: float, socket: str
) -> None:
    recorder = Recorder([(0, "ok")])
    assert install_uv.install(timeout=timeout, run=recorder.run, sleep=recorder.sleep) == 0
    assert recorder.commands[0][recorder.commands[0].index("--timeout") + 1] == socket
    assert recorder.timeouts == [timeout]


def test_command_line_rejects_zero_attempts_before_touching_the_network() -> None:
    result = subprocess.run(
        [sys.executable, str(ROOT / "scripts" / "ci" / "install_uv.py"), "--attempts", "0"],
        capture_output=True,
        text=True,
        check=False,
        timeout=60,
    )
    assert result.returncode == 1, result.stdout + result.stderr
    assert "pass at least one" in result.stderr


def workflow_files() -> list[Path]:
    workflows = ROOT / ".github" / "workflows"
    return sorted(workflows.glob("*.yml")) + sorted(workflows.glob("*.yaml"))


def test_no_workflow_pins_uv_outside_the_installer() -> None:
    pin = f"uv=={install_uv.UV_VERSION}"
    allowed = {
        ROOT / ".github/workflows/format-autofix.yml": "the Dependabot fork fallback",
        ROOT / ".devcontainer/Dockerfile": "the devcontainer image build",
    }
    offenders = [
        str(path.relative_to(ROOT))
        for path in [
            *workflow_files(),
            ROOT / ".github/actions/setup-python-tools/action.yml",
            *allowed,
        ]
        if pin in path.read_text(encoding="utf-8") and path not in allowed
    ]
    assert offenders == [], (
        "The pinned uv version belongs in scripts/ci/install_uv.py; these files still pin it: "
        f"{offenders}"
    )
    for path, reason in allowed.items():
        assert pin in path.read_text(encoding="utf-8"), (
            f"The {reason} pin must match the installer's version, so bump both together."
        )


def test_every_uv_bootstrap_uses_the_bounded_installer() -> None:
    sites = [
        path
        for path in [*workflow_files(), ROOT / ".github/actions/setup-python-tools/action.yml"]
        if "python -m pip install" in path.read_text(encoding="utf-8")
    ]
    allowed = {ROOT / ".github/workflows/format-autofix.yml"}
    assert set(sites) <= allowed, (
        "Only the Dependabot fork job may keep a pinned pip fallback, because it checks out a "
        f"fork head that can predate the script. Unexpected sites: {sorted(map(str, sites))}"
    )
    installer_users = [
        path
        for path in [*workflow_files(), ROOT / ".github/actions/setup-python-tools/action.yml"]
        if "install_uv.py" in path.read_text(encoding="utf-8")
    ]
    assert len(installer_users) >= 6, (
        "Every trusted uv bootstrap must call scripts/ci/install_uv.py"
    )


def test_the_composite_action_script_path_resolves_to_a_real_file() -> None:
    action = ROOT / ".github/actions/setup-python-tools/action.yml"
    text = action.read_text(encoding="utf-8")
    match = re.search(r'Join-Path \$env:GITHUB_ACTION_PATH "([^"]+)"', text)
    assert match is not None, "The action must resolve the installer from its own path"
    resolved = (action.parent / match.group(1)).resolve()
    assert resolved == ROOT / "scripts/ci/install_uv.py"
    assert resolved.is_file()


class TruncatingIndex:
    """Serve a minimal wheel through a local index, truncating the first N wheel responses."""

    def __init__(self, wheel: bytes, truncations: int) -> None:
        self.wheel = wheel
        self.truncations = truncations
        self.requests = 0
        self.wheel_requests = 0
        self._server = ThreadingHTTPServer(("127.0.0.1", 0), self._handler())
        self._thread = threading.Thread(target=self._server.serve_forever, daemon=True)

    @property
    def url(self) -> str:
        return f"http://127.0.0.1:{self._server.server_address[1]}/simple"

    def __enter__(self) -> Self:
        self._thread.start()
        return self

    def __exit__(self, *_: object) -> None:
        self._server.shutdown()
        self._server.server_close()
        self._thread.join(timeout=10)

    def _handler(self) -> type[BaseHTTPRequestHandler]:
        owner = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, format: str, *args: object) -> None:  # noqa: A002, ARG002
                return

            def do_GET(self) -> None:
                owner.requests += 1
                if self.path == "/simple/" or self.path == "/simple":
                    self._html('<a href="uv/">uv</a>')
                elif self.path == "/simple/uv/" or self.path == "/simple/uv":
                    self._html(f'<a href="{WHEEL}">{WHEEL}</a>')
                elif self.path == f"/simple/uv/{WHEEL}":
                    self._wheel()
                else:
                    self.send_error(404)

            def _html(self, body: str) -> None:
                payload = f"<html><body>{body}</body></html>".encode()
                self.send_response(200)
                self.send_header("Content-Type", "text/html")
                self.send_header("Content-Length", str(len(payload)))
                self.end_headers()
                self.wfile.write(payload)

            def _wheel(self) -> None:
                owner.wheel_requests += 1
                truncate = owner.wheel_requests <= owner.truncations
                self.send_response(200)
                self.send_header("Content-Type", "application/octet-stream")
                self.send_header("Content-Length", str(len(owner.wheel)))
                self.send_header("Connection", "close")
                self.end_headers()
                payload = owner.wheel[: len(owner.wheel) // 3] if truncate else owner.wheel
                self.wfile.write(payload)
                self.wfile.flush()
                self.close_connection = True

        return Handler


def minimal_wheel() -> bytes:
    files = {
        "uv/__init__.py": b"",
        "uv-0.13.8.dist-info/METADATA": (b"Metadata-Version: 2.1\nName: uv\nVersion: 0.13.8\n"),
        "uv-0.13.8.dist-info/WHEEL": (
            b"Wheel-Version: 1.0\nGenerator: install-uv-test\nRoot-Is-Purelib: true\n"
            b"Tag: py3-none-any\n"
        ),
    }
    record = "".join(f"{name},,\n" for name in files) + "uv-0.13.8.dist-info/RECORD,,\n"
    files["uv-0.13.8.dist-info/RECORD"] = record.encode()
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
        for name, content in files.items():
            archive.writestr(name, content)
    return buffer.getvalue()


def isolated_index_run(index: TruncatingIndex, target: Path, attempts: int, python: str) -> int:
    return install_uv.install(
        attempts=attempts,
        timeout=60,
        delay=0,
        python=python,
        extra=[
            "--target",
            str(target),
            "--no-deps",
            "--index-url",
            index.url,
            "--trusted-host",
            "127.0.0.1",
        ],
    )


@pytest.fixture(scope="module")
def pip_python(tmp_path_factory: pytest.TempPathFactory) -> str:
    """A throwaway interpreter with pip; the installer's own venv may not ship pip."""
    environment = tmp_path_factory.mktemp("pip-environment")
    subprocess.run(
        [sys.executable, "-m", "venv", str(environment)],
        check=False,
        capture_output=True,
        timeout=300,
    )
    python = environment / ("Scripts/python.exe" if sys.platform == "win32" else "bin/python")
    if not python.is_file():
        pytest.skip("The environment cannot create a venv; real-index controls need one.")
    probe = subprocess.run(
        [str(python), "-m", "pip", "--version"], check=False, capture_output=True, timeout=120
    )
    if probe.returncode != 0:
        pytest.skip("The environment cannot create a venv with pip; real-index controls need it.")
    # Older pip reports a clean truncated read as an invalid wheel instead of a connection
    # failure. The fixture exercises the modern downloader; the production classifier still
    # recognises the original IncompleteRead message.
    match = re.search(rb"pip (\d+)\.(\d+)", probe.stdout)
    if match is None or tuple(map(int, match.groups())) < (25, 3):
        pytest.skip("The real-index controls need pip 25.3 or newer for a network failure.")
    return str(python)


def test_a_truncated_response_is_retried_against_a_real_index(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, pip_python: str
) -> None:
    monkeypatch.setenv("PIP_NO_CACHE_DIR", "1")
    with TruncatingIndex(minimal_wheel(), truncations=1) as index:
        assert isolated_index_run(index, tmp_path / "target", attempts=3, python=pip_python) == 0
    assert index.wheel_requests == 2
    assert list((tmp_path / "target").glob("uv-0.13.8.dist-info")) != []


def test_a_permanently_truncated_index_fails_with_the_network_cause(
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
    pip_python: str,
) -> None:
    monkeypatch.setenv("PIP_NO_CACHE_DIR", "1")
    with TruncatingIndex(minimal_wheel(), truncations=1000) as index:
        assert isolated_index_run(index, tmp_path / "target", attempts=3, python=pip_python) == 1
    assert index.wheel_requests >= 3
    error = capsys.readouterr().err
    assert "install failed after 3 attempt(s)" in error
    assert "::error::" in error
