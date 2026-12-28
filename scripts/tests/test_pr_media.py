"""Check pull request media with built files, and post it to a local remote."""

from __future__ import annotations

import io
import re
import shutil
import struct
import subprocess
import sys
import zlib
from pathlib import Path
from typing import cast

import pytest
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import pr_media as media
from push_validation import child_environment

REPOSITORY = "https://github.com/example/project"
NAMED_REPOSITORY = "https://github.com/example/named"


def pictures(count: int, width: int = 8) -> list[Image.Image]:
    """Every picture differs, because an encoder joins equal neighbors into one frame."""
    return [Image.new("RGB", (width, 8), (index * 37 % 256, 90, 90)) for index in range(count)]


def png(width: int = 8) -> bytes:
    stream = io.BytesIO()
    pictures(1, width)[0].save(stream, "PNG")
    return stream.getvalue()


def clip(kind: str, milliseconds: list[int], loops: int | None, width: int = 8) -> bytes:
    stream = io.BytesIO()
    first, *others = pictures(len(milliseconds), width)
    options: dict[str, int] = {} if loops is None else {"loop": loops}
    first.save(
        stream,
        kind,
        save_all=True,
        append_images=others,
        duration=milliseconds if others else milliseconds[0],
        lossless=True,
        **options,
    )
    return stream.getvalue()


def gif(hundredths: list[int], loops: int | None = 0) -> bytes:
    return clip("GIF", [10 * delay for delay in hundredths], loops)


def webp(milliseconds: list[int], width: int = 8, loops: int = 0) -> bytes:
    return clip("WEBP", milliseconds, loops, width)


def chunk(kind: bytes, payload: bytes) -> bytes:
    checksum = struct.pack(">I", zlib.crc32(kind + payload))
    return struct.pack(">I", len(payload)) + kind + payload + checksum


def raw_png(width: int, height: int, packed: bytes) -> bytes:
    header = struct.pack(">IIBBBBB", width, height, 8, 0, 0, 0, 0)
    return (
        b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", packed) + chunk(b"IEND", b"")
    )


def repeated_gif(times: int) -> bytes:
    """Store each picture several times, as a converter does that raises the frame rate."""
    data = gif([2] * 24)
    header, *frames = data[:-1].split(b"\x21\xf9\x04")
    assert len(frames) == 24
    kept = [frame for frame in frames[::times] for _ in range(times)]
    return header + b"".join(b"\x21\xf9\x04" + frame for frame in kept) + b";"


