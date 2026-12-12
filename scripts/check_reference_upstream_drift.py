"""Check pinned upstream reference hashes without changing local adaptations.

Pinned means the recorded SHA-256 of the downloaded file. The reference commit
is audit-time provenance: it must be a full lowercase SHA and must appear in the
local file header, but downloads follow the recorded URL, so upstream drift
surfaces as a hash mismatch rather than a moved branch.
"""

from __future__ import annotations

import concurrent.futures
import hashlib
import json
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import TYPE_CHECKING, Literal, NotRequired, TypedDict, cast

if TYPE_CHECKING:
    from collections.abc import Callable
    from http.client import HTTPMessage
    from typing import IO

from cli_encoding import configure_output

ROOT = Path(__file__).resolve().parents[1]
MAX_SOURCE_BYTES = 16 * 1024 * 1024
DOWNLOAD_HOSTS = frozenset(
    {"raw.githubusercontent.com", "prng.di.unimi.it", "gist.githubusercontent.com"}
)
UNVERSIONED_HOSTS = frozenset({"prng.di.unimi.it"})


class Entry(TypedDict):
    name: str
    kind: Literal["sort", "random"]
    issue: int
    localPath: str
    upstreamUrl: str
    referenceCommit: str
    sha256: str
    status: Literal["pinned", "offline", "unverified", "original", "published"]
    author: str
    license: str
    deviations: str
    referenceVersion: NotRequired[str]


class Check(TypedDict):
    name: str
    kind: Literal["sort", "random"]
    issue: int
    localPath: str
    upstreamUrl: str
    referenceCommit: str
    expectedSha256: str
    actualSha256: str | None
    status: Literal["current", "drifted", "unavailable"]
    error: NotRequired[str]


class Report(TypedDict):
    checks: list[Check]
    passed: bool


def validate_url(url: str) -> None:
    parsed = urllib.parse.urlsplit(url)
    if (
        parsed.scheme != "https"
        or parsed.netloc not in DOWNLOAD_HOSTS
        or not parsed.path.startswith("/")
    ):
        raise ValueError("Source URLs must use an allowlisted download HTTPS host.")


def validate_human_url(url: str, name: str) -> None:
    parsed = urllib.parse.urlsplit(url)
    try:
        port = parsed.port
    except ValueError:
        port = -1
    if (
        parsed.scheme != "https"
        or not parsed.netloc
        or parsed.username is not None
        or parsed.password is not None
        or port is not None
        or any(character.isspace() for character in url)
    ):
        raise ValueError(f"{name} needs an HTTPS upstream URL.")


