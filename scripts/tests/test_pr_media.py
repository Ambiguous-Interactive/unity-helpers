"""Check pull request media with built files, and post it to a local remote."""

from __future__ import annotations

import shutil
import struct
import subprocess
import sys
import zlib
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import pr_media as media

REPOSITORY = "https://github.com/example/project"
NAMED_REPOSITORY = "https://github.com/example/named"


def png_chunk(kind: bytes, payload: bytes) -> bytes:
    checksum = struct.pack(">I", zlib.crc32(kind + payload))
    return struct.pack(">I", len(payload)) + kind + payload + checksum


def png(
    width: int = 1, extra: bytes = b"", pixels: bytes | None = None, packed: bytes | None = None
) -> bytes:
    header = struct.pack(">IIBBBBB", width, 1, 8, 0, 0, 0, 0)
    if packed is None:
        packed = zlib.compress(bytes(1 + width) if pixels is None else pixels)
    return (
        media.PNG_SIGNATURE
        + png_chunk(b"IHDR", header)
        + extra
        + png_chunk(b"IDAT", packed)
        + png_chunk(b"IEND", b"")
    )


GIF_IMAGE = (
    b"\x2c" + struct.pack("<HHHH", 0, 0, 1, 1) + b"\x80" + bytes(6) + b"\x02\x02\x44\x01\x00"
)


def gif(hundredths: list[int], loops: int | None = 0) -> bytes:
    frames = b"".join(
        b"\x21\xf9\x04\x00" + struct.pack("<H", delay) + b"\x00\x00" + GIF_IMAGE
        for delay in hundredths
    )
    screen = struct.pack("<HH", 1, 1) + b"\x81\x00\x00" + bytes(12)
    if loops is not None:
        screen += b"\x21\xff\x0bNETSCAPE2.0\x03\x01" + struct.pack("<H", loops) + b"\x00"
    return b"GIF89a" + screen + frames + b"\x3b"


def webp_chunk(kind: bytes, payload: bytes) -> bytes:
    return kind + struct.pack("<I", len(payload)) + payload + bytes(len(payload) & 1)


def webp(milliseconds: list[int], width: int = 1, loops: int = 0) -> bytes:
    canvas = bytes(4) + (width - 1).to_bytes(3, "little") + bytes(3)
    frames = b"".join(
        webp_chunk(b"ANMF", bytes(12) + duration.to_bytes(3, "little") + b"\x00VP8L" + bytes(5))
        for duration in milliseconds
    )
    animation = webp_chunk(b"ANIM", bytes(4) + struct.pack("<H", loops))
    body = b"WEBP" + webp_chunk(b"VP8X", canvas) + animation + frames
    return b"RIFF" + struct.pack("<I", len(body)) + body


def write(folder: Path, name: str, data: bytes) -> Path:
    path = folder / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    return path


@pytest.mark.parametrize(
    ("name", "data", "speed"),
    [
        ("still.png", png(), "a still"),
        ("fifty.gif", gif([2] * 30), "30 frames at 50 fps"),
        ("sixty.webp", webp([17] * 30), "30 frames at 59 fps"),
        ("mixed-rounding.webp", webp([16, 17, 17] * 10), "30 frames at 60 fps"),
        ("slowest.webp", webp([22] * 30), "30 frames at 45 fps"),
        ("paused-ends.gif", gif([100, *[2] * 30, 160]), "32 frames at 50 fps"),
        ("short-move.webp", webp([500, *[17] * 8, 500]), "10 frames at 59 fps"),
        ("short-stop.webp", webp([*[17] * 8, 153, *[17] * 8]), "17 frames at 59 fps"),
        ("equal-neighbors.webp", webp([17, 17, 17, 17, 34] * 6), "30 frames at 49 fps"),
        ("SHOUT.PNG", png(), "a still"),
    ],
)
def test_accepts_stills_and_fast_clips(
    name: str,
    data: bytes,
    speed: str,
    tmp_path: Path,
    capsys: pytest.CaptureFixture[str],
) -> None:
    assert media.main(["check", str(write(tmp_path, name, data))]) == 0
    assert capsys.readouterr().out == f"{name}: {len(data):,} bytes, {speed}\n"