def growing_gif() -> bytes:
    """Place the second of two frames far outside the picture that the file starts with."""
    data = bytearray(gif([2, 2]))
    frame = data.rindex(b"\x2c\0\0\0\0")
    data[frame + 1 : frame + 5] = struct.pack("<HH", 5000, 5000)
    return bytes(data)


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
        ("short-stop.webp", webp([*[17] * 8, 300, *[17] * 8]), "17 frames at 59 fps"),
        ("equal-neighbors.webp", webp([17, 17, 17, 17, 34] * 6), "30 frames at 50 fps"),
        ("result.webp", webp([500, *[17] * 9, 500, 600, 700]), "13 frames at 59 fps"),
        ("release.webp", webp([500, *[17] * 9, 500, 100, 700]), "13 frames at 59 fps"),
        ("fade.webp", webp([500, *[17] * 9, 500, 17, 17, 700]), "14 frames at 59 fps"),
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
        ("almost.webp", webp([17, *[22] * 6, 23, 23, 17]), "plays at 44 fps"),
        ("uneven.webp", webp([17, 17, 40] * 10), "plays at 40 fps"),
        ("half-speed.webp", webp([*[17, 51] * 10, 17]), "plays at 28 fps"),
        ("throttled.gif", gif([1] * 30), "browsers slow down frames of 10 ms or less"),
        ("one-throttled.webp", webp([*[17] * 30, 10]), "browsers slow down frames"),
        ("untimed.webp", webp([0] * 30), "browsers slow down frames"),
        ("untimed-frame.gif", gif([*[2] * 30, 0]), "browsers slow down frames"),
        ("slideshow.webp", webp([17, 17, 1003]), "hardly moves"),
        ("many-stops.webp", webp([17, 300] * 10), "hardly moves"),
        ("quick-stop.webp", webp([*[17] * 8, 299, *[17] * 8]), "plays at 27 fps"),
        ("slow-middle.webp", webp([*[17] * 30, *[100] * 5, *[17] * 5]), "plays at 35 fps"),
        ("slideshow-inside.webp", webp([*[17] * 8, *[400] * 5, *[17] * 8]), "too many stops"),
        ("slow-end.webp", webp([*[17] * 30, 500, *[40] * 6]), "plays at 25 fps"),
        ("short-moves.webp", webp([17, *[*[17] * 4, 300] * 5, 17]), "hardly moves"),
        ("doubled.gif", repeated_gif(2), "plays at 25 fps"),
        ("frozen.gif", repeated_gif(24), "hardly moves"),
        ("stutter.webp", webp([17, 17, 100] * 10), "plays at 22 fps"),
        ("one-frame.webp", webp([17]), "use a PNG for a side that does not move"),
        ("one-frame.gif", gif([2]), "use a PNG for a side that does not move"),
        ("plays-once.gif", gif([2] * 30, loops=None), "endless loop"),
        ("plays-twice.gif", gif([2] * 30, loops=2), "endless loop"),
        ("plays-once.webp", webp([17] * 30, loops=1), "endless loop"),
        ("long.webp", webp([17] * 600), "over 10 seconds"),
        ("moving.png", clip("PNG", [20] * 30, 0), "the PNG moves"),
        ("cut.png", png()[:-30], "is damaged"),
        ("bad-sum.png", png()[:-16] + bytes(4) + png()[-12:], "is damaged"),
        ("damaged.png", png().replace(b"IDAT", b"IDAX"), "is damaged"),
        ("damaged.webp", webp([17] * 30).replace(b"VP8L", b"VP8X"), "is damaged"),
        ("garbage.png", raw_png(8, 8, b"garbage"), "is damaged"),
        ("few-pixels.png", raw_png(8, 8, zlib.compress(b"\0")), "is damaged"),
        ("no-width.png", raw_png(0, 8, zlib.compress(b"\0")), "is damaged"),
        ("many-pixels.png", raw_png(5000, 5000, zlib.compress(b"\0")), "over 16,000,000 pixels"),
        ("huge.png", raw_png(2**31 - 1, 2**31 - 1, zlib.compress(b"\0")), "is damaged"),
        ("growing.gif", growing_gif(), "over 16,000,000 pixels"),
        ("many-frames.webp", webp([11] * 1000), "over 10 seconds"),
        ("empty.png", b"", "is damaged"),
        ("wrong-type.png", gif([2] * 30), "is not a PNG"),
        ("photo.jpg", b"\xff\xd8\xff", "use a PNG, WebP or GIF"),
        ("large.png", png() + bytes(media.MAXIMUM_BYTES), "is over"),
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


@pytest.mark.parametrize(
    ("kind", "data"),
    [("png", png()), ("gif", gif([2] * 12)), ("webp", webp([17] * 12))],
    ids=["png", "gif", "webp"],
)
def test_refuses_a_file_that_was_cut_short(tmp_path: Path, kind: str, data: bytes) -> None:
    path = write(tmp_path, f"whole.{kind}", data)
    media.read_media(path)
    for length in range(len(data)):
        path.write_bytes(data[:length])
        with pytest.raises(media.MediaError):
            media.read_media(path)