def validate_manifest(manifest: object, root: Path = ROOT) -> list[Entry]:
    if not isinstance(manifest, dict):
        raise ValueError("The manifest must contain an implementations array.")
    entries = cast("dict[str, object]", manifest).get("implementations")
    if not isinstance(entries, list):
        raise ValueError("The manifest must contain an implementations array.")
    raw_entries = cast("list[object]", entries)
    if len(raw_entries) < 2:
        raise ValueError("The manifest must cover at least one sort and one random implementation.")
    names: set[str] = set()
    kinds: set[str] = set()
    validated: list[Entry] = []
    for raw in raw_entries:
        if not isinstance(raw, dict):
            raise ValueError("Every implementation needs a name.")
        entry = cast("dict[str, object]", raw)
        name = entry.get("name")
        if not isinstance(name, str) or not name.strip():
            raise ValueError("Every implementation needs a name.")
        if name in names:
            raise ValueError(f"Duplicate implementation name: {name}")
        names.add(name)
        kind = entry.get("kind")
        if kind not in ("sort", "random"):
            raise ValueError(f"{name} has unsupported kind '{kind}'.")
        kinds.add(kind)
        issue = entry.get("issue")
        if type(issue) is not int or issue < 1:
            raise ValueError(f"{name} needs a positive issue number.")
        raw_status = entry.get("status")
        status: Literal["pinned", "offline", "unverified", "original", "published"]
        if raw_status == "pinned":
            status = "pinned"
        elif raw_status == "offline":
            status = "offline"
        elif raw_status == "unverified":
            status = "unverified"
        elif raw_status == "original":
            status = "original"
        elif raw_status == "published":
            status = "published"
        else:
            raise ValueError(f"{name} has unsupported status '{raw_status}'.")
        author = entry.get("author")
        if not isinstance(author, str) or not author.strip():
            raise ValueError(f"{name} needs an author.")
        license_value = entry.get("license")
        if not isinstance(license_value, str) or not license_value.strip():
            raise ValueError(f"{name} needs a license.")
        deviations = entry.get("deviations", "")
        if not isinstance(deviations, str):
            raise ValueError(f"{name} needs documented deviations.")
        if not deviations.strip():
            raise ValueError(f"{name} needs documented deviations.")
        reference_version = entry.get("referenceVersion", "")
        if not isinstance(reference_version, str):
            raise ValueError(f"{name} needs a reference version string.")
        url = entry.get("upstreamUrl")
        if not isinstance(url, str):
            raise ValueError(f"{name} needs an allowlisted download HTTPS URL.")
        if status == "pinned":
            validate_url(url)
        elif status == "original":
            if url:
                raise ValueError(f"{name} is original and must not carry an upstream URL.")
        else:
            validate_human_url(url, name)
        commit = entry.get("referenceCommit")
        if not isinstance(commit, str):
            raise ValueError(f"{name} needs a full lowercase reference commit SHA.")
        if status == "pinned":
            if commit:
                if re.fullmatch(r"[0-9a-f]{40}", commit) is None:
                    raise ValueError(f"{name} needs a full lowercase reference commit SHA.")
            elif (
                urllib.parse.urlsplit(url).netloc not in UNVERSIONED_HOSTS
                or not reference_version.strip()
            ):
                raise ValueError(f"{name} needs a full lowercase reference commit SHA.")
        elif commit and re.fullmatch(r"[0-9a-f]{40}", commit) is None:
            raise ValueError(f"{name} referenceCommit must be empty or a full lowercase SHA.")
        raw_checksum = entry.get("sha256", "")
        checksum: str
        if status == "pinned":
            if (
                not isinstance(raw_checksum, str)
                or re.fullmatch(r"[0-9a-f]{64}", raw_checksum) is None
            ):
                raise ValueError(f"{name} needs a lowercase SHA-256.")
            checksum = raw_checksum
        elif raw_checksum != "":
            raise ValueError(f"{name} must not carry a sha256 pin unless it is pinned.")
        else:
            checksum = ""
        local_path = entry.get("localPath")
        if not isinstance(local_path, str) or not local_path.strip():
            raise ValueError(f"{name} needs a local source path.")
        candidate = (root / local_path).resolve()
        if not candidate.is_relative_to(root.resolve()) or not candidate.is_file():
            raise ValueError(f"{name} local source does not exist: {local_path}")
        if status == "pinned" and commit:
            header = candidate.read_text(encoding="utf-8", errors="replace")[:2500]
            if commit not in header:
                raise ValueError(f"{name} local header does not name its pinned reference commit.")
        validated.append(
            Entry(
                name=name,
                kind=kind,
                issue=issue,
                localPath=local_path,
                upstreamUrl=url,
                referenceCommit=commit,
                sha256=checksum,
                status=status,
                author=author,
                license=license_value,
                deviations=deviations,
                referenceVersion=reference_version,
            )
        )
    if kinds != {"sort", "random"}:
        raise ValueError("The manifest must cover both sort and random implementations.")
    return validated


