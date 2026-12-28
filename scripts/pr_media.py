"""Check and post the images and clips that a pull request description shows.

Usage:
  npm run pr:media -- check FILE...
  npm run pr:media -- post --topic NAME --row "LABEL" BEFORE AFTER [--row ...] [--remote NAME]

A still is a PNG. Movement is a looping WebP or GIF at 45 fps or more. Use `none` for BEFORE when
there was nothing to show. `post` checks every file, commits them to the `pr-media` branch without a
checkout, pushes it and prints the Markdown table to paste. That branch never merges and starts no
workflow. NAME is a Git remote or a GitHub URL. Prefer SSH: an HTTPS push can wait for a dialog.
"""

from __future__ import annotations

import argparse
import html
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib
from dataclasses import dataclass, field
from pathlib import Path
from typing import TYPE_CHECKING, cast

from cli_encoding import configure_output
from push_validation import child_environment

if TYPE_CHECKING:
    from collections.abc import Sequence

BRANCH = "pr-media"
NOTHING = "none"
MINIMUM_FPS = 45
MAXIMUM_BYTES = 2 * 1024 * 1024
MAXIMUM_WIDTH = 340
# Browsers play a frame this short, or shorter, for 100 ms.
THROTTLED_MILLISECONDS = 10
# A frame this long is a pause, not a part of the movement.
PAUSE_MILLISECONDS = 100
MINIMUM_MOVING_FRAMES = 5
MAXIMUM_SECONDS = 10
NETWORK_SECONDS = 120
PNG_CHANNELS = {0: 1, 2: 3, 3: 1, 4: 2, 6: 4}
PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"
SAFE_NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9._-]*")
SAFE_TOPIC = re.compile(r"[A-Za-z0-9][A-Za-z0-9_-]*")
REMOTE_URL = re.compile(
    r"(?:(?:git\+)?https://github\.com/|(?:ssh://)?git@github\.com[:/])"
    r"([^/]+/[^/]+?)(?:\.git)?/?"
)
README = """# Pull request media

Images and clips that pull request descriptions show. `scripts/pr_media.py` adds them.
This branch never merges. Descriptions link to its commits, so do not rewrite its history.
"""


class MediaError(Exception):
    """A file or a request this tool refuses, with the reason."""


@dataclass(frozen=True)
class Media:
    name: str
    data: bytes = field(repr=False)
    width: int
    frames: tuple[int, ...] = ()

    def describe(self) -> str:
        size = f"{self.name}: {len(self.data):,} bytes, "
        if not self.frames:
            return size + "a still"
        return size + f"{len(self.frames)} frames at {frames_per_second(self.frames):.0f} fps"


@dataclass(frozen=True)
class Row:
    label: str
    before: Media | None
    after: Media


def png_width(data: bytes) -> int:
    """Read the width of a whole, still PNG."""
    offset = len(PNG_SIGNATURE)
    kinds: list[bytes] = []
    packed = b""
    while kinds[-1:] != [b"IEND"]:
        length: int = struct.unpack_from(">I", data, offset)[0]
        kind = data[offset + 4 : offset + 8]
        end = offset + 8 + length
        expected: int = struct.unpack_from(">I", data, end)[0]
        if zlib.crc32(data[offset + 4 : end]) != expected:
            raise MediaError("the PNG is damaged")
        if kind == b"acTL":
            raise MediaError("the PNG moves; use a WebP or GIF for movement")
        if kind == b"IDAT":
            packed += data[offset + 8 : end]
        kinds.append(kind)
        offset = end + 4
    if kinds[0] != b"IHDR" or b"IDAT" not in kinds:
        raise MediaError("the PNG holds no image")
    width, height, depth, color, _, _, interlaced = cast(
        "tuple[int, ...]", struct.unpack_from(">IIBBBBB", data, 16)
    )
    if width * height == 0 or color not in PNG_CHANNELS:
        raise MediaError("the PNG holds no image")
    # Interlaced rows have another layout, so only their first byte is required.
    row = 1 + (width * depth * PNG_CHANNELS[color] + 7) // 8
    expected = 1 if interlaced else row * height
    try:
        pixels = zlib.decompressobj().decompress(packed, expected)
    except zlib.error:
        raise MediaError("the PNG is damaged") from None
    if len(pixels) < expected:
        raise MediaError("the PNG is damaged")
    return width