def test_refuses_a_clip_with_too_many_pixels(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    path = write(tmp_path, "clip.webp", webp([17] * 30))
    monkeypatch.setattr(media, "MAXIMUM_CLIP_PIXELS", 30 * 64)
    media.read_media(path)
    monkeypatch.setattr(media, "MAXIMUM_CLIP_PIXELS", 30 * 64 - 1)
    with pytest.raises(media.MediaError, match="too many pixels"):
        media.read_media(path)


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
    with pytest.raises(media.MediaError, match="not a plain GitHub address"):
        media.repository_of(url)


@pytest.fixture(autouse=True)
def no_caller_folder(monkeypatch: pytest.MonkeyPatch) -> None:
    monkeypatch.delenv("INIT_CWD", raising=False)


def hosted(tmp_path: Path, name: str = "example/project") -> Path:
    return tmp_path / "github" / f"{name}.git"


@pytest.fixture
def project(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> Path:
    """Make a repository whose GitHub remote is really a local folder."""
    for key, value in (("NAME", "test"), ("EMAIL", "test@example.invalid")):
        monkeypatch.setenv(f"GIT_AUTHOR_{key}", value)
        monkeypatch.setenv(f"GIT_COMMITTER_{key}", value)
    for scope in ("GLOBAL", "SYSTEM"):
        monkeypatch.setenv(f"GIT_CONFIG_{scope}", str(write(tmp_path, scope, b"")))
    monkeypatch.setenv("GIT_ALLOW_PROTOCOL", "file")
    # Git turns gh: into the GitHub address, and then finds that address in a local folder.
    for address, short in (
        ("https://github.com/", "gh:"),
        (f"{(tmp_path / 'github').as_uri()}/", "https://github.com/"),
    ):
        git(tmp_path, "config", "--global", f"url.{address}.insteadOf", short)
    git(tmp_path, "init", "--quiet", "--bare", str(hosted(tmp_path)))
    root = tmp_path / "project"
    root.mkdir()
    git(root, "init", "--quiet")
    git(root, "remote", "add", "origin", "gh:example/project.git")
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
        # A Git hook names its own repository, which these commands must not change.
        env=child_environment(),
    )
    return result.stdout.strip()


def posted(root: Path, commit: str) -> list[str]:
    return git(hosted(root.parent), "ls-tree", "-r", "--name-only", commit).splitlines()


def test_posts_a_table_that_later_posts_cannot_change(project: Path, tmp_path: Path) -> None:
    before = write(tmp_path, "before.png", png(width=200))
    after = write(tmp_path, "after.webp", webp([17] * 30, width=900))
    remote = hosted(tmp_path)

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

    rows = [["New list", media.NOTHING, str(after)], ["Old list", str(after), media.NOTHING]]
    second = media.post(project, "origin", "list", rows)
    latest = git(remote, "rev-parse", media.BRANCH)
    assert "| New list | Not available | <img" in second
    assert re.search(r"\| Old list \| <img [^|]*> \| Not available \|", second)
    assert git(remote, "rev-parse", f"{latest}^") == commit
    assert posted(project, latest) == [*posted(project, commit), "list/after.webp"]


def test_adds_to_a_branch_this_clone_has_never_seen(project: Path, tmp_path: Path) -> None:
    after = write(tmp_path, "after.png", png())
    row = [["Label", media.NOTHING, str(after)]]
    media.post(project, "origin", "first", row)

    other = tmp_path / "other"
    git(tmp_path, "init", "--quiet", str(other))
    git(other, "remote", "add", "shared", "gh:example/project.git")
    media.post(other, "shared", "second", row)

    assert posted(project, media.BRANCH) == ["README.md", "first/after.png", "second/after.png"]


def test_posting_leaves_the_checkout_alone(project: Path, tmp_path: Path) -> None:
    fetched = write(project, ".git/FETCH_HEAD", b"kept\n")
    write(project, "staged.txt", b"staged\n")
    git(project, "add", "staged.txt")
    write(project, "source.txt", b"edited\n")
    state = git(project, "status", "--porcelain"), git(project, "rev-parse", "HEAD")

    after = write(tmp_path, "after.png", png())
    for topic in ("first", "second"):
        media.post(project, "origin", topic, [["Label", media.NOTHING, str(after)]])

    assert fetched.read_bytes() == b"kept\n"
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
    remote = hosted(tmp_path)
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
    remote = hosted(tmp_path).as_uri()
    git(project, "push", "--quiet", remote, f"{commit}:refs/heads/{media.BRANCH}/other")
    after = write(tmp_path, "after.png", png())
    with pytest.raises(media.MediaError, match=r"run the command again\n(.*\n)*.*cannot lock ref"):
        media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])


@pytest.mark.parametrize(
    "setting",
    [
        ("remote.origin.pushurl", "gh:someone/fork.git"),
        ("url.https://github.com/someone/fork.git.pushInsteadOf", "gh:example/project.git"),
    ],
)
def test_uses_the_repository_that_receives_the_push(
    setting: tuple[str, str], project: Path, tmp_path: Path
) -> None:
    after = write(tmp_path, "after.png", png())
    row = [["Label", media.NOTHING, str(after)]]
    media.post(project, "origin", "upstream", row)
    upstream = git(hosted(tmp_path), "rev-parse", media.BRANCH)

    fork = hosted(tmp_path, "someone/fork")
    git(tmp_path, "init", "--quiet", "--bare", str(fork))
    git(project, "config", *setting)
    media.post(project, "origin", "first", row)
    table = media.post(project, "origin", "second", row)
    assert 'src="https://github.com/someone/fork/blob/' in table

    assert git(hosted(tmp_path), "rev-parse", media.BRANCH) == upstream
    names = git(fork, "ls-tree", "-r", "--name-only", media.BRANCH).splitlines()
    assert names == ["README.md", "first/after.png", "second/after.png"]


