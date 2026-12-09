"""Controls for the bounded pinned-uv installer (#1496)."""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path
from typing import TYPE_CHECKING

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
INSTALL_SITES = (
    ".github/actions/setup-python-tools/action.yml",
    ".github/workflows/deploy-pages.yml",
    ".github/workflows/format-autofix.yml",
    ".github/workflows/local-gates.yml",
    ".github/workflows/random-quality.yml",
    ".github/workflows/validate-docs.yml",
)


class Recorder:
    def __init__(self, results: Sequence[tuple[int, str]]) -> None:
        self.results = list(results)
        self.commands: list[list[str]] = []
        self.delays: list[float] = []

    def run(self, command: Sequence[str]) -> tuple[int, str]:
        self.commands.append(list(command))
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
        pytest.param("OSError: [Errno 104] Connection reset by peer", id="connection-reset"),
        pytest.param("urllib3.exceptions.ReadTimeoutError: HTTPSConnectionPool", id="read-timeout"),
        pytest.param("Temporary failure in name resolution", id="dns"),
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
    command = install_uv.install_command("0.13.8", 30, python="python")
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


@pytest.mark.parametrize("relative", INSTALL_SITES)
def test_every_install_site_uses_the_bounded_installer(relative: str) -> None:
    text = (ROOT / relative).read_text(encoding="utf-8")
    assert "install_uv.py" in text, f"{relative} must install uv through scripts/ci/install_uv.py"
    assert "pip install --disable-pip-version-check uv==" not in text, (
        f"{relative} still runs a bare pip install that a truncated read can red"
    )


def test_the_composite_action_finds_the_repository_from_its_own_path() -> None:
    text = (ROOT / INSTALL_SITES[0]).read_text(encoding="utf-8")
    assert "GITHUB_ACTION_PATH" in text, (
        "The action is also loaded from a nested checkout (./main/...), so it must resolve the "
        "repository from its own path instead of the workspace root."
    )
