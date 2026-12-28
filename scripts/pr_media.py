"""Check and post the images and clips that a pull request description shows.

Usage:
  npm run pr:media -- check FILE...
  npm run pr:media -- post --topic NAME --row "LABEL" BEFORE AFTER [--row ...] [--remote NAME]

A still is a PNG. Movement is a looping WebP or GIF at 45 fps or more. Use `none` for a side
that has nothing to show. `post` checks every file, commits them to the `pr-media` branch without a
checkout, pushes it and prints the Markdown table to paste. That branch never merges and starts no
workflow. NAME is a Git remote or a GitHub URL. Prefer SSH: an HTTPS push can wait for a dialog.
"""

from __future__ import annotations

import argparse
import html
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from dataclasses import dataclass, field
from pathlib import Path
from typing import TYPE_CHECKING, cast

from cli_encoding import configure_output
from PIL import Image
from push_validation import child_environment

if TYPE_CHECKING:
    from collections.abc import Sequence

BRANCH = "pr-media"
NOTHING = "none"
MINIMUM_FPS = 45
MAXIMUM_BYTES = 2 * 1024 * 1024
MAXIMUM_WIDTH = 340
MAXIMUM_PIXELS = 16_000_000
# More than ten seconds of 1920 x 1080 at 60 fps.
MAXIMUM_CLIP_PIXELS = 1_500_000_000
# Browsers play a frame this short, or shorter, for 100 ms.
THROTTLED_MILLISECONDS = 10
# A frame this long is a stop. A shorter one counts as slow movement.
STOP_MILLISECONDS = 300
MINIMUM_MOVING_FRAMES = 5
MAXIMUM_SECONDS = 10
NETWORK_SECONDS = 120
FORMATS = {".png": "PNG", ".webp": "WEBP", ".gif": "GIF"}
# Pillow accepts a file that was cut just before this. A WebP states its own length.
END_MARKERS = {"PNG": b"IEND\xaeB`\x82", "GIF": b";"}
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
    after: Media | None


def movements(frames: Sequence[int]) -> list[list[int]]:
    """Split a clip at its stops. The first and the last frame may hold still."""
    parts: list[list[int]] = [[]]
    for frame in frames[1:-1]:
        if frame < STOP_MILLISECONDS:
            parts[-1].append(frame)
        else:
            parts.append([])
    return [part for part in parts if part]


def frames_per_second(frames: Sequence[int]) -> float:
    """Return the speed of the slowest movement. A single picture is a change, not a movement."""
    return min(1000 * len(part) / sum(part) for part in movements(frames) if len(part) > 1)


def check_speed(frames: Sequence[int]) -> None:
    parts = movements(frames)
    stops = sum(frame >= STOP_MILLISECONDS for frame in frames[1:-1])
    if stops > len(parts) + 1:
        raise MediaError("the clip has too many stops; record one change in each clip")
    if max(map(len, parts), default=0) < MINIMUM_MOVING_FRAMES:
        raise MediaError("the clip hardly moves; record the movement itself, or use a PNG")
    speed = frames_per_second(frames)
    if speed < MINIMUM_FPS:
        raise MediaError(
            f"the movement plays at {int(speed)} fps; use {MINIMUM_FPS} or more, "
            f"change the picture in every frame, and hold a stop for {STOP_MILLISECONDS} ms or more"
        )


def check_size(image: Image.Image) -> None:
    if image.width * image.height > MAXIMUM_PIXELS:
        raise MediaError(f"the picture is over {MAXIMUM_PIXELS:,} pixels; crop it to the change")


def decode_still(data: bytes) -> int:
    """Decode a PNG and return its width."""
    image = Image.open(io.BytesIO(data), formats=["PNG"])
    check_size(image)
    if getattr(image, "is_animated", False):
        raise MediaError("the PNG moves; use a WebP or GIF for movement")
    # This compares the checksums. The image cannot be used afterwards.
    image.verify()
    Image.open(io.BytesIO(data), formats=["PNG"]).load()
    return image.width