@pytest.mark.parametrize(
    ("name", "data", "reason"),
    [
        ("thirty.gif", gif([3] * 30), "plays at 33 fps"),
        ("just-slow.webp", webp([23] * 30), "plays at 43 fps"),
        ("throttled.gif", gif([1] * 30), "browsers slow down frames of 10 ms or less"),
        (
            "one-throttled.webp",
            webp([17] * 30 + [10]),
            "browsers slow down frames of 10 ms or less",
        ),
        ("untimed.webp", webp([0] * 30), "browsers slow down frames of 10 ms or less"),
        ("uneven.webp", webp([17, 17, 40] * 10), "plays at 41 fps"),
        ("half-speed.webp", webp([*[17, 51] * 10, 17]), "plays at 30 fps"),
        ("slideshow.webp", webp([17, 17, 1003]), "hardly moves"),
        ("many-stops.webp", webp([17, 250] * 10), "hardly moves"),
        ("stutter.webp", webp([17, 17, 100] * 10), "hardly moves"),
        ("one-frame.webp", webp([17]), "use a PNG for a side that does not move"),
        ("one-frame.gif", gif([2]), "use a PNG for a side that does not move"),
        ("untimed-frame.gif", gif([2] * 30)[:-1] + GIF_IMAGE + b"\x3b", "browsers slow down"),
        ("plays-once.gif", gif([2] * 30, loops=None), "endless loop"),
        ("plays-twice.gif", gif([2] * 30, loops=2), "endless loop"),
        ("plays-once.webp", webp([17] * 30, loops=1), "endless loop"),
        ("long.webp", webp([17] * 600), "over 10 seconds"),
        ("still.webp", webp([17] * 30).replace(b"VP8X", b"VP8L"), "use a PNG for a still"),
        ("no-width.png", png(width=0), "holds no image"),
        ("few-pixels.png", png(pixels=b"\x00"), "is damaged"),
        ("garbage.png", png(packed=b"garbage"), "is damaged"),
        ("moving.png", png(extra=png_chunk(b"acTL", bytes(8))), "the PNG moves"),
        ("cut.png", png()[:-6], "ends early"),
        ("cut.gif", gif([2] * 3)[:-4], "ends early"),
        ("cut.webp", webp([17] * 30)[:200], "ends early"),
        ("damaged.png", png().replace(b"IDAT", b"IDAX"), "is damaged"),
        ("damaged.gif", gif([2] * 3)[:-1] + b"\x00", "is damaged"),
        ("empty.png", b"", "is not the PNG"),
        ("wrong-type.png", gif([2] * 30), "is not the PNG"),
        ("photo.jpg", b"\xff\xd8\xff", "is not the PNG"),
        (
            "large.png",
            png(extra=png_chunk(b"tEXt", bytes(media.MAXIMUM_BYTES))),
            "is over",
        ),
        ("has space.png", png(), "use only letters"),
    ],
)
def test_refuses_media_that_would_mislead(
    name: str,
    data: bytes,
    reason: str,
    tmp_path: Path,
    capsys: pytest.CaptureFixture[str],
) -> None:
    path = write(tmp_path, name, data)
    assert media.main(["check", str(path)]) == 1
    captured = capsys.readouterr()
    assert captured.out == ""
    assert reason in captured.err
    assert str(path) in captured.err