class SourceRedirectHandler(urllib.request.HTTPRedirectHandler):
    max_redirections = 5

    def redirect_request(
        self,
        req: urllib.request.Request,
        fp: IO[bytes],
        code: int,
        msg: str,
        headers: HTTPMessage,
        newurl: str,
    ) -> urllib.request.Request | None:
        validate_url(newurl)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def download(url: str) -> bytes:
    validate_url(url)
    request = urllib.request.Request(  # noqa: S310 - URL and every redirect are restricted to HTTPS.
        url, headers={"User-Agent": "unity-helpers-reference-audit"}
    )
    opener = urllib.request.build_opener(SourceRedirectHandler())
    with opener.open(request, timeout=30) as response:
        if response.status != 200:
            raise ValueError(f"HTTP {response.status} for {url}")
        content = response.read(MAX_SOURCE_BYTES + 1)
    if len(content) > MAX_SOURCE_BYTES:
        raise ValueError(f"Source exceeds {MAX_SOURCE_BYTES} bytes: {url}")
    return cast("bytes", content)


def audit_entries(entries: list[Entry], loader: Callable[[str], bytes] = download) -> Report:
    if any("status" not in entry for entry in entries):
        raise ValueError("Every entry needs an explicit status.")
    pinned = [entry for entry in entries if entry.get("status") == "pinned"]
    if not pinned:
        raise ValueError("At least one pinned reference source is required.")
    entries = pinned

    def audit(entry: Entry) -> Check:
        check = Check(
            name=entry["name"],
            kind=entry["kind"],
            issue=entry["issue"],
            localPath=entry["localPath"],
            upstreamUrl=entry["upstreamUrl"],
            referenceCommit=entry["referenceCommit"],
            expectedSha256=entry["sha256"],
            actualSha256=None,
            status="unavailable",
        )
        try:
            content = loader(entry["upstreamUrl"])
            checksum = hashlib.sha256(content).hexdigest()
            check["actualSha256"] = checksum
            check["status"] = "current" if checksum == entry["sha256"] else "drifted"
        except (OSError, ValueError, urllib.error.URLError) as error:
            check["error"] = str(error)
        return check

    with concurrent.futures.ThreadPoolExecutor(max_workers=min(8, len(entries))) as executor:
        checks = list(executor.map(audit, entries))
    return Report(checks=checks, passed=all(check["status"] == "current" for check in checks))


def parse_arguments(arguments: list[str]) -> tuple[Path, Path | None]:
    manifest = ROOT / "scripts/reference-upstreams.json"
    report: Path | None = None
    index = 0
    while index < len(arguments):
        flag = arguments[index]
        if flag not in ("--manifest", "--report") or index + 1 == len(arguments):
            raise ValueError(f"Unknown or incomplete argument: {flag}")
        value = Path(arguments[index + 1]).resolve()
        if flag == "--manifest":
            manifest = value
        else:
            report = value
        index += 2
    return manifest, report


def reject_json_constant(token: str) -> None:
    raise ValueError(f"Invalid JSON constant: {token}")


def main(arguments: list[str] | None = None) -> int:
    configure_output()
    try:
        manifest_path, report_path = parse_arguments(
            sys.argv[1:] if arguments is None else arguments
        )
        manifest: object = json.loads(
            manifest_path.read_text(encoding="utf-8"),
            parse_constant=reject_json_constant,
        )
        entries = validate_manifest(manifest)
        report = audit_entries(entries)
        for check in report["checks"]:
            prefix = f"[reference-upstreams] {check['name']}: "
            if check["status"] == "current":
                print(f"{prefix}current ({check['actualSha256']})")
            elif check["status"] == "drifted":
                print(
                    f"{prefix}upstream changed; expected {check['expectedSha256']}, "
                    f"received {check['actualSha256']}",
                    file=sys.stderr,
                )
            else:
                print(f"{prefix}{check.get('error', '')}", file=sys.stderr)
        inventory = len(entries) - len(report["checks"])
        if inventory:
            print(
                f"[reference-upstreams] {inventory} non-pinned inventory entries "
                "structurally valid (not downloaded)."
            )
        if report_path is not None:
            report_path.write_text(
                json.dumps(report, indent=2, ensure_ascii=False) + "\n",
                encoding="utf-8",
            )
        return 0 if report["passed"] else 1
    except (OSError, ValueError) as error:
        print(f"[reference-upstreams] {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