def decode_clip(data: bytes, kind: str) -> tuple[int, tuple[int, ...]]:
    """Decode every frame of a clip and return its width and the time of each picture."""
    image = Image.open(io.BytesIO(data), formats=[kind])
    check_size(image)
    count = cast("int", getattr(image, "n_frames", 1))
    if count < 2:
        raise MediaError("the clip has one frame; use a PNG for a side that does not move")
    if image.info.get("loop") != 0:
        raise MediaError("the clip stops after it plays; save it with an endless loop")
    pixels = 0
    shown = b""
    frames: list[int] = []
    for index in range(count):
        image.seek(index)
        # A later frame of a GIF can be larger than the first one.
        check_size(image)
        pixels += image.width * image.height
        if pixels > MAXIMUM_CLIP_PIXELS:
            raise MediaError("the clip has too many pixels; crop it to the change")
        image.load()
        duration = round(cast("float", image.info.get("duration", 0)))
        if duration <= THROTTLED_MILLISECONDS:
            raise MediaError(
                f"browsers slow down frames of {THROTTLED_MILLISECONDS} ms or less; "
                "use 17 ms for WebP or 20 ms for GIF"
            )
        # A repeated picture is not movement, so it only makes the frame before it longer.
        before, shown = shown, image.convert("RGBA").tobytes()
        if shown == before:
            frames[-1] += duration
        else:
            frames.append(duration)
        if sum(frames) > MAXIMUM_SECONDS * 1000:
            raise MediaError(f"the clip is over {MAXIMUM_SECONDS} seconds; show only the change")
    return image.width, tuple(frames)


def read_media(path: Path) -> Media:
    """Read a file once, so the bytes that are checked are the bytes that are posted."""
    if SAFE_NAME.fullmatch(path.name) is None:
        raise MediaError("use only letters, digits, '.', '-' and '_' in the name")
    with path.open("rb") as stream:
        data = stream.read(MAXIMUM_BYTES + 1)
    if len(data) > MAXIMUM_BYTES:
        raise MediaError(f"the file is over {MAXIMUM_BYTES:,} bytes; crop it to the change")
    kind = FORMATS.get(path.suffix.lower())
    if kind is None:
        raise MediaError("use a PNG, WebP or GIF")
    frames: tuple[int, ...] = ()
    try:
        if kind == "PNG":
            width = decode_still(data)
        else:
            width, frames = decode_clip(data, kind)
        if not data.endswith(END_MARKERS.get(kind, b"")):
            raise MediaError(f"the {kind} is not complete; save it again")
    except MediaError:
        raise
    except Exception as error:
        # Pillow reports broken files with many types, struct.error among them.
        raise MediaError(f"the file is damaged or is not a {kind}: {error}") from None
    if frames:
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
        raise MediaError(
            "the remote is not a plain GitHub address; use --remote https://github.com/OWNER/NAME"
        )
    return match[1]


def push_url(git: Git, remote: str) -> str:
    """Ask Git where a push goes. Its settings can name another repository than for a fetch."""
    if REMOTE_URL.fullmatch(remote) is not None:
        address = remote.removeprefix("git+")
    else:
        try:
            urls = git.run("remote", "get-url", "--push", "--all", remote).splitlines()
        except MediaError:
            # The value could be an address that holds a password, so do not repeat it.
            raise MediaError("there is no remote with that name") from None
        if len(urls) != 1:
            raise MediaError(f"the remote {remote} pushes to several places; name one URL")
        address = urls[0]
    repository = repository_of(address)
    # A push to this address follows these settings, but reading the branch from it does not.
    for setting in git.run("config", "--null", "--list").split("\0"):
        key, _, start = setting.partition("\n")
        if key.endswith(".pushinsteadof") and address.startswith(start):
            base = key.removeprefix("url.").removesuffix(".pushinsteadof")
            changed = REMOTE_URL.fullmatch(base + address.removeprefix(start))
            if changed is None or changed[1] != repository:
                raise MediaError(
                    "a pushInsteadOf setting sends this address to another place; "
                    "use --remote git@github.com:OWNER/NAME.git"
                )
    return address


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
    except (KeyError, OSError, TypeError, ValueError, MediaError):
        return pushed
    return pushed


def publish(git: Git, destination: str, topic: str, media: Sequence[Media]) -> str:
    """Commit the files on top of the media branch, push it and return the commit."""
    reference = f"refs/heads/{BRANCH}"
    exists = git.run("ls-remote", "--heads", destination, reference)
    parent: str | None = None
    if exists:
        git.run("fetch", "--quiet", "--no-tags", "--no-write-fetch-head", destination, reference)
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
        git.run("push", "--quiet", destination, f"{commit}:{reference}")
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
        if before == after == NOTHING:
            raise MediaError("each row needs a file")
        sides = [None if name == NOTHING else found[folder / name] for name in (before, after)]
        rows.append(Row(label.strip(), *sides))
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
    destination = push_url(git, remote)
    pushed = repository_of(destination)
    media = [item for row in rows for item in (row.before, row.after) if item is not None]
    commit = publish(git, destination, topic, media)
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
