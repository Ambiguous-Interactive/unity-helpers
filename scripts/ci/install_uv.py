"""Install the pinned uv release, retrying a truncated or dropped download (#1496).

A single partial wheel read reds a whole workflow: the Windows tools job failed at
2026-12-09T07:56:44Z with `IncompleteRead(49152 bytes read, 626333 more expected)` before any
repository check ran. pip saw a body that stopped early and exited 1 without retrying.

This installer runs the same pinned pip command in a bounded loop. It retries only after a
recognised connection failure, logs every attempt, and exits 1 with the network cause named when
the attempts run out, so a persistent gateway failure still fails the job instead of turning
into a pass. A failure that is not a connection problem (a bad version, a permissions error)
fails on the first attempt.
"""

from __future__ import annotations

import argparse
import subprocess
import sys
import time
from collections.abc import Callable, Sequence
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from cli_encoding import configure_output

UV_VERSION = "0.13.8"
DEFAULT_ATTEMPTS = 3
DEFAULT_TIMEOUT_SECONDS = 30
DEFAULT_DELAY_SECONDS = 2.0
LABEL = "[install-uv]"
TRANSIENT_MARKERS = (
    "incompleteread",
    "connection broken",
    "read timed out",
    "readtimeouterror",
    "connection aborted",
    "connection reset",
    "connectionreseterror",
    "remote disconnected",
    "chunkedencodingerror",
    "newconnectionerror",
    "temporary failure in name resolution",
    "connection refused",
    "sslerror",
    "http error 502",
    "http error 503",
    "http error 504",
)
Runner = Callable[[Sequence[str]], tuple[int, str]]


def install_command(version: str, timeout: int, python: str | None = None) -> list[str]:
    return [
        python or sys.executable,
        "-m",
        "pip",
        "install",
        "--disable-pip-version-check",
        "--timeout",
        str(timeout),
        f"uv=={version}",
    ]


def run_command(command: Sequence[str]) -> tuple[int, str]:
    result = subprocess.run(  # noqa: S603 - fixed interpreter and pinned arguments.
        command,
        capture_output=True,
        text=True,
        check=False,
    )
    return result.returncode, result.stdout + result.stderr


def transient_marker(output: str) -> str | None:
    lowered = output.lower()
    for marker in TRANSIENT_MARKERS:
        if marker in lowered:
            return marker
    return None


def install(
    *,
    version: str = UV_VERSION,
    attempts: int = DEFAULT_ATTEMPTS,
    timeout: int = DEFAULT_TIMEOUT_SECONDS,
    delay: float = DEFAULT_DELAY_SECONDS,
    run: Runner = run_command,
    sleep: Callable[[float], None] = time.sleep,
    python: str | None = None,
) -> int:
    if attempts < 1:
        print(f"{LABEL} {attempts} attempt(s) cannot succeed; pass at least one.", file=sys.stderr)
        return 1
    command = install_command(version, timeout, python)
    marker = ""
    for attempt in range(1, attempts + 1):
        print(f"{LABEL} Attempt {attempt}/{attempts}: {' '.join(command)}", flush=True)
        code, output = run(command)
        if output.strip():
            print(output.rstrip(), flush=True)
        if code == 0:
            print(f"{LABEL} uv=={version} installed on attempt {attempt}.", flush=True)
            return 0
        found = transient_marker(output)
        if found is None:
            print(
                f"{LABEL} ERROR: uv=={version} install failed on attempt {attempt} with exit "
                f"{code} and no connection failure in its output; not retrying.",
                file=sys.stderr,
            )
            return 1
        marker = found
        if attempt < attempts:
            print(
                f"{LABEL} Truncated download or dropped connection ({found}); "
                f"retrying in {delay:g}s.",
                flush=True,
            )
            sleep(delay)
    print(
        f"{LABEL} ERROR: uv=={version} install failed after {attempts} attempt(s): {marker} "
        "(truncated download or dropped connection).",
        file=sys.stderr,
    )
    print(
        f"::error::uv=={version} install failed after {attempts} attempts; the download was "
        f"truncated or the connection dropped ({marker}). This is a network failure, not a "
        "repository check.",
        file=sys.stderr,
    )
    return 1


def main(argv: list[str] | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", default=UV_VERSION, help="Pinned uv release to install.")
    parser.add_argument("--attempts", type=int, default=DEFAULT_ATTEMPTS)
    parser.add_argument("--timeout", type=int, default=DEFAULT_TIMEOUT_SECONDS)
    parser.add_argument("--delay", type=float, default=DEFAULT_DELAY_SECONDS)
    arguments = parser.parse_args(argv)
    return install(
        version=arguments.version,
        attempts=arguments.attempts,
        timeout=arguments.timeout,
        delay=arguments.delay,
    )


if __name__ == "__main__":
    raise SystemExit(main())