@pytest.mark.parametrize(
    ("folder", "linked"),
    [
        ("missing.git", REPOSITORY),
        ("without-the-new-commit.git", REPOSITORY),
        ("github/example/project.git", NAMED_REPOSITORY),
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
    git(tmp_path, "clone", "--quiet", "--bare", str(hosted(tmp_path)), "without-the-new-commit.git")

    assert f'src="{linked}/blob/' in media.post(project, "origin", "second", row)


@pytest.mark.parametrize("package", [b'{"repository": "github:example/other"}', b"[]", b"{"])
def test_links_the_push_target_when_the_package_names_no_url(
    package: bytes, project: Path, tmp_path: Path
) -> None:
    write(project, "package.json", package)
    after = write(tmp_path, "after.png", png())
    text = media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])
    assert f'src="{REPOSITORY}/blob/' in text


def test_never_changes_the_repository_of_a_git_hook(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, request: pytest.FixtureRequest
) -> None:
    caller = tmp_path / "caller"
    git(tmp_path, "init", "--quiet", str(caller))
    monkeypatch.setenv("GIT_DIR", str(caller / ".git"))
    before = (caller / ".git/config").read_bytes()
    project = cast("Path", request.getfixturevalue("project"))
    after = write(tmp_path, "after.png", png())
    media.post(project, "origin", "topic", [["Label", media.NOTHING, str(after)]])
    assert (caller / ".git/config").read_bytes() == before
    assert list((caller / ".git/refs/heads").iterdir()) == []


@pytest.mark.parametrize("url", [f"{REPOSITORY}.git", f"git+{REPOSITORY}.git"])
def test_accepts_a_url_and_a_label_with_quotes(url: str, project: Path, tmp_path: Path) -> None:
    after = write(tmp_path, "after.png", png())
    row = [['Press "Go" & wait', media.NOTHING, str(after)]]
    text = media.post(project, url, "topic", row)
    assert 'alt="After: Press &quot;Go&quot; &amp; wait"' in text


@pytest.mark.parametrize(
    ("remote", "urls", "reason"),
    [
        ("missing", [], "there is no remote with that name"),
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


@pytest.mark.parametrize("remote", [REPOSITORY, "origin"])
@pytest.mark.parametrize("target", ["https://github.com/someone/fork", "https://example.com/copy"])
def test_refuses_an_address_that_a_push_changes(
    remote: str, target: str, project: Path, tmp_path: Path
) -> None:
    git(project, "config", f"url.{target}.pushInsteadOf", REPOSITORY)
    git(tmp_path, "init", "--quiet", "--bare", str(hosted(tmp_path, "example/other")))
    after = write(tmp_path, "after.png", png())
    row = [["Label", media.NOTHING, str(after)]]
    with pytest.raises(media.MediaError, match="pushInsteadOf"):
        media.post(project, remote, "topic", row)
    assert media.post(project, "https://github.com/example/other", "topic", row)


def test_accepts_an_address_that_a_push_sends_over_ssh(project: Path) -> None:
    git(project, "config", "url.git@github.com:.pushInsteadOf", "https://github.com/")
    executable = shutil.which("git")
    assert executable is not None
    assert media.push_url(media.Git(executable, project), REPOSITORY) == REPOSITORY


def test_does_not_repeat_a_password(project: Path, tmp_path: Path) -> None:
    after = write(tmp_path, "after.png", png())
    address = "https://user:secret@github.com/example/project.git"
    with pytest.raises(media.MediaError) as refusal:
        media.post(project, address, "topic", [["Label", media.NOTHING, str(after)]])
    assert "secret" not in str(refusal.value)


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
    assert "none: use a PNG, WebP or GIF" in capsys.readouterr().err


@pytest.mark.parametrize(
    ("topic", "label", "before", "after", "reason"),
    [
        ("../topic", "Label", "a/one.png", "b/two.png", "in the topic"),
        ("README.md", "Label", "a/one.png", "b/two.png", "in the topic"),
        ("topic", "One | two", "a/one.png", "b/two.png", "plain words"),
        ("topic", " ", "a/one.png", "b/two.png", "plain words"),
        ("topic", "Label", "a/one.png", "b/one.png", "share a name"),
        ("topic", "Label", "none", "none", "needs a file"),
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
    assert git(hosted(tmp_path), "branch", "--list") == ""


def test_explains_a_failed_push(
    project: Path,
    tmp_path: Path,
    capsys: pytest.CaptureFixture[str],
) -> None:
    shutil.rmtree(hosted(tmp_path))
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
