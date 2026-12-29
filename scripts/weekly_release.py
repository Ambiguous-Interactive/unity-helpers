"""Plan a weekly release from read-only registry, pull request and validation evidence."""

from __future__ import annotations

import base64
import json
import os
import re
import urllib.error
import urllib.request
from dataclasses import asdict, dataclass, replace
from datetime import UTC, datetime, timedelta
from pathlib import Path
from typing import TYPE_CHECKING, cast

import release_automation as release
import release_tools as tools
from release_automation import field, matches, safe_integer

if TYPE_CHECKING:
    from collections.abc import Iterator, Mapping

PACKAGE = "com.wallstop-studios.unity-helpers"
WEEKLY = "<!-- unity-helpers:weekly -->"
# An absent branch must be an explicit observation. An empty Actions output is not one.
ABSENT = "absent"
COMMITTER = "github-actions[bot]"
COMMITTER_EMAIL = "github-actions[bot]@users.noreply.github.com"
APP_LOGIN = "bot-auto-commit[bot]"
APP_USER_ID = 291196754
LEVELS = {"Fixed": 1, "Changed": 1, "Security": 1, "Added": 2, "Deprecated": 2, "Removed": 3}
ASSETS = ("tgz", "tgz.sha256", "unitypackage", "unitypackage.sha256")


@dataclass(frozen=True)
class Decision:
    action: str
    reason: str
    version: str = ""
    bump: str = ""
    base: str = ""
    source: str = ""
    pull: str = ""
    claim: str = ""
    branch_head: str = ""


@dataclass(frozen=True)
class Pull:
    number: int
    version: str
    head: str


def enabled(environment: Mapping[str, str]) -> bool:
    # Actions expression equality would also accept TRUE.
    return (
        environment.get("AUTO_RELEASE_ENABLED") == "true"
        and environment.get("GITHUB_REF") == "refs/heads/main"
        and environment.get("GITHUB_REF_PROTECTED", "").casefold() == "true"
        and (
            environment.get("GITHUB_EVENT_NAME") == "schedule"
            or (
                environment.get("GITHUB_EVENT_NAME") == "workflow_dispatch"
                and environment.get("OPERATION") == "run"
            )
        )
    )


def visible_lines(body: list[str]) -> Iterator[str]:
    """Only a standalone comment may hide later entries, never a literal in a list item."""
    # A final blank line is masked only when the fence never closed.
    mask = tools.fence_mask([*body, ""])
    if mask.pop():
        raise ValueError("Unclosed code fence in [Unreleased].")
    comment = False
    for line, fenced in zip(body, mask, strict=True):
        if fenced:
            if comment:
                raise ValueError("Overlapping comment and code fence in [Unreleased].")
            continue
        if comment or re.match(r" {0,3}<!--", line):
            _, end, rest = line.partition("-->")
            if rest.strip():
                raise ValueError("Unexpected text after a comment in [Unreleased].")
            comment = not end
            continue
        yield re.sub(r"<!--.*?-->", "", line)
    if comment:
        raise ValueError("Unclosed comment in [Unreleased].")


