"""Exercise the real rollback journal on an isolated, size-bounded disk image."""

import errno
import os
import select
import subprocess
import sys
from pathlib import Path

FIRST = "first.save"
REMOVED = "removed.save"
NEW = "new.save"
ORIGINAL = ("Original bytes: π".encode(), "Original secondary bytes".encode(), None)
MIXED = ("Replacement bytes: Δ".encode(), None, b"New save")
WORKSPACE = ".wallstop-durable-journal"


def saves(root):
    return tuple((root / name).read_bytes() if (root / name).is_file() else None for name in (FIRST, REMOVED, NEW))


def create_root(volume, name, original=ORIGINAL):
    root = volume / name
    root.mkdir()
    (root / FIRST).write_bytes(original[0])
    (root / REMOVED).write_bytes(original[1])
    return root


def command(binary, root, operation, step):
    return ["dotnet", str(binary), "--journal-worker", str(root), operation, str(step)]


def checkpoint(binary, root, operation, step, *, kill=False):
    with subprocess.Popen(command(binary, root, operation, step), stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, text=True) as worker:
        try:
            if kill:
                if not select.select([worker.stdout], [], [], 15)[0]:
                    raise TimeoutError("Writer did not report a checkpoint")
                line = worker.stdout.readline()
                if line != "ready\n" or worker.poll() is not None:
                    raise RuntimeError(f"Writer missed checkpoint {step}: {line!r}")
                worker.kill()
                worker.communicate(timeout=15)
                return
            stdout, stderr = worker.communicate("\n", timeout=15)
            if worker.returncode or stdout != "ready\n":
                raise RuntimeError(f"Unexpected worker exit {worker.returncode}: {stderr}")
        finally:
            if worker.poll() is None:
                worker.kill()
                worker.wait(timeout=15)


def fill(volume):
    payload = os.urandom(1 << 20)
    pressure = volume / "pressure.bin"
    written = 0
    with pressure.open("xb", buffering=0) as stream:
        for size, attempts in ((1 << 20, 80), (4096, 512)):
            for _ in range(attempts):
                try:
                    written += stream.write(payload[:size])
                    os.fsync(stream)
                except OSError as failure:
                    if failure.errno != errno.ENOSPC:
                        raise
                    break
            else:
                raise RuntimeError("Disposable APFS image never reached ENOSPC")
    stat = os.statvfs(volume)
    print(f"Native APFS ENOSPC after at least {written} pressure bytes; {stat.f_bavail * stat.f_frsize} bytes available", flush=True)
    return pressure


def require_journal_refusal(binary, root, operation, step):
    result = subprocess.run(command(binary, root, operation, step), input="", check=False,
                            capture_output=True, text=True, timeout=20)
    if result.returncode == 0 or "ready" in result.stdout:
        raise RuntimeError(f"Journal accepted {operation} on a full APFS image")
    if not any(condition in result.stderr for condition in ("No space left on device", "OS error 28")):
        raise RuntimeError(f"Journal failed without native disk-full evidence: {result.stderr}")
    print(result.stderr.strip(), flush=True)


def require_image_mount(volume):
    if volume.stat().st_dev == volume.parent.stat().st_dev:
        raise RuntimeError("The pressure target must be a mounted disposable image")
    stat = os.statvfs(volume)
    if not 0 < stat.f_blocks * stat.f_frsize <= 128 * (1 << 20):
        raise RuntimeError("The mounted volume exceeds the disposable test size")


def inspect(binary, volume):
    require_image_mount(volume)
    before_commit = create_root(volume, "original")
    checkpoint(binary, before_commit, "recover", 0)
    pressure = fill(volume)
    require_journal_refusal(binary, before_commit, "write", 9)
    assert saves(before_commit) == ORIGINAL, "a refused write changed the original set"
    pressure.unlink()
    checkpoint(binary, before_commit, "recover", 0)
    assert saves(before_commit) == ORIGINAL, "recovery changed the original set"

    large_original = (os.urandom(8 << 20), os.urandom(8 << 20), None)
    interrupted = create_root(volume, "interrupted", large_original)
    checkpoint(binary, interrupted, "write", 7, kill=True)
    assert saves(interrupted) == MIXED, "writer did not leave the pre-commit checkpoint"
    active = interrupted / WORKSPACE / "active"
    before_images = {p.name: p.read_bytes() for p in active.iterdir() if p.name.endswith(".before")}
    if len(before_images) != 2:
        raise RuntimeError(f"Expected two before-images: {sorted(p.name for p in active.iterdir())}")
    pressure = fill(volume)
    require_journal_refusal(binary, interrupted, "recover", 13)
    assert {name: (active / name).read_bytes() for name in before_images} == before_images
    pressure.unlink()
    checkpoint(binary, interrupted, "recover", 13)
    checkpoint(binary, interrupted, "recover", 13)
    assert saves(interrupted) == large_original, "repeated recovery did not restore the original set"

    for root in (before_commit, interrupted):
        assert not any((root / WORKSPACE / entry).exists() for entry in ("stage", "active", "retired"))
    print("Real APFS write and recovery ENOSPC controls passed; old bytes and cleanup verified", flush=True)


if __name__ == "__main__":
    inspect(Path(sys.argv[1]).resolve(strict=True), Path(sys.argv[2]).resolve(strict=True))