def gif_palette_bytes(flags: int) -> int:
    return 3 * (2 << (flags & 0x07)) if flags & 0x80 else 0


def skip_gif_blocks(data: bytes, offset: int) -> int:
    while data[offset]:
        offset += 1 + data[offset]
    return offset + 1


def gif_frames(data: bytes) -> tuple[int, ...]:
    """Read each frame's time in milliseconds. GIF stores hundredths of a second."""
    offset = 13 + gif_palette_bytes(data[10])
    delay = 0
    loops = False
    frames: list[int] = []
    while data[offset] != 0x3B:
        block = data[offset]
        if block == 0x21:
            if data[offset + 1] == 0xF9:
                delay = int.from_bytes(data[offset + 4 : offset + 6], "little")
            if data[offset + 3 : offset + 14] == b"NETSCAPE2.0":
                loops = data[offset + 16 : offset + 18] == bytes(2)
            offset = skip_gif_blocks(data, offset + 2)
        elif block == 0x2C:
            offset = skip_gif_blocks(data, offset + 11 + gif_palette_bytes(data[offset + 9]))
            frames.append(delay * 10)
            delay = 0
        else:
            raise MediaError("the GIF is damaged")
    check_loop(frames, loops)
    return tuple(frames)


def webp_frames(data: bytes) -> tuple[int, ...]:
    """Read each frame's time in milliseconds."""
    if int.from_bytes(data[4:8], "little") + 8 != len(data):
        raise MediaError("the WebP ends early")
    if data[12:16] != b"VP8X":
        raise MediaError("the WebP does not move; use a PNG for a still")
    offset = 12
    frames: list[int] = []
    loops = False
    while offset < len(data):
        size = int.from_bytes(data[offset + 4 : offset + 8], "little")
        end = offset + 8 + size
        if len(data) < end:
            raise MediaError("the WebP ends early")
        if data[offset : offset + 4] == b"ANIM":
            loops = data[offset + 12 : offset + 14] == bytes(2)
        if data[offset : offset + 4] == b"ANMF":
            frames.append(int.from_bytes(data[offset + 20 : offset + 23], "little"))
        offset = end + (size & 1)
    check_loop(frames, loops)
    return tuple(frames)


def check_loop(frames: Sequence[int], loops: bool) -> None:
    if len(frames) > 1 and not loops:
        raise MediaError("the clip stops after it plays; save it with an endless loop")


def frames_per_second(frames: Sequence[int]) -> float:
    """Average the movement. Encoders store a pause, or equal neighbors, as one longer frame."""
    moving = [frame for frame in frames if frame < PAUSE_MILLISECONDS]
    return 1000 * len(moving) / sum(moving)


def check_speed(frames: Sequence[int]) -> None:
    if len(frames) < 2:
        raise MediaError("the clip has one frame; use a PNG for a side that does not move")
    if min(frames) <= THROTTLED_MILLISECONDS:
        raise MediaError(
            f"browsers slow down frames of {THROTTLED_MILLISECONDS} ms or less; "
            "use 17 ms for WebP or 20 ms for GIF"
        )
    moving = sum(frame < PAUSE_MILLISECONDS for frame in frames)
    stops = sum(frame >= PAUSE_MILLISECONDS for frame in frames[1:-1])
    if moving < MINIMUM_MOVING_FRAMES * (1 + stops):
        raise MediaError("the clip hardly moves; record the movement itself, or use a PNG")
    speed = frames_per_second(frames)
    if speed < MINIMUM_FPS:
        raise MediaError(
            f"the movement plays at {speed:.0f} fps; use {MINIMUM_FPS} or more, "
            f"change the picture in every frame, and hold a stop for {PAUSE_MILLISECONDS} ms or more"
        )
    if sum(frames) > MAXIMUM_SECONDS * 1000:
        raise MediaError(f"the clip is over {MAXIMUM_SECONDS} seconds; show only the change")


