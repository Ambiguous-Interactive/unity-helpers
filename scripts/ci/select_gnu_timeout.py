"""Provide GNU timeout for process-group controls on hosted Ubuntu contract runners."""

from __future__ import annotations

import os
import subprocess
import sys
from pathlib import Path


def verified_version(executable: str) -> str | None:
    """A version banner alone also accepts GNU true, which never launches the child."""
    try:
        version = subprocess.run(  # noqa: S603 - probe a runner tool without a shell.
            [executable, "--version"], capture_output=True, timeout=5, check=True
        ).stdout.partition(b"\n")[0]
        if b"(GNU coreutils)" not in version:
            return None
        probe = subprocess.run(  # noqa: S603 - fixed child and arguments.
            [
                executable,
                "--signal=TERM",
                "--kill-after=1s",
                "2s",
                "/bin/sh",
                "-c",
                "echo ready; exit 42",
            ],
            capture_output=True,
            timeout=5,
            check=False,
        )
    except (OSError, subprocess.SubprocessError):
        return None
    if probe.returncode != 42 or probe.stdout != b"ready\n":
        return None
    return version.decode(errors="replace")


def install_package() -> None:
    # Let the Ubuntu service manager bound each process tree independently of both
    # rejected timeout commands. --wait propagates apt's exit status.
    apt = [
        "sudo",
        "-n",
        "/usr/bin/systemd-run",
        "--quiet",
        "--wait",
        "--pipe",
        "--collect",
        "--property=RuntimeMaxSec=60s",
        "--property=TimeoutStopSec=5s",
        "/usr/bin/apt-get",
        "-o",
        "Dir::Etc::sourcelist=/etc/apt/sources.list.d/ubuntu.sources",
        "-o",
        "Dir::Etc::sourceparts=-",
        "-o",
        "APT::Get::List-Cleanup=false",
    ]
    for arguments in (
        ["update", "-qq", "--error-on=any"],
        ["install", "-y", "--no-install-recommends", "gnu-coreutils"],
    ):
        subprocess.run([*apt, *arguments], check=True, timeout=75)  # noqa: S603 - fixed argv.


def packaged_timeout() -> Path | None:
    # A broken command earlier on PATH must not hide Ubuntu's working copy.
    for entry in dict.fromkeys(os.get_exec_path()):
        candidate = Path(entry) / "gnutimeout"
        if candidate.is_absolute() and candidate.is_file() and verified_version(str(candidate)):
            return candidate
    return None


def select_timeout() -> str:
    if version := verified_version("timeout"):
        return version

    # Each line of GITHUB_PATH must describe one absolute search directory.
    temp = os.environ.get("RUNNER_TEMP", "")
    if not Path(temp).is_absolute() or any(c in temp for c in (os.pathsep, "\n", "\r")):
        raise RuntimeError("RUNNER_TEMP must be an absolute, single PATH entry")
    packaged = packaged_timeout()
    if packaged is None:
        install_package()
        packaged = packaged_timeout()
        if packaged is None:
            raise RuntimeError("gnu-coreutils did not supply a working gnutimeout")
    directory = Path(temp) / "unity-helpers-gnu-tools"
    directory.mkdir(exist_ok=True)
    link = directory / "timeout"
    link.symlink_to(packaged)
    version = verified_version(str(link))
    if not version:
        raise RuntimeError("GNU coreutils timeout is required for process-group controls")
    with Path(os.environ["GITHUB_PATH"]).open("a", encoding="utf-8") as output:
        print(directory, file=output)
    return version


def main() -> int:
    try:
        print(select_timeout())
    except (OSError, RuntimeError, subprocess.SubprocessError) as error:
        print(f"Cannot select GNU timeout: {error}", file=sys.stderr)
        return error.returncode if isinstance(error, subprocess.CalledProcessError) else 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