def classify(changelog: str, current: str) -> Decision:
    """Use only real entries in the same section Release Prepare will rotate."""
    lines = tools.normalize(changelog).split("\n")
    mask = tools.fence_mask(lines)
    indices = [
        i for i, line in enumerate(lines) if not mask[i] and line.casefold() == "## [unreleased]"
    ]
    if len(indices) != 1:
        raise ValueError("Expected one [Unreleased] heading.")
    body, end = tools.section_body(lines, mask, indices[0])
    if end < len(lines) and end != tools.heading(lines, mask, current):
        raise ValueError(f"Unexpected heading after [Unreleased]. Expected ## [{current}].")
    section = ""
    levels: dict[str, int] = {}
    can_continue = False
    for line in visible_lines(body):
        if not line.strip():
            can_continue = False
            continue
        # Markdown headings can start up to three spaces in. Never treat a
        # deeper or malformed heading as a continuation of a lower bump.
        if heading := re.fullmatch(r" {0,3}###[ \t]+(.*)", line):
            section = re.sub(r"[ \t]+#+$", "", heading[1].strip())
            can_continue = False
        elif entry := re.fullmatch(r"\s*[-*+]\s+(\S.*)", line):
            if section not in LEVELS:
                name = re.sub(r"[^\w -]", "", section[:80]) or "(missing)"
                raise ValueError(f"Unknown [Unreleased] section with entries in {name}.")
            if entry[1].startswith("**Breaking:**"):
                levels["Breaking"] = 3
            else:
                levels[section] = LEVELS[section]
            can_continue = True
        elif not can_continue or line == line.lstrip() or line.lstrip().startswith("#"):
            raise ValueError("Unexpected content in [Unreleased].")
    if not levels:
        return Decision("skip", "No entries in [Unreleased].", current)
    bump = ("patch", "minor", "major")[max(levels.values()) - 1]
    target = tools.next_version(current, bump)
    tools.semver(target)
    reason = f"{bump.capitalize()} bump from {', '.join(sorted(levels))}."
    if bump == "major":
        reason += " A maintainer must merge this release."
    return Decision("prepare", reason, target, bump)


def sha(value: object) -> str:
    if not matches(release.SHA, value):
        raise ValueError("Expected a complete commit or tree SHA.")
    return cast("str", value)


def main_head(api: release.Api) -> str:
    return sha(field(api.get("git/ref/heads/main"), "object", "sha"))


def contents(api: release.Api, path: str, commit: str) -> str:
    result = api.get(f"contents/{path}?ref={commit}")
    encoded = field(result, "content")
    if field(result, "encoding") != "base64" or not isinstance(encoded, str):
        raise ValueError(f"Missing {path} at the requested commit.")
    return base64.b64decode(encoded.replace("\n", ""), validate=True).decode("utf-8")


def package_version(api: release.Api, commit: str) -> str:
    package = tools.json_object(contents(api, "package.json", commit))
    version = package.get("version")
    if package.get("name") != PACKAGE or not matches(release.VERSION, version):
        raise ValueError("Invalid release package name or version.")
    return cast("str", version)


def optional(api: release.Api, endpoint: str) -> object:
    try:
        value = api.get(endpoint)
    except urllib.error.HTTPError as error:
        if error.code != 404:
            raise
        return None
    if not isinstance(value, dict):
        raise ValueError("Missing GitHub response.")
    return cast("release.Record", value)


def npm_published(version: str) -> bool:
    tools.semver(version)
    opener = urllib.request.build_opener(release.RejectRedirects())
    try:
        with opener.open(f"https://registry.npmjs.org/{PACKAGE}/{version}", timeout=20) as response:
            result: object = json.loads(response.read(4 * 1024 * 1024))
    except urllib.error.HTTPError as error:
        if error.code != 404:
            raise
        return False
    if field(result, "name") != PACKAGE or field(result, "version") != version:
        raise ValueError("npm returned inconsistent package metadata.")
    return True


def github_published(api: release.Api, version: str) -> bool | None:
    """Distinguish a partial upload from a release that was never created."""
    entry = optional(api, f"releases/tags/{version}")
    if entry is None:
        return None
    assets = field(entry, "assets")
    if (
        field(entry, "tag_name") != version
        or not isinstance(field(entry, "draft"), bool)
        or field(entry, "prerelease") is not False
        or not isinstance(assets, list)
    ):
        raise ValueError("The GitHub Release does not match a stable publication.")
    # Release Publish can finish an interrupted asset upload and publish its draft.
    if field(entry, "draft"):
        return False
    uploaded = {
        str(field(asset, "name"))
        for asset in cast("list[object]", assets)
        if field(asset, "state") == "uploaded" and safe_integer(field(asset, "size"))
    }
    return all(f"{PACKAGE}-{version}.{extension}" in uploaded for extension in ASSETS)