def test_reports_every_bad_file_at_once(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    slow = write(tmp_path, "slow.gif", gif([5] * 30))
    missing = tmp_path / "missing.png"
    assert media.main(["check", str(slow), str(missing)]) == 1
    error = capsys.readouterr().err
    assert str(slow) in error
    assert str(missing) in error


@pytest.mark.parametrize(
    "url",
    [
        f"{REPOSITORY}.git",
        REPOSITORY,
        "git@github.com:example/project.git",
        "ssh://git@github.com/example/project.git",
    ],
)
def test_reads_the_repository_from_the_remote(url: str) -> None:
    assert media.repository_of(url) == "example/project"


@pytest.mark.parametrize("url", ["../remote.git", "https://example.com/example/project.git"])
def test_refuses_a_remote_that_cannot_serve_links(url: str) -> None:
    with pytest.raises(media.MediaError, match="not a GitHub repository"):
        media.repository_of(url)


@pytest.fixture(autouse=True)
def no_caller_folder(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("INIT_CWD", raising=False)


@pytest.fixture
def project(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> Path:
    """Make a repository whose GitHub remote is really a local folder."""
    for key, value in (("NAME", "test"), ("EMAIL", "test@example.invalid")):
        monkeypatch.setenv(f"GIT_AUTHOR_{key}", value)
        monkeypatch.setenv(f"GIT_COMMITTER_{key}", value)
    for scope in ("GLOBAL", "SYSTEM"):
        monkeypatch.setenv(f"GIT_CONFIG_{scope}", str(write(tmp_path, scope, b"")))
    remote = tmp_path / "remote.git"
    root = tmp_path / "project"
    root.mkdir()
    git(tmp_path, "init", "--quiet", "--bare", str(remote))
    git(root, "init", "--quiet")
    git(root, "remote", "add", "origin", f"{REPOSITORY}.git")
    git(root, "config", f"url.{remote.as_uri()}.insteadOf", f"{REPOSITORY}.git")
    write(root, "source.txt", b"source\n")
    git(root, "add", "source.txt")
    git(root, "commit", "--quiet", "-m", "Add source")
    return root


def git(root: Path, *arguments: str) -> str:
    executable = shutil.which("git")
    assert executable is not None
    result = subprocess.run(
        [executable, "-C", str(root), *arguments],
        check=True,
        capture_output=True,
        text=True,
    )
    return result.stdout.strip()


def posted(root: Path, commit: str) -> list[str]:
    return git(root.parent / "remote.git", "ls-tree", "-r", "--name-only", commit).splitlines()


def test_posts_a_table_that_later_posts_cannot_change(project: Path, tmp_path: Path) -> None:
    before = write(tmp_path, "before.png", png(width=200))
    after = write(tmp_path, "after.webp", webp([17] * 30, width=900))
    remote = tmp_path / "remote.git"

    first = media.post(project, "origin", "drag", [["Drag X", str(before), str(after)]])
    commit = git(remote, "rev-parse", media.BRANCH)
    folder = f"{REPOSITORY}/blob/{commit}/drag"
    before_cell = f'<img width="200" alt="Before: Drag X" src="{folder}/before.png?raw=true">'
    after_cell = f'<img width="340" alt="After: Drag X" src="{folder}/after.webp?raw=true">'
    assert first.splitlines() == [
        "|     | Before | After |",
        "| --- | ------ | ----- |",
        f"| Drag X | {before_cell} | {after_cell} |",
    ]
    assert posted(project, commit) == [
        "README.md",
        "drag/after.webp",
        "drag/before.png",
    ]
    blob = git(remote, "rev-parse", f"{commit}:drag/before.png")
    assert blob == git(project, "hash-object", "--no-filters", str(before))

    second = media.post(project, "origin", "list", [["New list", media.NOTHING, str(after)]])
    latest = git(remote, "rev-parse", media.BRANCH)
    assert "| New list | Not available | <img" in second
    assert git(remote, "rev-parse", f"{latest}^") == commit
    assert posted(project, latest) == [*posted(project, commit), "list/after.webp"]


def test_posting_leaves_the_checkout_alone(project: Path, tmp_path: Path) -> None:
    write(project, "staged.txt", b"staged\n")
    git(project, "add", "staged.txt")
    write(project, "source.txt", b"edited\n")
    state = git(project, "status", "--porcelain"), git(project, "rev-parse", "HEAD")

    after = write(tmp_path, "after.png", png())
    media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])

    assert (
        git(project, "status", "--porcelain"),
        git(project, "rev-parse", "HEAD"),
    ) == state
    assert git(project, "branch", "--list", media.BRANCH) == ""


def test_ignores_an_index_the_caller_uses(
    project: Path, tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    index = tmp_path / "other-index"
    after = write(tmp_path, "after.png", png())
    monkeypatch.setenv("GIT_INDEX_FILE", str(index))

    media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])

    assert not index.exists()