def read_media(path: Path) -> Media:
    """Read a file once, so the bytes that are checked are the bytes that are posted."""
    if SAFE_NAME.fullmatch(path.name) is None:
        raise MediaError("use only letters, digits, '.', '-' and '_' in the name")
    with path.open("rb") as stream:
        data = stream.read(MAXIMUM_BYTES + 1)
    if len(data) > MAXIMUM_BYTES:
        raise MediaError(f"the file is over {MAXIMUM_BYTES:,} bytes; crop it to the change")
    suffix = path.suffix.lower()
    try:
        if suffix == ".png" and data.startswith(PNG_SIGNATURE):
            return Media(path.name, data, png_width(data))
        if suffix == ".gif" and data[:6] in (b"GIF87a", b"GIF89a"):
            frames = gif_frames(data)
            width = int.from_bytes(data[6:8], "little")
        elif suffix == ".webp" and data[:4] == b"RIFF" and data[8:12] == b"WEBP":
            frames = webp_frames(data)
            width = 1 + int.from_bytes(data[24:27], "little")
        else:
            raise MediaError("the file is not the PNG, WebP or GIF that its name says")
    except (IndexError, struct.error):
        raise MediaError("the file ends early") from None
    check_speed(frames)
    return Media(path.name, data, width, frames)


def read_all(paths: Sequence[Path]) -> list[Media]:
    """Read every file, and report every problem before anything is posted."""
    media: list[Media] = []
    problems: list[str] = []
    for path in paths:
        try:
            media.append(read_media(path))
        except (MediaError, OSError) as error:
            problems.append(f"{path}: {error}")
    if problems:
        raise MediaError("\n".join(problems))
    return media


@dataclass(frozen=True)
class Git:
    executable: str
    root: Path

    def run(self, *arguments: str, data: bytes | None = None, index: Path | None = None) -> str:
        environment = child_environment()
        environment["GIT_TERMINAL_PROMPT"] = "0"
        if index is not None:
            environment["GIT_INDEX_FILE"] = str(index)
        try:
            result = subprocess.run(  # noqa: S603 - resolved Git and separate arguments, no shell.
                [self.executable, "-C", str(self.root), *arguments],
                input=data,
                capture_output=True,
                check=False,
                env=environment,
                timeout=NETWORK_SECONDS,
            )
        except subprocess.TimeoutExpired:
            raise MediaError(
                f"git {arguments[0]} did not finish in {NETWORK_SECONDS} seconds; "
                "if it waits for a password dialog, use --remote with an SSH URL"
            ) from None
        if result.returncode != 0:
            reason = result.stderr.decode("utf-8", "replace").strip()
            raise MediaError(f"git {arguments[0]} failed: {reason or result.returncode}")
        return result.stdout.decode("utf-8", "replace").strip()


def repository_of(url: str) -> str:
    match = REMOTE_URL.fullmatch(url)
    if match is None:
        raise MediaError("the remote is not a GitHub repository")
    return match[1]


def push_repository(git: Git, remote: str) -> str:
    """Name the repository that a push to the remote reaches, which can differ from a fetch."""
    if REMOTE_URL.fullmatch(remote) is not None:
        return repository_of(remote)
    settings = git.run("config", "--null", "--list").split("\0")
    for key in ("pushurl", "url"):
        prefix = f"remote.{remote}.{key}\n"
        urls = [text.removeprefix(prefix) for text in settings if text.startswith(prefix)]
        if len(urls) > 1:
            raise MediaError(f"the remote {remote} pushes to several places; name one URL")
        if urls:
            return repository_of(urls[0])
    raise MediaError(f"there is no remote named {remote}")


def linked_repository(git: Git, pushed: str, commit: str) -> str:
    """Prefer the name in package.json. A renamed repository answers to its old name as well."""
    try:
        package = cast(
            "dict[str, dict[str, str]]",
            json.loads((git.root / "package.json").read_text(encoding="utf-8")),
        )
        named = repository_of(package["repository"]["url"])
        if named != pushed and commit in git.run(
            "ls-remote", f"https://github.com/{named}", f"refs/heads/{BRANCH}"
        ):
            return named
    except (KeyError, OSError, ValueError, MediaError):
        return pushed
    return pushed