def managed_pull(pull: object, repo: str) -> Pull:
    number = field(pull, "number")
    ref = str(field(pull, "head", "ref"))
    version = ref.removeprefix("release/")
    body = str(field(pull, "body")).splitlines()
    if not (
        safe_integer(number)
        and field(pull, "state") == "open"
        and field(pull, "draft") is False
        and field(pull, "user", "login") == APP_LOGIN
        and field(pull, "user", "id") == APP_USER_ID
        and field(pull, "user", "type") == "Bot"
        and field(pull, "base", "ref") == "main"
        and field(pull, "base", "repo", "full_name") == repo
        and field(pull, "head", "repo", "full_name") == repo
        and ref.startswith("release/")
        and matches(release.VERSION, version)
        and field(pull, "title") == f"release: {version}"
        and WEEKLY in body
        and release.MARKER in body
    ):
        raise ValueError(
            "A release PR is open without weekly ownership. A maintainer must resolve it."
        )
    return Pull(cast("int", number), version, sha(field(pull, "head", "sha")))


def release_prs(api: release.Api, repo: str) -> list[Pull]:
    pulls = [
        managed_pull(pull, repo)
        for pull in api.pages("pulls?state=open")
        if str(field(pull, "head", "ref")).casefold().startswith("release/")
        or re.match(r"^release(?:\s*:|\s+v?\d)", str(field(pull, "title")).strip(), re.IGNORECASE)
        or release.MARKER in str(field(pull, "body")).splitlines()
    ]
    if len({pull.version for pull in pulls}) != len(pulls):
        raise ValueError("Multiple release PRs target the same version.")
    return pulls


def require_unused_head(api: release.Api, repo: str, version: str) -> None:
    """Recover an interrupted push only if the branch has never had a PR on any base."""
    owner = repo.split("/")[0]
    if api.pages(f"pulls?state=all&head={owner}:release/{version}"):
        raise ValueError("The release branch belongs to an open or closed PR. Check it manually.")


def check_release_branch(api: release.Api, version: str, expected: str) -> str:
    """A weekly PR can keep its title and author even after a maintainer edits the branch."""
    ref = optional(api, f"git/ref/heads/release/{version}")
    head = sha(field(ref, "object", "sha")) if ref is not None else ""
    if expected and expected != head:
        raise ValueError("The release branch changed while checking its PR.")
    if not head:
        return ABSENT
    commit = api.get(f"git/commits/{head}")
    if (
        field(commit, "committer", "name") != COMMITTER
        or field(commit, "committer", "email") != COMMITTER_EMAIL
        or str(field(commit, "message")).rstrip("\n") != f"release: {version}\n\n{WEEKLY}"
    ):
        raise ValueError("A person owns the existing release branch. Check it manually.")
    return head


def validation(api: release.Api, repo: str, commit: str) -> tuple[str, str]:
    runs = [
        run
        for run in api.pages(f"actions/runs?head_sha={commit}", "workflow_runs")
        if field(run, "head_repository", "full_name") == repo
    ]
    latest = release.latest_validations(runs, commit, "main", repo)
    failures = [
        Path(path).name
        for path, run in latest.items()
        if run.get("status") == "completed"
        and (
            run.get("conclusion") not in ("success", "skipped")
            or (
                run.get("conclusion") == "skipped" and Path(path).name in release.REQUIRED_WORKFLOWS
            )
        )
    ]
    if failures:
        return "failed", f"Validation failed on {commit[:12]} in {', '.join(sorted(failures))}."
    state = release.validation_state(runs, commit, "main", repo)
    if state == "waiting":
        waiting = {
            Path(path).name for path, run in latest.items() if run.get("status") != "completed"
        }
        waiting.update(
            name for name in release.REQUIRED_WORKFLOWS if f".github/workflows/{name}" not in latest
        )
        return state, f"Validation waiting on {commit[:12]} for {', '.join(sorted(waiting))}."
    return state, f"Validation {state} on {commit[:12]}."