def test_keeps_pictures_that_someone_else_posts_meanwhile(
    project: Path,
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    after = write(tmp_path, "after.png", png())
    media.post(project, "origin", "first", [["Label", media.NOTHING, str(after)]])
    remote = tmp_path / "remote.git"
    run = media.Git.run

    def run_after_a_rival(
        self: media.Git, *arguments: str, data: bytes | None = None, index: Path | None = None
    ) -> str:
        if arguments[0] == "push":
            tip = git(remote, "rev-parse", media.BRANCH)
            tree = git(remote, "rev-parse", f"{tip}^{{tree}}")
            rival = git(remote, "commit-tree", tree, "-p", tip, "-m", "Rival")
            git(remote, "update-ref", f"refs/heads/{media.BRANCH}", rival)
        return run(self, *arguments, data=data, index=index)

    monkeypatch.setattr(media.Git, "run", run_after_a_rival)
    arguments = ["post", "--topic", "second", "--row", "Label", media.NOTHING, str(after)]
    assert media.main(arguments, root=project) == 1

    assert "run the command again" in capsys.readouterr().err
    assert git(remote, "log", "-1", "--format=%s", media.BRANCH) == "Rival"


def test_shows_what_git_says_about_a_branch_it_cannot_write(project: Path, tmp_path: Path) -> None:
    commit = git(project, "rev-parse", "HEAD")
    remote = (tmp_path / "remote.git").as_uri()
    git(project, "push", "--quiet", remote, f"{commit}:refs/heads/{media.BRANCH}/other")
    after = write(tmp_path, "after.png", png())
    with pytest.raises(media.MediaError, match=r"run the command again\n(.*\n)*.*cannot lock ref"):
        media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])


def test_links_the_repository_that_receives_the_push(project: Path, tmp_path: Path) -> None:
    fork = "https://github.com/someone/fork"
    git(project, "config", "remote.origin.pushurl", fork)
    git(project, "config", "--add", f"url.{(tmp_path / 'remote.git').as_uri()}.insteadOf", fork)
    after = write(tmp_path, "after.png", png())

    assert f'src="{fork}/blob/' in media.post(
        project, "origin", "topic", [["Label", media.NOTHING, str(after)]]
    )


@pytest.mark.parametrize(
    ("folder", "linked"),
    [
        ("missing.git", REPOSITORY),
        ("without-the-new-commit.git", REPOSITORY),
        ("remote.git", NAMED_REPOSITORY),
    ],
)
def test_links_the_named_repository_only_when_it_has_the_commit(
    folder: str, linked: str, project: Path, tmp_path: Path
) -> None:
    write(
        project,
        "package.json",
        b'{"repository": {"url": "git+%s.git"}}' % NAMED_REPOSITORY.encode(),
    )
    after = write(tmp_path, "after.png", png())
    row = [["Label", media.NOTHING, str(after)]]
    local = (tmp_path / folder).as_uri()
    git(project, "config", "--add", f"url.{local}.insteadOf", NAMED_REPOSITORY)
    media.post(project, "origin", "first", row)
    git(tmp_path, "clone", "--quiet", "--bare", "remote.git", "without-the-new-commit.git")

    assert f'src="{linked}/blob/' in media.post(project, "origin", "second", row)