def publish(git: Git, remote: str, topic: str, media: Sequence[Media]) -> str:
    """Commit the files on top of the media branch, push it and return the commit."""
    reference = f"refs/heads/{BRANCH}"
    exists = git.run("ls-remote", "--heads", remote, reference)
    parent: str | None = None
    if exists:
        git.run("fetch", "--quiet", "--no-tags", remote, reference)
        parent = exists.split()[0]
    entries = {f"{topic}/{item.name}": item.data for item in media}
    if parent is None:
        entries["README.md"] = README.encode()
    with tempfile.TemporaryDirectory() as scratch:
        index = Path(scratch) / "index"
        if parent is not None:
            git.run("read-tree", parent, index=index)
        for name, data in entries.items():
            blob = git.run("hash-object", "-w", "--stdin", data=data)
            git.run(
                "update-index",
                "--add",
                "--cacheinfo",
                f"100644,{blob},{name}",
                index=index,
            )
        tree = git.run("write-tree", index=index)
    ancestry = () if parent is None else ("-p", parent)
    commit = git.run("commit-tree", tree, *ancestry, "-m", f"Add media for {topic}")
    try:
        git.run("push", "--quiet", remote, f"{commit}:{reference}")
    except MediaError as error:
        if "[rejected]" in str(error) or "cannot lock ref" in str(error):
            raise MediaError(
                f"someone else may have posted at the same time; run the command again\n{error}"
            ) from None
        raise
    return commit


def cell(media: Media | None, alt: str, folder: str) -> str:
    if media is None:
        return "Not available"
    width = min(media.width, MAXIMUM_WIDTH)
    source = f"{folder}/{media.name}?raw=true"
    return f'<img width="{width}" alt="{html.escape(alt)}" src="{source}">'


def table(rows: Sequence[Row], folder: str) -> str:
    """Each link names a commit, so later posts never change an older description."""
    lines = ["|     | Before | After |", "| --- | ------ | ----- |"]
    for row in rows:
        before = cell(row.before, f"Before: {row.label}", folder)
        after = cell(row.after, f"After: {row.label}", folder)
        lines.append(f"| {row.label} | {before} | {after} |")
    return "\n".join(lines)


def build_rows(values: Sequence[Sequence[str]], folder: Path) -> list[Row]:
    names_given = [name for _, before, after in values for name in (before, after)]
    wanted = list(dict.fromkeys(folder / name for name in names_given if name != NOTHING))
    names = [path.name.lower() for path in wanted]
    if len(set(names)) != len(names):
        raise MediaError("two files share a name, so one would replace the other")
    found = dict(zip(wanted, read_all(wanted), strict=True))
    rows: list[Row] = []
    for label, before, after in values:
        if not label.strip() or re.search(r"[|<>\r\n]", label):
            raise MediaError("write each label as a few plain words")
        if after == NOTHING:
            raise MediaError("each row needs an AFTER file")
        shown = None if before == NOTHING else found[folder / before]
        rows.append(Row(label.strip(), shown, found[folder / after]))
    return rows


def post(
    root: Path, remote: str, topic: str, values: Sequence[Sequence[str]], folder: Path = Path()
) -> str:
    if SAFE_TOPIC.fullmatch(topic) is None:
        raise MediaError("use only letters, digits, '-' and '_' in the topic")
    executable = shutil.which("git")
    if executable is None:
        raise MediaError("git is required")
    git = Git(executable, root)
    rows = build_rows(values, folder)
    pushed = push_repository(git, remote)
    media = [item for row in rows for item in (row.before, row.after) if item is not None]
    commit = publish(git, remote, topic, media)
    repository = linked_repository(git, pushed, commit)
    return table(rows, f"https://github.com/{repository}/blob/{commit}/{topic}")


def main(arguments: Sequence[str] | None = None, *, root: Path | None = None) -> int:
    configure_output()
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    commands = parser.add_subparsers(dest="command", required=True)
    checking = commands.add_parser("check", help="check files without posting them")
    checking.add_argument("files", nargs="+", type=Path)
    posting = commands.add_parser("post", help="post files and print the table")
    posting.add_argument("--topic", required=True, help="folder name, such as the branch topic")
    posting.add_argument("--remote", default="origin", help="Git remote or GitHub URL")
    posting.add_argument(
        "--row",
        action="append",
        nargs=3,
        required=True,
        metavar=("LABEL", "BEFORE", "AFTER"),
    )
    options = cast("dict[str, object]", vars(parser.parse_args(arguments)))
    # npm runs scripts in the package root and keeps the caller's folder here.
    folder = Path(os.environ.get("INIT_CWD", ""))
    try:
        if options["command"] == "check":
            for media in read_all([folder / path for path in cast("list[Path]", options["files"])]):
                print(media.describe())
        else:
            print(
                post(
                    root or Path(__file__).resolve().parents[1],
                    cast("str", options["remote"]),
                    cast("str", options["topic"]),
                    cast("list[list[str]]", options["row"]),
                    folder,
                )
            )
    except MediaError as error:
        print(f"pr-media: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