def recent_dispatchers(api: release.Api, workflow: str, now: datetime) -> Iterator[object]:
    # Reruns keep the original creation date. Cover the 35-day workflow lifetime
    # in small ranges because Actions limits each filtered search to 1,000 runs.
    # The bounds are inclusive, so six-day windows cover today and 35 prior dates.
    for days in range(0, 36, 6):
        upper = (now - timedelta(days=days)).date()
        lower = upper - timedelta(days=5)
        runs = api.pages(
            f"actions/workflows/{workflow}/runs?created={lower}..{upper}",
            "workflow_runs",
        )
        if len(runs) >= 1000:
            raise ValueError("Too many recent workflows to confirm the retry reservation.")
        yield from runs


def check_recent_dispatchers(api: release.Api) -> None:
    """Keep a claim reserved across the gap between dispatch and a visible publisher."""
    # Both senders share the same source concurrency group. A previous sender can
    # finish before its dispatch appears in Release Publish. Count its completed
    # workflow as a temporary reservation, even on cancellation or a lost response.
    # A rerun replaces its own previous attempt in the workflow listing.
    # The publisher can still be invisible after an accepted dispatch.
    current = os.environ.get("GITHUB_RUN_ID", "")
    if not current.isdecimal() or os.environ.get("GITHUB_RUN_ATTEMPT") != "1":
        raise ValueError("Start a fresh weekly run to retry an existing publication claim.")
    now = datetime.now(UTC)
    cutoff = now - timedelta(minutes=15)
    for workflow in ("release-auto-publish.yml", "release-weekly.yml"):
        for run in recent_dispatchers(api, workflow, now):
            if field(run, "status") != "completed":
                if workflow == "release-weekly.yml" and str(field(run, "id")) == current:
                    continue
                raise ValueError(
                    f"Another dispatcher ({workflow}) is still active. Check it before retrying."
                )
            stamp = datetime.fromisoformat(str(field(run, "updated_at")))
            if stamp.tzinfo is None:
                raise ValueError("Missing time zone on a previous release dispatcher.")
            if stamp >= cutoff:
                if workflow == "release-weekly.yml":
                    run_id = field(run, "id")
                    if not safe_integer(run_id):
                        raise ValueError("Invalid previous weekly workflow ID.")
                    retries = [
                        job
                        for job in api.pages(f"actions/runs/{run_id}/jobs?filter=all", "jobs")
                        if field(job, "name") == "Resume publication of the exact release commit"
                    ]
                    if retries and all(field(job, "conclusion") == "skipped" for job in retries):
                        continue
                raise ValueError(
                    f"A recent dispatcher ({workflow}) reserves this claim for 15 minutes. "
                    "Check Release Publish before retrying."
                )


def release_source(
    api: release.Api, repo: str, base: str, version: str, *, has_publication: bool
) -> tuple[str, str, str]:
    owner = repo.split("/")[0]
    rows = api.pages(f"pulls?state=closed&base=main&head={owner}:release/{version}")
    candidates = release.release_pulls(rows, version, "main", repo)
    if len(candidates) != 1 or not safe_integer(field(candidates[0], "number")):
        raise ValueError("No unique merged release PR with automatic publication enabled.")
    source = sha(field(candidates[0], "merge_commit_sha"))
    if source != base:
        comparison = api.get(f"compare/{source}...{base}")
        if field(comparison, "merge_base_commit", "sha") != source:
            raise ValueError("The earlier release is not in main history.")
    if package_version(api, source) != version:
        raise ValueError("The earlier release commit has a different package version.")
    tag = optional(api, f"git/ref/tags/{version}")
    if tag is None and has_publication:
        raise ValueError(
            "Published artifacts exist without a release tag. Check the source manually."
        )
    if tag is not None:
        target = field(tag, "object")
        if field(target, "type") == "tag":
            target = field(api.get(f"git/tags/{sha(field(target, 'sha'))}"), "object")
        if field(target, "type") != "commit" or field(target, "sha") != source:
            raise ValueError("The release tag conflicts with the merged release commit.")
    claim = optional(api, f"git/ref/tags/release-publish-claims/{version}")
    if claim is not None and field(claim, "object", "sha") != source:
        raise ValueError("The publication claim is for a different source.")
    if claim is not None:
        check_recent_dispatchers(api)
    return source, str(field(candidates[0], "number")), source if claim is not None else ""