def test_accepts_a_url_and_a_label_with_quotes(project: Path, tmp_path: Path) -> None:
    after = write(tmp_path, "after.png", png())
    row = [['Press "Go" & wait', media.NOTHING, str(after)]]
    text = media.post(project, f"{REPOSITORY}.git", "topic", row)
    assert 'alt="After: Press &quot;Go&quot; &amp; wait"' in text


@pytest.mark.parametrize(
    ("remote", "urls", "reason"),
    [
        ("missing", [], "there is no remote named missing"),
        ("several", [REPOSITORY, "https://github.com/example/other"], "several places"),
    ],
)
def test_refuses_an_unclear_remote(
    remote: str, urls: list[str], reason: str, project: Path, tmp_path: Path
) -> None:
    for url in urls:
        git(project, "config", "--add", f"remote.{remote}.url", url)
    after = write(tmp_path, "after.png", png())
    with pytest.raises(media.MediaError, match=reason):
        media.post(project, remote, "topic", [["Label", media.NOTHING, str(after)]])


def test_explains_a_push_that_waits(
    project: Path, tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    run = media.Git.run

    def run_with_a_slow_push(
        self: media.Git, *arguments: str, data: bytes | None = None, index: Path | None = None
    ) -> str:
        if arguments[0] == "push":
            monkeypatch.setattr(media, "NETWORK_SECONDS", 0)
        return run(self, *arguments, data=data, index=index)

    monkeypatch.setattr(media.Git, "run", run_with_a_slow_push)
    after = write(tmp_path, "after.png", png())
    with pytest.raises(media.MediaError, match=r"git push did not finish .* SSH URL"):
        media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])


def test_reads_files_from_the_folder_that_ran_npm(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    write(tmp_path, "none", b"")
    write(tmp_path, "still.png", png())
    monkeypatch.setenv("INIT_CWD", str(tmp_path))
    assert media.main(["check", "still.png"]) == 0
    assert media.main(["post", "--topic", "t", "--row", "Label", "none", "./none"]) == 1
    assert "is not the PNG" in capsys.readouterr().err


@pytest.mark.parametrize(
    ("topic", "label", "before", "after", "reason"),
    [
        ("../topic", "Label", "a/one.png", "b/two.png", "in the topic"),
        ("README.md", "Label", "a/one.png", "b/two.png", "in the topic"),
        ("topic", "One | two", "a/one.png", "b/two.png", "plain words"),
        ("topic", " ", "a/one.png", "b/two.png", "plain words"),
        ("topic", "Label", "a/one.png", "b/one.png", "share a name"),
        ("topic", "Label", "a/one.png", "none", "needs an AFTER file"),
        ("topic", "Label", "a/one.png", "b/slow.gif", "plays at 20 fps"),
    ],
)
def test_posts_nothing_when_one_part_is_wrong(
    topic: str,
    label: str,
    before: str,
    after: str,
    reason: str,
    project: Path,
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    capsys: pytest.CaptureFixture[str],
) -> None:
    monkeypatch.chdir(tmp_path)
    for name in ("a/one.png", "b/one.png", "b/two.png"):
        write(tmp_path, name, png())
    write(tmp_path, "b/slow.gif", gif([5] * 30))

    arguments = ["post", "--topic", topic, "--row", label, before, after]
    assert media.main(arguments, root=project) == 1

    captured = capsys.readouterr()
    assert captured.out == ""
    assert reason in captured.err
    assert git(tmp_path / "remote.git", "branch", "--list") == ""


def test_explains_a_failed_push(
    project: Path,
    tmp_path: Path,
    capsys: pytest.CaptureFixture[str],
) -> None:
    shutil.rmtree(tmp_path / "remote.git")
    after = write(tmp_path, "after.png", png())
    arguments = [
        "post",
        "--topic",
        "topic",
        "--row",
        "Label",
        media.NOTHING,
        str(after),
    ]
    assert media.main(arguments, root=project) == 1
    assert "git ls-remote failed" in capsys.readouterr().err