def decide(api: release.Api, repo: str) -> Decision:
    plan = Decision("blocked", "Unable to inspect release state.")
    try:
        base = main_head(api)
        current = package_version(api, base)
        plan = replace(classify(contents(api, "CHANGELOG.md", base), current), base=base)
        pulls = release_prs(api, repo)
        npm = npm_published(current)
        github = github_published(api, current)
        published = npm and github
        if not published:
            plan = Decision("retry", "The current publication is incomplete.", current, base=base)
        publish_runs = api.pages(
            "actions/workflows/release.yml/runs?event=workflow_dispatch", "workflow_runs"
        )
        if any(field(run, "status") != "completed" for run in publish_runs):
            plan = replace(plan, action="skip", reason="Release Publish is already running.")
        if plan.action == "retry":
            source, original, claim = release_source(
                api, repo, base, current, has_publication=npm or github is not None
            )
            plan = replace(plan, source=source, pull=original, claim=claim)
        elif plan.action == "prepare":
            if optional(api, f"git/ref/tags/{plan.version}") is not None:
                raise ValueError("The proposed version already has a tag.")
            if optional(api, f"git/ref/tags/release-publish-claims/{plan.version}") is not None:
                raise ValueError("The proposed version already has a publication claim.")
            if optional(api, f"releases/tags/{plan.version}") is not None:
                raise ValueError("The proposed version already has a GitHub Release.")
            if npm_published(plan.version):
                raise ValueError("The proposed version is already on npm.")
            # Prepare would close these PRs after opening the replacement.
            for prior in pulls:
                if prior.version != plan.version:
                    check_release_branch(api, prior.version, prior.head)
            existing = next((pull for pull in pulls if pull.version == plan.version), None)
            if existing is None:
                require_unused_head(api, repo, plan.version)
            else:
                plan = replace(plan, action="resume", pull=str(existing.number))
            branch_head = check_release_branch(api, plan.version, existing.head if existing else "")
            plan = replace(plan, branch_head=branch_head)
        for commit in dict.fromkeys([base, plan.source or base]):
            state, detail = validation(api, repo, commit)
            if state != "passed":
                return replace(plan, action="blocked", reason=detail)
    except (OSError, ValueError) as error:
        return replace(plan, action="blocked", reason=str(error))
    return plan


def outputs(values: Mapping[str, str]) -> None:
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8", newline="\n") as stream:
        for key, value in values.items():
            if "\n" in value or "\r" in value:
                raise ValueError("A workflow output contained a line break.")
            print(f"{key}={value}", file=stream)


def main() -> None:
    repo = os.environ["GITHUB_REPOSITORY"]
    plan = decide(release.GitHubApi(repo, os.environ["GITHUB_TOKEN"]), repo)
    if plan.base and plan.base != os.environ["GITHUB_SHA"]:
        plan = replace(
            plan, action="blocked", reason="Main changed since this run started. Run again."
        )
    active = enabled(os.environ)
    print(f"{'Enabled' if active else 'Preview'} {plan.action} {plan.version}. {plan.reason}")
    outputs({**asdict(plan), "execute": str(active).lower()})


if __name__ == "__main__":
    main()
