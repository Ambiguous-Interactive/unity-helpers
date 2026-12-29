"""Exercise the weekly planner and protected delivery with local Git and fake services."""

from __future__ import annotations

import base64
import io
import json
import os
import re
import shutil
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from datetime import UTC, datetime, timedelta
from email.message import Message
from pathlib import Path
from typing import cast

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import release_automation as release
import weekly_delivery as delivery
import weekly_release as weekly
from github_expression import evaluate
from release_automation import field

ROOT = Path(__file__).resolve().parents[2]
REPO = "fixture/unity-helpers"
BASE = "a" * 40
SOURCE = "b" * 40
HEAD = "c" * 40
TREE = "d" * 40
LANDED = "e" * 40
MOVED = "f" * 40
CURRENT = "3.8.0"
TARGET = "3.9.0"
BODY = f"{release.MARKER}\n{weekly.WEEKLY}\n"
PULL = weekly.Pull(47, TARGET, HEAD)
NOTES = "## [Unreleased]\n### Added\n- One feature\n\n## [3.8.0]\n### Removed\n- Old entry\n"
PRODUCTION = {
    "GITHUB_REF": "refs/heads/main",
    "GITHUB_EVENT_NAME": "schedule",
    "GITHUB_REF_PROTECTED": "true",
    "AUTO_RELEASE_ENABLED": "true",
}


@pytest.mark.parametrize(
    ("notes", "bump", "version"),
    [
        ("", "", "3.8.0"),
        ("### Changed\n### Other", "", "3.8.0"),
        ("### Other\n<!--\n- Hidden\n-->", "", "3.8.0"),
        ("### Other\n  <!-- example\n- Hidden\n  -->\n### Fixed\n- A", "patch", "3.8.1"),
        ("### Added\n~~~text\n- Hidden\n~~~", "", "3.8.0"),
        ("### Fixed\n- A\n~~~text\n### Removed\n- Hidden\n~~~", "patch", "3.8.1"),
        ("### Fixed\n- A <!-- note -->\n### Added\n- B", "minor", TARGET),
        ("### Fixed\n- <!-- note --> **Breaking:** B", "major", "4.0.0"),
        ("### Fixed\n- Parse `<!--`.\n### Removed\n- Drop `-->`.", "major", "4.0.0"),
        ("### Fixed\n- Parse `<!--`.\n### Added\n- Emit `-->`.", "minor", TARGET),
        ("### Fixed\n- Parse `<!--`.\n- **Breaking:** Drop `-->`.", "major", "4.0.0"),
        ("### Fixed\n- A", "patch", "3.8.1"),
        ("### Changed\n* A", "patch", "3.8.1"),
        ("### Security\n+ A", "patch", "3.8.1"),
        ("### Added\n- A", "minor", TARGET),
        ("### Deprecated\n- A", "minor", TARGET),
        ("### Removed\n- A", "major", "4.0.0"),
        ("### Changed\n* **Breaking:** A", "major", "4.0.0"),
        ("### Changed\n- A **Breaking:** B", "patch", "3.8.1"),
        ("### Fixed\n- A\n### Added\n- B\n### Security\n- C", "minor", TARGET),
        ("### Fixed\n- A\n\n ### Removed\n- B", "major", "4.0.0"),
        ("### Fixed\n- A\n\n  ### Added\n- B", "minor", TARGET),
        ("### Fixed\n- A\n\n   ###\tRemoved ###\n- B", "major", "4.0.0"),
        (" ### Added\n- A\n  More\n  ### Fixed\n- B", "minor", TARGET),
        ("### Removed\n- A\n### Added\n- B", "major", "4.0.0"),
        ("### Added\n- A\n  More\n### Unknown", "minor", TARGET),
    ],
)
def test_changelog_policy(notes: str, bump: str, version: str) -> None:
    result = weekly.classify(f"## [Unreleased]\n{notes}\n## [3.8.0]\n### Removed\n- Old", CURRENT)
    assert result.bump == bump
    assert result.version == version
    assert result.action == ("prepare" if bump else "skip")


@pytest.mark.parametrize(
    "notes",
    [
        "### Unknown\n- A",
        "- Unexpected",
        "### Added\nUnknown",
        "## [Unreleased]",
        "### Unknown\n- **Breaking:** A",
        "### Fixed\n- A\n\n ### Unknown\n- B",
        "### Fixed\n- A\n\n   ### Unknown\n- B",
        "### Fixed\n- A\n\n    ### Removed\n- B",
        "### Fixed\n- A\n\n\t### Removed\n- B",
        "### Fixed\n- A\n\n  ## [Unreleased]\n- B",
        "### Fixed\n- A\n\n  #### Removed\n- B",
        "### Fixed\n- Parse `<!--`.\n### Unknown\n- Drop `-->`.",
        "### Fixed\n- A\n\n## Unknown\n- B",
        "### Fixed\n- A\n\n## Removed\n- B",
        "### Fixed\n- A\n\n~~~text\n### Removed\n- B",
        "### Fixed\n- A\n\n<!--\n### Removed\n- B",
        "### Fixed\n- A\n\n<!--\n~~~\n-->\n### Removed\n- B\n<!--\n~~~\n-->",
        "### Fixed\n- A\n\n<!-- placeholder --> ### Removed\n- B",
        "### Fixed\n- A\n\n### Removed\n\n  1. Remove the API",
        "### Fixed\n- A\n\n### Removed\n  **Breaking:** Remove the API",
        "### Fixed\n- A\n\n### Unknown\n  Unexpected text",
        "### Fixed\n- A\n\n### Unknown\n  1) Unexpected change",
    ],
)
def test_ambiguous_notes_block(notes: str) -> None:
    with pytest.raises(ValueError, match="Unreleased"):
        weekly.classify(f"## [Unreleased]\n{notes}", CURRENT)


@pytest.mark.parametrize(
    "setting", [None, "", "TRUE", "True", " true", "true ", "1", "yes", "false", "true"]
)
@pytest.mark.parametrize(
    ("event", "operation", "active"),
    [
        ("schedule", "", True),
        ("workflow_dispatch", "run", True),
        ("workflow_dispatch", "preview", False),
        ("workflow_dispatch", "", False),
        ("push", "run", False),
    ],
)
def test_only_exact_opt_in_can_execute(
    setting: str | None, event: str, operation: str, active: bool
) -> None:
    env = {
        "GITHUB_REF": "refs/heads/main",
        "GITHUB_REF_PROTECTED": "true",
        "GITHUB_EVENT_NAME": event,
        "OPERATION": operation,
    }
    if setting is not None:
        env["AUTO_RELEASE_ENABLED"] = setting
    assert weekly.enabled(env) is (active and setting == "true")
    assert not weekly.enabled({**env, "GITHUB_REF": "refs/heads/Main"})
    assert not weekly.enabled({**env, "GITHUB_REF_PROTECTED": "false"})


def api_error(code: int) -> urllib.error.HTTPError:
    return urllib.error.HTTPError("https://example.invalid", code, "fixture", Message(), None)


def pull_record(pull: weekly.Pull = PULL, base: str = BASE) -> dict[str, object]:
    return {
        "number": pull.number,
        "state": "open",
        "draft": False,
        "user": {"login": weekly.APP_LOGIN, "type": "Bot", "id": weekly.APP_USER_ID},
        "base": {"ref": "main", "repo": {"full_name": REPO}, "sha": base},
        "head": {"ref": f"release/{pull.version}", "repo": {"full_name": REPO}, "sha": pull.head},
        "title": f"release: {pull.version}",
        "body": BODY,
        "mergeable": True,
        "mergeable_state": "clean",
    }


def workflow_run(path: str, commit: str = BASE, ident: int = 1) -> dict[str, object]:
    return {
        "path": f".github/workflows/{path}",
        "event": "push",
        "head_branch": "main",
        "repository": {"full_name": REPO},
        "head_repository": {"full_name": REPO},
        "head_sha": commit,
        "status": "completed",
        "conclusion": "success",
        "id": ident,
    }


def check_run(name: str, head: str = HEAD) -> dict[str, object]:
    return {
        "name": name,
        "head_sha": head,
        "app": {"id": 15368},
        "status": "completed",
        "conclusion": "success",
    }


def ref_object(commit: str) -> dict[str, object]:
    return {"object": {"type": "commit", "sha": commit}}


class Service(release.GitHubApi):
    def __init__(self) -> None:
        super().__init__(REPO, "fixture")
        self.main = BASE
        self.notes = NOTES
        self.pulls: list[dict[str, object]] = []
        self.history: list[dict[str, object]] = []
        self.prior = pull_record(weekly.Pull(11, CURRENT, SOURCE))
        self.prior.update(state="closed", merged_at="2026-12-20", merge_commit_sha=SOURCE)
        self.runs = {
            commit: [workflow_run(path, commit) for path in release.REQUIRED_WORKFLOWS]
            for commit in (BASE, SOURCE, MOVED)
        }
        self.registry = True
        self.target_npm = False
        self.target_release = False
        self.listed_releases: list[object] = []
        self.dispatcher_date = ""
        self.release: dict[str, object] | None = {
            "tag_name": CURRENT,
            "draft": False,
            "prerelease": False,
            "assets": [
                {"name": f"{weekly.PACKAGE}-{CURRENT}.{ext}", "state": "uploaded", "size": 32}
                for ext in weekly.ASSETS
            ],
        }
        self.refs: dict[str, object] = {f"tags/{CURRENT}": ref_object(SOURCE)}
        self.changelog_read = False
        self.published: list[object] = []
        self.writes: list[tuple[str, str, release.Record | None]] = []
        self.checks = [check_run(name) for name in delivery.REQUIRED]
        self.ancestor = SOURCE
        self.landed_tree = TREE
        self.target: Service | None = None
        self.strict: object = True
        self.preview = False
        self.prior_retry = False
        self.lost_response = False
        self.dispatchers: dict[str, list[object]] = {}
        self.deferred: list[str] = []

    def request(
        self, endpoint: str, method: str = "GET", body: release.Record | None = None
    ) -> object:
        if method == "GET":
            if endpoint == "git/ref/heads/main":
                return ref_object(self.main)
            if endpoint == f"git/tags/{HEAD}":
                return ref_object(SOURCE)
            if endpoint.startswith("git/ref/"):
                key = endpoint.removeprefix("git/ref/")
                for pull in self.pulls:
                    if key == f"heads/{field(pull, 'head', 'ref')}" and key not in self.refs:
                        return ref_object(weekly.sha(field(pull, "head", "sha")))
                if key not in self.refs:
                    raise api_error(404)
                return self.refs[key]
            if endpoint.startswith("releases?per_page=100&page="):
                offset = (int(endpoint.rsplit("=", 1)[1]) - 1) * 100
                return self.listed_releases[offset : offset + 100]
            if endpoint == f"releases/tags/{CURRENT}":
                if self.release is None:
                    raise api_error(404)
                return self.release
            if endpoint.startswith("releases/tags/"):
                if endpoint == f"releases/tags/{TARGET}" and self.target_release:
                    return {"tag_name": TARGET, "draft": False}
                raise api_error(404)
            if endpoint.startswith("contents/"):
                if endpoint.startswith("contents/package.json?ref="):
                    content = json.dumps({"name": weekly.PACKAGE, "version": CURRENT})
                else:
                    assert endpoint == f"contents/CHANGELOG.md?ref={self.main}"
                    self.changelog_read = True
                    content = self.notes
                return {
                    "encoding": "base64",
                    "content": base64.b64encode(content.encode()).decode(),
                }
            if endpoint == f"compare/{SOURCE}...{self.main}":
                return {"merge_base_commit": {"sha": self.ancestor}}
            if endpoint == "pulls/47/merge-async/12345678-1234-1234-1234-123456789abc":
                status = self.deferred.pop(0)
                assert self.target
                if status == "merged":
                    self.target.pulls[0].update(
                        merged=True, state="closed", merge_commit_sha=LANDED
                    )
                return {"status": status}
            if endpoint.startswith("pulls/"):
                return next(pull for pull in self.pulls if endpoint == f"pulls/{pull['number']}")
            if endpoint in (f"git/commits/{HEAD}", f"git/commits/{LANDED}", f"git/commits/{MOVED}"):
                return {
                    "committer": {
                        "name": "github-actions[bot]",
                        "email": "github-actions[bot]@users.noreply.github.com",
                    },
                    "message": f"release: {TARGET}\n\n{weekly.WEEKLY}\n",
                    "tree": {"sha": TREE if endpoint.endswith(HEAD) else self.landed_tree},
                    "parents": [{"sha": self.main}],
                }
        else:
            self.writes.append((method, endpoint, body))
            if endpoint == "git/refs":
                ref = str(field(body, "ref"))
                key = ref.removeprefix("refs/")
                if key in self.refs:
                    raise api_error(422)
                self.refs[key] = {"ref": ref, **ref_object(str(field(body, "sha")))}
                return self.refs[key]
            if endpoint == "actions/workflows/release.yml/dispatches":
                if self.lost_response:
                    raise TimeoutError("Accepted request, publisher still invisible")
                self.published.append({"status": "queued"})
                return None
            if method == "PUT" and endpoint == "pulls/47/merge-async":
                assert self.target
                if self.deferred:
                    return {"status": "pending", "uuid": "12345678-1234-1234-1234-123456789abc"}
                self.target.pulls[0].update(merged=True, state="closed", merge_commit_sha=LANDED)
                return {"status": "pending"}
            if method == "PATCH" and endpoint.startswith("pulls/"):
                return {"state": "closed"}
        raise AssertionError((method, endpoint))

    def pages(self, endpoint: str, key: str | None = None) -> list[object]:
        if endpoint == "releases":
            return super().pages(endpoint, key)
        if endpoint in ("actions/runs/82/jobs?filter=latest", "actions/runs/82/jobs?filter=all"):
            assert key == "jobs"
            retry_name = "Resume publication of the exact release commit"
            jobs: list[object] = [
                {"name": retry_name, "conclusion": "skipped" if self.preview else "success"}
            ]
            if self.prior_retry and endpoint.endswith("filter=all"):
                jobs.append({"name": retry_name, "conclusion": "failure"})
            return jobs
        if endpoint == "rules/branches/main":
            return [
                {"type": "deletion"},
                {
                    "type": "required_status_checks",
                    "parameters": {
                        "strict_required_status_checks_policy": self.strict,
                        "required_status_checks": [
                            {"context": "Unity CI Success", "integration_id": 15368},
                            {"context": "Repo Lint"},
                            {"context": "Contract Suites"},
                        ],
                    },
                },
            ]
        for name in ("release-weekly.yml", "release-auto-publish.yml"):
            if endpoint.startswith(f"actions/workflows/{name}/runs?") and "created=" in endpoint:
                assert key == "workflow_runs"
                if self.dispatcher_date:
                    dates = endpoint.split("created=")[1]
                    lower, _, upper = dates.partition("..")
                    if self.dispatcher_date < lower.removeprefix("%3E%3D") or (
                        upper and self.dispatcher_date > upper
                    ):
                        return []
                rows = self.dispatchers.get(name, [])
                if "status=completed" in endpoint:
                    return [row for row in rows if field(row, "status") == "completed"]
                return rows
        if endpoint.startswith("pulls?"):
            query = dict(urllib.parse.parse_qsl(endpoint.partition("?")[2], strict_parsing=True))
            assert set(query) <= {"state", "base", "head"}
            matches: list[object] = []
            for row in [*self.pulls, self.prior, *self.history]:
                if query["state"] not in ("all", row["state"]):
                    continue
                if "base" in query and query["base"] != field(row, "base", "ref"):
                    continue
                if "head" in query:
                    owner = str(field(row, "head", "repo", "full_name")).split("/")[0]
                    if query["head"] != f"{owner}:{field(row, 'head', 'ref')}":
                        continue
                matches.append(row)
            return matches
        if endpoint.startswith("actions/runs?head_sha="):
            assert key == "workflow_runs"
            return list(self.runs[endpoint.split("=")[1]])
        if endpoint.startswith("actions/workflows/release.yml/runs?"):
            return self.published
        if endpoint == f"commits/{HEAD}/check-runs?filter=latest":
            assert key == "check_runs"
            return list(self.checks)
        raise AssertionError(endpoint)


@pytest.fixture
def service(monkeypatch: pytest.MonkeyPatch) -> Service:
    api = Service()
    monkeypatch.setenv("GITHUB_RUN_ID", "73")
    monkeypatch.setenv("GITHUB_RUN_ATTEMPT", "1")

    def registry(version: str) -> bool:
        if version == CURRENT:
            return api.registry
        return api.target_npm and version == TARGET

    monkeypatch.setattr(weekly, "npm_published", registry)
    return api


@pytest.mark.parametrize(
    ("state", "action", "reason"),
    [
        ("ready", "prepare", "Minor bump"),
        ("red", "blocked", "unity-compatibility.yml"),
        ("pending", "blocked", "waiting"),
        ("moved", "blocked", "Main changed"),
    ],
)
def test_enabled_manual_preview_shows_the_version_but_cannot_write(
    service: Service,
    tmp_path: Path,
    monkeypatch: pytest.MonkeyPatch,
    state: str,
    action: str,
    reason: str,
) -> None:
    if state == "red":
        service.runs[BASE][1]["conclusion"] = "failure"
    elif state == "pending":
        service.runs[BASE][1]["status"] = "queued"
    elif state == "moved":
        service.main = MOVED
    output = tmp_path / "outputs"
    for key, value in {
        **PRODUCTION,
        "GITHUB_EVENT_NAME": "workflow_dispatch",
        "OPERATION": "preview",
        "GITHUB_TOKEN": "read-only",
        "GITHUB_REPOSITORY": REPO,
        "GITHUB_SHA": BASE,
        "GITHUB_OUTPUT": str(output),
    }.items():
        monkeypatch.setenv(key, value)
    monkeypatch.delenv("APP_TOKEN", raising=False)

    def readonly(repo: str, token: str) -> Service:
        assert (repo, token) == (REPO, "read-only")
        return service

    monkeypatch.setattr(release, "GitHubApi", readonly)
    weekly.main()
    values = dict(line.split("=", 1) for line in output.read_text(encoding="utf-8").splitlines())
    assert values["execute"] == "false"
    assert values["action"] == action
    assert values["version"] == TARGET
    assert values["branch_head"] == "absent"
    assert reason in values["reason"]
    for command in ("date", "submit", "retry", "wait", "merge"):
        monkeypatch.setattr(sys, "argv", ["weekly_delivery.py", command])
        assert delivery.main() == 1
    assert not service.writes


@pytest.mark.parametrize("value", ["one\ntwo", "one\rtwo"])
def test_invalid_output_cannot_enable_delivery(
    value: str, tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    output = tmp_path / "outputs"
    monkeypatch.setenv("GITHUB_OUTPUT", str(output))
    with pytest.raises(ValueError, match="line break"):
        weekly.outputs({"reason": value, "execute": "true"})
    assert not output.read_text(encoding="utf-8")


@pytest.mark.parametrize(
    ("scenario", "action", "version"),
    [
        ("complete", "prepare", TARGET),
        ("existing", "resume", TARGET),
        ("empty", "skip", CURRENT),
        ("unknown", "blocked", ""),
        ("npm", "retry", CURRENT),
        ("github", "retry", CURRENT),
        ("assets", "retry", CURRENT),
        ("draft-release", "retry", CURRENT),
        ("prerelease", "blocked", TARGET),
        ("empty-asset", "retry", CURRENT),
        ("partial-asset", "retry", CURRENT),
        ("both", "retry", CURRENT),
        ("retry-empty", "retry", CURRENT),
        ("active", "skip", CURRENT),
        ("prior-failure", "retry", CURRENT),
        ("manual", "blocked", TARGET),
        ("mismatched-source", "blocked", CURRENT),
        ("manual-hold", "blocked", CURRENT),
        ("tag-conflict", "blocked", CURRENT),
        ("missing-tag-npm", "blocked", CURRENT),
        ("missing-tag-github", "blocked", CURRENT),
        ("missing-tag-assets", "blocked", CURRENT),
        ("annotated", "retry", CURRENT),
        ("claim-conflict", "blocked", CURRENT),
        ("target-tag", "blocked", TARGET),
        ("source-failure", "blocked", CURRENT),
        ("missing-validation", "blocked", TARGET),
        ("red", "blocked", TARGET),
        ("older-red", "prepare", TARGET),
        ("later-red", "blocked", TARGET),
        ("pending", "blocked", TARGET),
        ("skipped", "blocked", TARGET),
        ("foreign-evidence", "blocked", TARGET),
    ],
)
def test_read_only_decisions(service: Service, scenario: str, action: str, version: str) -> None:
    current = service.runs[BASE]
    if scenario in {"npm", "both", "missing-tag-github", "missing-tag-assets"}:
        service.registry = False
    if scenario in {
        "github",
        "both",
        "retry-empty",
        "annotated",
        "missing-tag-npm",
        "active",
        "prior-failure",
        "mismatched-source",
        "manual-hold",
        "tag-conflict",
        "claim-conflict",
        "source-failure",
    }:
        service.release = None
    if scenario in {"empty", "retry-empty"}:
        service.notes = "## [Unreleased]\n"
    elif scenario == "unknown":
        service.notes = "## [Unreleased]\n### Other\n- A"
    elif scenario in {"assets", "missing-tag-assets"}:
        assert service.release
        service.release["assets"] = []
    elif scenario in {"draft-release", "prerelease"}:
        assert service.release
        service.release["draft" if scenario == "draft-release" else "prerelease"] = True
    elif scenario in {"empty-asset", "partial-asset"}:
        assert service.release
        asset = cast("list[dict[str, object]]", service.release["assets"])[-1]
        if scenario == "empty-asset":
            asset["size"] = 0
        else:
            asset["state"] = "starter"
    elif scenario == "active":
        service.published.append({"status": "in_progress"})
    elif scenario == "prior-failure":
        service.published.append({"status": "completed", "conclusion": "failure"})
    elif scenario == "existing":
        service.pulls.append(pull_record())
    elif scenario == "manual":
        service.pulls.append({**pull_record(), "body": release.MARKER})
    elif scenario == "mismatched-source":
        service.ancestor = MOVED
    elif scenario == "manual-hold":
        service.prior["body"] = "Publish manually"
    elif scenario == "annotated":
        service.refs[f"tags/{CURRENT}"] = {"object": {"type": "tag", "sha": HEAD}}
    elif scenario == "tag-conflict":
        service.refs[f"tags/{CURRENT}"] = ref_object(MOVED)
    elif scenario == "claim-conflict":
        service.refs[f"tags/release-publish-claims/{CURRENT}"] = ref_object(MOVED)
    elif scenario == "target-tag":
        service.refs[f"tags/{TARGET}"] = ref_object(MOVED)
    elif scenario == "source-failure":
        service.runs[SOURCE][1]["conclusion"] = "failure"
    elif scenario == "missing-validation":
        del current[1]
    elif scenario in {"red", "older-red"}:
        current[1]["conclusion"] = "failure"
        if scenario == "older-red":
            current.append(workflow_run("unity-compatibility.yml", ident=2))
    elif scenario == "later-red":
        current.append(
            {**workflow_run("unity-compatibility.yml", ident=2), "conclusion": "failure"}
        )
    elif scenario == "pending":
        current[1]["status"] = "queued"
    elif scenario == "skipped":
        current[1]["conclusion"] = "skipped"
    elif scenario == "foreign-evidence":
        current[1]["head_repository"] = {"full_name": "an-owner/fork"}
    if scenario.startswith("missing-tag-"):
        service.refs.clear()
    result = weekly.decide(service, REPO)
    assert (result.action, result.version) == (action, version)
    assert not service.writes
    if scenario in {"red", "source-failure"}:
        assert "unity-compatibility.yml" in result.reason
    if action == "retry":
        assert (result.source, result.pull) == (SOURCE, "11")


@pytest.mark.parametrize(
    "fault",
    ["person", "other-app", "marker", "title", "fork", "draft", "missing-source", "target-changed"],
)
def test_manual_or_untrusted_release_never_enters_automation(service: Service, fault: str) -> None:
    pull = pull_record()
    if fault == "person":
        pull["user"] = {"login": "person", "type": "User"}
    elif fault == "other-app":
        pull["user"] = {"login": weekly.APP_LOGIN, "type": "Bot", "id": 1}
    elif fault == "marker":
        pull["body"] = weekly.WEEKLY
    elif fault == "title":
        pull["title"] = "This is mine"
    elif fault == "fork":
        pull["head"] = {"ref": f"release/{TARGET}", "repo": {"full_name": "a/fork"}, "sha": HEAD}
    elif fault == "draft":
        pull["draft"] = True
    elif fault == "missing-source":
        pull["head"] = None
    else:
        pull["base"] = {"ref": "another", "repo": {"full_name": REPO}}
    service.pulls = [pull]
    assert weekly.decide(service, REPO).action == "blocked"
    assert not service.writes


@pytest.mark.parametrize("code", [200, 403, 404, 429, 500])
def test_npm_only_treats_a_real_404_as_absent(monkeypatch: pytest.MonkeyPatch, code: int) -> None:
    class Registry:
        def open(self, url: str, timeout: int) -> io.BytesIO:
            assert url == f"https://registry.npmjs.org/{weekly.PACKAGE}/{CURRENT}"
            assert timeout > 0
            if code != 200:
                raise api_error(code)
            return io.BytesIO(json.dumps({"name": weekly.PACKAGE, "version": CURRENT}).encode())

    def open_registry(handler: object) -> Registry:
        assert isinstance(handler, release.RejectRedirects)
        return Registry()

    monkeypatch.setattr(urllib.request, "build_opener", open_registry)
    if code in (200, 404):
        assert weekly.npm_published(CURRENT) is (code == 200)
    else:
        with pytest.raises(urllib.error.HTTPError):
            weekly.npm_published(CURRENT)


@pytest.mark.parametrize(
    "outcome",
    ["pending", "missing", "foreign", "wrong-sha", "failure", "cancelled", "skipped", "duplicate"],
)
def test_required_checks_on_the_exact_head(service: Service, outcome: str) -> None:
    service.pulls = [pull_record()]
    if outcome == "missing":
        service.checks.pop()
    elif outcome == "foreign":
        service.checks[2]["app"] = {"id": 1}
    elif outcome == "wrong-sha":
        service.checks[1]["head_sha"] = MOVED
    elif outcome == "pending":
        service.checks[0]["status"] = "in_progress"
    elif outcome == "duplicate":
        service.checks.append(service.checks[0])
    else:
        service.checks[0]["conclusion"] = outcome
    if outcome in {"pending", "missing", "wrong-sha", "foreign"}:
        waits: list[float] = []

        def complete(seconds: float) -> None:
            waits.append(seconds)
            service.checks = [check_run(name) for name in delivery.REQUIRED]

        assert (
            delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True, sleep=complete)
            is None
        )
        assert waits == [30]
    else:
        with pytest.raises(ValueError, match=r"Ambiguous|failed"):
            delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True)
    assert service.writes == []


@pytest.mark.parametrize(
    "outcome", ["pending", "unstable", "failure", "cancelled", "skipped", "neutral"]
)
def test_later_checks_do_not_hide_a_red_or_incomplete_head(service: Service, outcome: str) -> None:
    service.pulls = [pull_record()]
    extra = check_run("Additional CI")
    service.checks.append(extra)
    if outcome == "pending":
        extra.update(status="queued", conclusion=None)
    elif outcome == "unstable":
        service.pulls[0]["mergeable_state"] = "unstable"
    else:
        extra["conclusion"] = outcome
    if outcome in ("failure", "cancelled"):
        with pytest.raises(ValueError, match="Additional CI"):
            delivery.ready(service, REPO, PULL, BASE)
    else:
        assert delivery.ready(service, REPO, PULL, BASE) is (outcome in ("skipped", "neutral"))
        extra.update(status="completed", conclusion="success")
        service.pulls[0]["mergeable_state"] = "clean"
        assert delivery.ready(service, REPO, PULL, BASE)
    extra["status"] = "in_progress"
    service.checks[1]["conclusion"] = "cancelled"
    with pytest.raises(ValueError, match="Required check Repo Lint"):
        delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True)
    assert not service.writes


@pytest.mark.parametrize("state", ["absent", "queued", "in_progress"])
def test_preview_names_the_checks_still_needed_on_main(service: Service, state: str) -> None:
    if state == "absent":
        del service.runs[BASE][1]
    else:
        service.runs[BASE][1].update(status=state, conclusion=None)
    service.runs[BASE][0].update(status="queued", conclusion=None)
    plan = weekly.decide(service, REPO)
    assert plan.action == "blocked"
    assert plan.version == TARGET
    assert "waiting" in plan.reason
    assert "unity-compatibility.yml" in plan.reason
    assert "unity-tests.yml" in plan.reason
    assert "repo-lint.yml" not in plan.reason
    assert not service.writes


def test_newest_failed_validation_on_page_two_blocks_delivery() -> None:
    pages: list[str] = []

    class Evidence(release.GitHubApi):
        def get(self, endpoint: str) -> object:
            pages.append(endpoint)
            if endpoint.endswith("page=1"):
                rows = [workflow_run(path) for path in release.REQUIRED_WORKFLOWS]
                rows.extend([{**rows[0], "event": "workflow_run"}] * (100 - len(rows)))
                return {"workflow_runs": rows}
            assert endpoint.endswith("page=2")
            failure = {**workflow_run("unity-compatibility.yml", ident=2), "conclusion": "failure"}
            return {"workflow_runs": [failure]}

    state, detail = weekly.validation(Evidence(REPO, "fixture"), REPO, BASE)
    assert pages == [f"actions/runs?head_sha={BASE}&per_page=100&page={i}" for i in (1, 2)]
    assert state == "failed"
    assert "unity-compatibility.yml" in detail


@pytest.mark.parametrize("during_plan", [False, True])
def test_second_main_movement_stops_refresh(
    service: Service, monkeypatch: pytest.MonkeyPatch, during_plan: bool
) -> None:
    service.main = MOVED

    def advance(_seconds: float) -> None:
        assert service.main == MOVED
        service.main = SOURCE

    if during_plan:
        original = weekly.decide

        def moved_plan(api: release.Api, repo: str) -> weekly.Decision:
            advance(0)
            return original(api, repo)

        monkeypatch.setattr(weekly, "decide", moved_plan)
    else:
        service.runs[MOVED][0]["status"] = "in_progress"
    with pytest.raises(ValueError, match="moved again"):
        delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True, sleep=advance)
    assert not service.writes


def test_new_main_requires_fresh_preparation_and_checks(service: Service) -> None:
    service.main = MOVED
    service.pulls = [pull_record(base=MOVED)]
    service.runs[MOVED][2]["status"] = "in_progress"
    waits: list[float] = []

    def complete(seconds: float) -> None:
        waits.append(seconds)
        service.runs[MOVED][2]["status"] = "completed"

    plan = delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True, sleep=complete)
    assert plan
    assert (plan.base, plan.action) == (MOVED, "resume")
    assert plan.branch_head == PULL.head
    assert waits == [30]
    service.notes = "## [Unreleased]\n### Removed\n- Remove a feature"
    major = delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True)
    assert major
    assert (major.bump, major.version) == ("major", "4.0.0")
    assert major.branch_head == "absent"
    with pytest.raises(ValueError, match="moved again"):
        delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=False)
    service.runs[MOVED][0]["conclusion"] = "failure"
    with pytest.raises(ValueError, match=r"unity-tests\.yml"):
        delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True)
    with pytest.raises(ValueError, match="Timed out"):
        delivery.wait_for_checks(service, REPO, PULL, BASE, refresh=True, timeout=0)
    assert not service.writes


@pytest.mark.parametrize("strict", [False, None, "true"])
def test_merge_requires_server_enforced_up_to_date_main(service: Service, strict: object) -> None:
    service.strict = strict
    service.pulls = [pull_record()]
    app = Service()
    app.target = service
    with pytest.raises(ValueError, match="up to date"):
        delivery.merge(service, app, REPO, PULL, BASE)
    assert not app.writes


@pytest.mark.parametrize("outcome", ["merged", "failed", "timed out", "moved"])
def test_async_receipt_is_polled_without_resubmission(
    service: Service, monkeypatch: pytest.MonkeyPatch, outcome: str
) -> None:
    service.pulls = [pull_record()]
    app = Service()
    app.target = service
    app.deferred = (
        ["pending"] * 60
        if outcome == "timed out"
        else ["pending", "merged" if outcome == "moved" else outcome]
    )
    calls: list[float] = []

    def delay(seconds: float) -> None:
        calls.append(seconds)
        if outcome == "moved":
            service.main = MOVED

    monkeypatch.setattr(time, "sleep", delay)
    if outcome == "merged":
        assert delivery.merge(service, app, REPO, PULL, BASE) == LANDED
    else:
        with pytest.raises(ValueError, match=r"refused|did not confirm|differs from"):
            delivery.merge(service, app, REPO, PULL, BASE)
    assert len(calls) == (60 if outcome == "timed out" else 2)
    assert len(app.writes) == 1
    assert not service.writes


@pytest.mark.parametrize("outcome", ["merged", "failed", "error", "wrong-tree", "wrong-base"])
def test_last_merge_poll_checks_the_receipt_and_squash(
    service: Service, monkeypatch: pytest.MonkeyPatch, outcome: str
) -> None:
    service.pulls = [pull_record()]
    app = Service()
    app.target = service
    refused = outcome in ("failed", "error")
    app.deferred = ["pending"] * 59 + [outcome if refused else "merged"]
    calls: list[float] = []

    def delay(seconds: float) -> None:
        calls.append(seconds)
        if len(calls) == 60:
            if outcome == "wrong-base":
                service.main = MOVED
            elif outcome == "wrong-tree":
                service.landed_tree = MOVED

    monkeypatch.setattr(time, "sleep", delay)
    if outcome == "merged":
        assert delivery.merge(service, app, REPO, PULL, BASE) == LANDED
    else:
        with pytest.raises(ValueError, match="refused" if refused else "differs from"):
            delivery.merge(service, app, REPO, PULL, BASE)
    assert calls == [3] * 60
    assert not app.deferred
    assert len(app.writes) == 1
    assert not service.writes


@pytest.mark.parametrize("conflict", ["claim", "npm", "release"])
@pytest.mark.parametrize("resume", [False, True])
def test_reserved_target_stops_preparation_and_final_merge(
    service: Service, conflict: str, resume: bool
) -> None:
    if resume:
        service.pulls = [pull_record()]
    assert weekly.decide(service, REPO).action == ("resume" if resume else "prepare")
    if conflict == "claim":
        service.refs[f"tags/release-publish-claims/{TARGET}"] = ref_object(MOVED)
    elif conflict == "release":
        service.target_release = True
    else:
        service.target_npm = True
    if resume:
        app = Service()
        app.target = service
        with pytest.raises(ValueError, match="proposed version"):
            delivery.merge(service, app, REPO, PULL, BASE)
        assert not app.writes
    decision = weekly.decide(service, REPO)
    assert decision.action == "blocked"
    assert decision.version == TARGET
    assert "proposed version" in decision.reason
    assert not service.writes


@pytest.mark.parametrize("reserved", [True, False])
def test_merge_checks_app_only_drafts_beyond_the_first_page(
    service: Service, reserved: bool
) -> None:
    service.pulls = [pull_record()]
    app = Service()
    app.target = service
    app.listed_releases = [{"tag_name": f"1.0.{index}", "draft": False} for index in range(100)]
    app.listed_releases.append({"tag_name": TARGET if reserved else "4.0.0", "draft": True})
    assert not service.pages("releases")
    assert weekly.optional(service, f"releases/tags/{TARGET}") is None
    assert weekly.decide(service, REPO).action == "resume"
    if reserved:
        with pytest.raises(ValueError, match="draft"):
            delivery.merge(service, app, REPO, PULL, BASE)
        assert not app.writes
    else:
        assert delivery.merge(service, app, REPO, PULL, BASE) == LANDED
        assert len(app.writes) == 1
    assert not service.writes


def test_expected_head_squash_and_landed_tree(service: Service) -> None:
    app = Service()
    service.pulls = [pull_record()]
    app.target = service
    assert delivery.merge(service, app, REPO, PULL, BASE) == LANDED
    assert app.writes == [
        (
            "PUT",
            "pulls/47/merge-async",
            {
                "merge_method": "squash",
                "merge_action": "default",
                "bypass_rules": False,
                "sha": HEAD,
                "commit_title": "release: 3.9.0",
            },
        )
    ]
    assert not service.writes
    service.pulls = [pull_record()]
    service.landed_tree = MOVED
    with pytest.raises(ValueError, match="differs from the tested tree"):
        delivery.merge(service, app, REPO, PULL, BASE)


@pytest.mark.parametrize(
    "fault", ["pr-head", "main", "checks", "review", "draft", "major", "claim", "pull-number"]
)
def test_changes_before_merge_stop_delivery(service: Service, fault: str) -> None:
    app = Service()
    pull = PULL
    service.pulls = [pull_record()]
    if fault == "pr-head":
        service.pulls = [pull_record(weekly.Pull(47, TARGET, MOVED))]
    elif fault == "main":
        service.main = MOVED
    elif fault == "review":
        service.pulls[0]["mergeable_state"] = "blocked"
    elif fault == "checks":
        service.checks[0]["conclusion"] = "failure"
    elif fault == "draft":
        service.pulls[0]["draft"] = True
    elif fault == "major":
        service.notes = "## [Unreleased]\n### Removed\n- An API"
        pull = weekly.Pull(47, "4.0.0", HEAD)
        service.pulls = [pull_record(pull)]
    elif fault == "claim":
        service.release = None
    elif fault == "pull-number":
        pull = weekly.Pull(48, TARGET, HEAD)
    with pytest.raises(ValueError, match=r"changed|failed|blocked"):
        delivery.merge(service, app, REPO, pull, BASE)
    assert not app.writes
    assert not service.writes


@pytest.mark.parametrize(
    "partial", ["before-claim", "after-claim", "tag", "npm", "github", "asset"]
)
def test_publication_retry_at_each_checkpoint(service: Service, partial: str) -> None:
    if partial in {"before-claim", "after-claim", "tag", "github"}:
        service.registry = False
    if partial in {"before-claim", "after-claim"}:
        service.refs.clear()
    if partial != "before-claim":
        service.refs[f"tags/release-publish-claims/{CURRENT}"] = ref_object(SOURCE)
    if partial == "asset":
        assert service.release
        service.release["assets"] = []
    elif partial != "github":
        service.release = None
    delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert len(service.writes) == (2 if partial == "before-claim" else 1)
    assert service.writes[-1] == (
        "POST",
        "actions/workflows/release.yml/dispatches",
        {
            "ref": "main",
            "inputs": {
                "version": CURRENT,
                "source_ref": SOURCE,
                "export_only": "false",
                "allow_tag_recovery": "false",
            },
        },
    )
    with pytest.raises(ValueError, match="already running"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert sum(endpoint.endswith("dispatches") for _, endpoint, _ in service.writes) == 1


@pytest.mark.parametrize("age", [0, 4, 29])
@pytest.mark.parametrize("dispatcher", ["release-auto-publish.yml", "release-weekly.yml"])
def test_prior_dispatcher_reserves_retry_before_queued_run_is_visible(
    service: Service, dispatcher: str, age: int
) -> None:
    service.release = None
    service.refs[f"tags/release-publish-claims/{CURRENT}"] = ref_object(SOURCE)
    now = datetime.now(UTC)
    service.dispatcher_date = (now - timedelta(days=age)).date().isoformat()
    service.dispatchers[dispatcher] = [
        {"id": 82, "updated_at": now.isoformat(), "status": "completed"}
    ]
    with pytest.raises(ValueError, match="recent dispatcher"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert not service.writes
    assert weekly.decide(service, REPO).action == "blocked"
    if dispatcher == "release-weekly.yml":
        service.preview = True
        assert weekly.decide(service, REPO).action == "retry"
    # Even after the reservation expires, a visible publisher still excludes retries.
    service.dispatchers[dispatcher] = [
        {"updated_at": (now - timedelta(minutes=30)).isoformat(), "status": "completed"}
    ]
    service.published = [{"status": "queued"}]
    with pytest.raises(ValueError, match="already running"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert not service.writes
    service.published = [{"status": "completed", "conclusion": "failure"}]
    delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert len(service.writes) == 1


@pytest.mark.parametrize("visible", [False, True])
def test_same_run_after_lost_response_never_resends(
    service: Service, monkeypatch: pytest.MonkeyPatch, visible: bool
) -> None:
    service.release = None
    service.registry = False
    service.refs.clear()
    service.lost_response = True
    with pytest.raises(TimeoutError, match="publisher still invisible"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert not service.published
    assert len(service.writes) == 2
    assert service.writes[-1][1].endswith("dispatches")
    service.lost_response = False
    monkeypatch.setenv("GITHUB_RUN_ATTEMPT", "2")
    if visible:
        service.dispatchers["release-weekly.yml"] = [
            {"id": 73, "updated_at": datetime.now(UTC).isoformat(), "status": "in_progress"}
        ]
    with pytest.raises(ValueError, match="fresh weekly run"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert len(service.writes) == 2
    assert not service.published
    assert weekly.decide(service, REPO).action == "blocked"


@pytest.mark.parametrize("name", ["release-weekly.yml", "release-auto-publish.yml"])
def test_active_dispatcher_still_reserves_its_previous_attempt(service: Service, name: str) -> None:
    service.release = None
    service.refs[f"tags/release-publish-claims/{CURRENT}"] = ref_object(SOURCE)
    service.dispatchers[name] = [
        {"id": 82, "updated_at": datetime.now(UTC).isoformat(), "status": "in_progress"}
    ]
    with pytest.raises(ValueError, match="dispatcher"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert not service.writes


def test_skipped_rerun_does_not_hide_prior_dispatch(service: Service) -> None:
    service.release = None
    service.refs[f"tags/release-publish-claims/{CURRENT}"] = ref_object(SOURCE)
    service.preview = True
    service.prior_retry = True
    service.dispatchers["release-weekly.yml"] = [
        {"id": 82, "updated_at": datetime.now(UTC).isoformat(), "status": "completed"}
    ]
    with pytest.raises(ValueError, match="recent dispatcher"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert not service.writes


def test_fresh_run_can_retry_while_it_appears_in_active_runs(service: Service) -> None:
    service.release = None
    service.refs[f"tags/release-publish-claims/{CURRENT}"] = ref_object(SOURCE)
    service.dispatchers["release-weekly.yml"] = [
        {"id": 73, "updated_at": datetime.now(UTC).isoformat(), "status": "in_progress"}
    ]
    delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert len(service.writes) == 1
    assert len(service.published) == 1


def test_claim_appearing_during_the_final_plan_cannot_dispatch_twice(
    service: Service, monkeypatch: pytest.MonkeyPatch
) -> None:
    service.release = None
    decide = weekly.decide

    def race(api: release.Api, repo: str) -> weekly.Decision:
        plan = decide(api, repo)
        ref = f"refs/tags/release-publish-claims/{CURRENT}"
        service.refs[ref.removeprefix("refs/")] = {"ref": ref, **ref_object(SOURCE)}
        return plan

    monkeypatch.setattr(weekly, "decide", race)
    with pytest.raises(ValueError, match=r"claimed|claim changed"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert all(not endpoint.endswith("/dispatches") for _, endpoint, _ in service.writes)


def test_refresh_report_prefers_recomputed_action() -> None:
    jobs = field(workflow(), "jobs")
    assert field(jobs, "wait", "outputs", "action") == "${{ steps.wait.outputs.action }}"
    steps = cast("list[object]", field(jobs, "report", "steps"))
    assert (
        field(steps[0], "env", "DECISION")
        == "${{ needs.wait.outputs.action || needs.decide.outputs.action }}"
    )


@pytest.mark.parametrize(
    ("moved", "planned", "refreshed", "expected"),
    [
        (False, "", "", "47"),
        (True, "", "", ""),
        (True, "48", "", "48"),
        (True, "48", "49", "49"),
        (True, "", "49", "49"),
    ],
)
def test_report_links_only_the_pr_for_the_reported_version(
    moved: bool, planned: str, refreshed: str, expected: str
) -> None:
    jobs = field(workflow(), "jobs")
    steps = cast("list[object]", field(jobs, "report", "steps"))
    env = field(steps[0], "env")
    wait = {"base": MOVED, "version": TARGET, "pull": planned} if moved else {}
    wait_outputs = {
        key: evaluate(str(value), {"steps": {"wait": {"outputs": wait}}})
        for key, value in release.record(field(jobs, "wait", "outputs")).items()
    }
    context = {
        "needs": {
            "decide": {"outputs": {"version": "3.8.1", "pull": "47"}},
            "prepare": {"outputs": {"pull": "47"}},
            "wait": {"outputs": wait_outputs},
            "refresh": {"outputs": {"pull": refreshed}},
        }
    }
    assert evaluate(str(field(env, "VERSION")), context) == (TARGET if moved else "3.8.1")
    assert evaluate(str(field(env, "PR_NUMBER")), context) == expected


@pytest.mark.parametrize("complete", [False, True])
@pytest.mark.parametrize("state", ["failure", "pending"])
def test_active_publication_cannot_hide_unhealthy_main(
    service: Service, complete: bool, state: str
) -> None:
    if not complete:
        service.release = None
    service.published.append({"status": "in_progress"})
    if state == "failure":
        service.runs[BASE][1]["conclusion"] = "failure"
    else:
        service.runs[BASE][1]["status"] = "in_progress"
    decision = weekly.decide(service, REPO)
    assert decision.action == "blocked"
    assert "unity-compatibility.yml" in decision.reason
    assert not service.writes


def test_two_retry_workers_cannot_both_acquire_the_first_claim(
    service: Service, monkeypatch: pytest.MonkeyPatch
) -> None:
    service.release = None
    barrier = threading.Barrier(2, timeout=5)
    reserve = threading.Lock()
    claim = release.claim_publication

    def competing_claim(api: release.Api, version: str, source: str) -> str | None:
        barrier.wait()
        with reserve:
            return claim(api, version, source)

    monkeypatch.setattr(release, "claim_publication", competing_claim)

    def retry(_: int) -> str:
        try:
            delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
        except ValueError as error:
            return str(error)
        return "dispatched"

    with ThreadPoolExecutor(max_workers=2) as pool:
        outcomes = list(pool.map(retry, range(2)))
    assert sorted(outcomes) == ["Another run claimed this publication.", "dispatched"]
    assert sum(endpoint.endswith("dispatches") for _, endpoint, _ in service.writes) == 1


def test_no_retry_for_changed_or_unvalidated_source(service: Service) -> None:
    service.release = None
    for commit in (MOVED, HEAD):
        with pytest.raises(ValueError, match="decision changed"):
            delivery.retry(service, REPO, BASE, CURRENT, commit)
    service.runs[SOURCE].pop(1)
    with pytest.raises(ValueError, match="waiting"):
        delivery.retry(service, REPO, BASE, CURRENT, SOURCE)
    assert not service.writes


def workflow(file: str = "release-weekly.yml") -> release.Record:
    path = ROOT / ".github/workflows" / file
    return release.record(yaml.load(path.read_text(encoding="utf-8"), Loader=yaml.BaseLoader))  # noqa: S506 - BaseLoader constructs strings and collections only.


@pytest.mark.parametrize(
    ("event", "operation", "base", "setting", "protected", "allowed"),
    [
        ("workflow_dispatch", "", "", "", "true", True),  # Existing manual workflow
        ("workflow_dispatch", "preview", BASE, "true", "true", False),
        ("workflow_dispatch", "run", BASE, "true", "true", True),
        ("workflow_dispatch", "run", BASE, "true", "false", False),
        ("workflow_dispatch", "run", "", "true", "true", False),
        ("schedule", "run", BASE, "true", "true", True),
        ("schedule", "run", BASE, "true", "false", False),
        ("schedule", "run", BASE, "True", "true", False),
        ("schedule", "run", BASE, "", "true", False),
        ("schedule", "run", "bad", "true", "true", False),
        ("push", "run", BASE, "true", "true", False),
    ],
)
def test_reusable_workflow_admission_precedes_app_credentials(
    event: str, operation: str, base: str, setting: str, protected: str, allowed: bool
) -> None:
    shell = shutil.which("bash")
    assert shell
    job = field(workflow("release-prepare.yml"), "jobs", "prepare")
    steps = cast("list[object]", field(job, "steps"))
    guard = str(field(steps[0], "run"))
    result = subprocess.run(
        [shell, "-c", guard],
        check=False,
        timeout=10,
        capture_output=True,
        env={
            **PRODUCTION,
            "GITHUB_EVENT_NAME": event,
            "OPERATION": operation,
            "BASE_SHA": base,
            "DEFAULT_BRANCH": "main",
            "AUTO_RELEASE_ENABLED": setting,
            "GITHUB_REF_PROTECTED": protected,
        },
    )
    assert (result.returncode == 0) is allowed


def test_weekly_workflow_is_read_only_until_enabled_and_serializes_writers() -> None:
    config = workflow()
    assert field(config, "on", "schedule") == [{"cron": "37 5 * * 0"}]
    assert field(config, "on", "workflow_dispatch", "inputs", "operation", "default") == "preview"
    assert config["permissions"] == {}
    assert config["concurrency"] == {"group": "weekly-release", "cancel-in-progress": "false"}
    jobs = release.record(config["jobs"])
    assert set(jobs) == {"decide", "prepare", "wait", "refresh", "merge", "retry", "report"}
    assert field(jobs, "decide", "permissions") == {
        "contents": "read",
        "actions": "read",
        "pull-requests": "read",
    }
    guard = str(field(jobs, "decide", "if"))
    assert "github.event.repository.fork == false" in guard
    assert "github.ref_protected" in guard
    assert "refs/heads/main" in guard
    assert "secrets." not in str(jobs["decide"])
    assert field(jobs, "report", "permissions") == {}
    assert "always()" in str(field(jobs, "report", "if"))
    for name in ("prepare", "refresh", "merge", "retry"):
        assert "needs.decide.outputs.execute == 'true'" in str(field(jobs, name, "if"))
    for name in ("prepare", "refresh"):
        assert field(jobs, name, "uses") == "./.github/workflows/release-prepare.yml"
        assert set(release.record(field(jobs, name, "secrets"))) == {
            "AUTO_COMMIT_APP_ID",
            "AUTO_COMMIT_APP_PRIVATE_KEY",
        }
        assert field(jobs, name, "permissions") == field(jobs, "decide", "permissions")
    prepare = workflow("release-prepare.yml")
    assert field(prepare, "permissions") == field(jobs, "decide", "permissions")
    for caller, source, step_id in (("prepare", "decide", "plan"), ("refresh", "wait", "wait")):
        assert field(jobs, source, "outputs", "branch_head") == (
            "${{ steps." + step_id + ".outputs.branch_head }}"
        )
        assert field(jobs, caller, "with", "weekly_head") == (
            "${{ needs." + source + ".outputs.branch_head }}"
        )
    assert field(prepare, "on", "workflow_call", "inputs", "weekly_head") == {
        "type": "string",
        "required": "true",
    }
    assert field(prepare, "jobs", "prepare", "env", "PLANNED_HEAD") == "${{ inputs.weekly_head }}"
    submit_steps = cast("list[object]", field(prepare, "jobs", "prepare", "steps"))
    (submit_step,) = (step for step in submit_steps if field(step, "id") == "submit")
    assert field(submit_step, "env", "GITHUB_TOKEN") == "${{ github.token }}"
    assert field(jobs, "retry", "concurrency") == {
        "group": "release-auto-publish-${{ needs.decide.outputs.source }}",
        "cancel-in-progress": "false",
    }
    assert "!= 'major'" in str(field(jobs, "merge", "if"))
    assert "!= 'major'" in str(field(jobs, "wait", "if"))
    assert "write" not in str(field(jobs, "merge", "permissions"))
    steps = cast("list[object]", field(jobs, "merge", "steps"))
    assert "weekly_delivery.py wait" in str(field(steps[-3], "run"))
    assert field(steps[-3], "if") is None
    assert field(steps[-2], "id") == "app-token"
    assert field(steps[-1], "env", "APP_TOKEN") == "${{ steps.app-token.outputs.token }}"
    for job in jobs.values():
        for step in cast("list[object]", field(job, "steps") or []):
            uses = field(step, "uses")
            if isinstance(uses, str) and not uses.startswith("./"):
                assert re.search(r"@[a-f0-9]{40}$", uses)
            if str(uses).startswith("actions/checkout@"):
                assert field(step, "with", "persist-credentials") == "false"
    prepare = workflow("release-prepare.yml")
    assert set(release.record(prepare["on"])) == {"workflow_dispatch", "workflow_call"}
    assert field(prepare, "on", "workflow_call", "inputs", "auto_publish", "default") == "true"
    assert weekly.WEEKLY in str(field(prepare, "jobs", "prepare"))


@pytest.mark.parametrize(
    ("action", "bump", "mode", "moved", "failed", "expected"),
    [
        ("prepare", "minor", "fork", "", "", ""),
        ("retry", "", "preview", "", "", "decide report"),
        ("prepare", "minor", "preview", "", "", "decide report"),
        ("resume", "minor", "preview", "", "", "decide report"),
        ("skip", "", "run", "", "", "decide report"),
        ("blocked", "minor", "run", "", "", "decide report"),
        ("prepare", "major", "run", "", "", "decide prepare report"),
        ("resume", "major", "run", "", "", "decide prepare report"),
        ("retry", "", "run", "", "", "decide retry report"),
        ("prepare", "patch", "run", "", "", "decide prepare wait merge report"),
        ("resume", "minor", "run", "", "", "decide prepare wait merge report"),
        ("prepare", "minor", "run", "major", "", "decide prepare wait refresh report"),
        ("resume", "patch", "run", "minor", "", "decide prepare wait refresh merge report"),
        ("prepare", "patch", "run", "", "prepare", "decide prepare report"),
        ("prepare", "minor", "run", "", "wait", "decide prepare wait report"),
        ("prepare", "minor", "run", "minor", "refresh", "decide prepare wait refresh report"),
    ],
)
def test_weekly_job_conditions(
    action: str, bump: str, mode: str, moved: str, failed: str, expected: str
) -> None:
    jobs = release.record(workflow()["jobs"])
    github = {
        "event": {"repository": {"fork": mode == "fork"}},
        "ref": "refs/heads/main",
        "ref_protected": True,
    }
    outputs = {
        "decide": {"execute": str(mode != "preview").lower(), "action": action, "bump": bump},
        "wait": {"base": MOVED if moved else "", "bump": moved},
    }
    needs: dict[str, object] = {}
    ran: list[str] = []
    for name, job in jobs.items():
        dependencies = field(job, "needs")
        required = (
            [dependencies]
            if isinstance(dependencies, str)
            else cast("list[str]", dependencies or [])
        )
        success = all(field(needs, dependency, "result") == "success" for dependency in required)
        expression = str(field(job, "if"))
        # GitHub adds success() to job conditions unless a status function is present.
        eligible = success or "always()" in expression or "cancelled()" in expression
        result = "skipped"
        if eligible and evaluate(expression, {"github": github, "needs": needs}):
            ran.append(name)
            result = "failure" if failed == name else "success"
        needs[name] = {
            "result": result,
            "outputs": outputs.get(name, {}) if result == "success" else {},
        }
    assert ran == expected.split()


@pytest.mark.parametrize(
    ("action", "execute", "prepare", "retry", "merge", "bump", "result", "status"),
    [
        ("prepare", "false", "skipped", "skipped", "skipped", "minor", "No changes.", 0),
        ("skip", "true", "skipped", "skipped", "skipped", "", "Skipped", 0),
        (
            "prepare",
            "true",
            "success",
            "skipped",
            "skipped",
            "major",
            "Waiting for a maintainer",
            0,
        ),
        ("prepare", "true", "success", "skipped", "success", "minor", "Merged.", 0),
        ("retry", "true", "skipped", "success", "skipped", "", "Dispatched Release Publish", 0),
        ("blocked", "false", "skipped", "skipped", "skipped", "minor", "Blocked", 1),
        ("prepare", "true", "success", "skipped", "failure", "minor", "Blocked", 1),
        ("prepare", "true", "failure", "skipped", "skipped", "minor", "Blocked", 1),
    ],
)
def test_report_runs_the_real_shell(
    tmp_path: Path,
    action: str,
    execute: str,
    prepare: str,
    retry: str,
    merge: str,
    bump: str,
    result: str,
    status: int,
) -> None:
    shell = shutil.which("bash")
    assert shell
    steps = cast("list[object]", field(workflow(), "jobs", "report", "steps"))
    script = str(field(steps[0], "run"))
    summary = tmp_path / "summary.md"
    outcome = subprocess.run(
        [shell, "-c", script],
        check=False,
        capture_output=True,
        timeout=10,
        env={
            **os.environ,
            "GITHUB_STEP_SUMMARY": str(summary),
            "RESULTS": f"{prepare},{retry},{merge}",
            "GITHUB_SERVER_URL": "https://github.example.invalid",
            "GITHUB_REPOSITORY": REPO,
            "WAIT": "skipped",
            "REFRESH": "skipped",
            "SOURCE": "",
            "EXECUTE": execute,
            "DECISION": action,
            "BUMP": bump,
            "PREPARE": prepare,
            "RETRY": retry,
            "MERGE": merge,
            "VERSION": TARGET,
            "REASON": "fixture",
            "PR_NUMBER": "" if prepare == "failure" else "47",
        },
    )
    assert outcome.returncode == status
    text = summary.read_text(encoding="utf-8")
    if prepare == "failure":
        assert "prepare job ended in failure" in text
        assert "Release Prepare" in text
        assert "| PR | none |" not in text
        return
    reason = "merge job ended in failure" if merge == "failure" else "fixture"
    assert all(value in text for value in (action, reason, TARGET, f"{REPO}/pull/47", result))


class LocalBranch(Service):
    """Read a real file-based Git remote as the API would after a push."""

    def __init__(self) -> None:
        super().__init__()
        self.interrupt = ""

    def request(
        self, endpoint: str, method: str = "GET", body: release.Record | None = None
    ) -> object:
        if endpoint == "pulls/46":
            if method == "GET" and self.interrupt == "retarget":
                return {**self.pulls[0], "base": {"ref": "maintenance"}}
            if method == "PATCH" and self.interrupt == "close":
                raise OSError("Could not close the previous PR")
        if endpoint not in {f"git/ref/heads/release/{TARGET}", "pulls", "pulls/47"} and not (
            endpoint.startswith("git/commits/")
        ):
            return super().request(endpoint, method, body)
        branch = f"refs/heads/release/{TARGET}"
        head = delivery.git("ls-remote", "--heads", "origin", branch).partition("\t")[0]
        if method == "GET" and endpoint == f"git/ref/heads/release/{TARGET}":
            if not head:
                raise api_error(404)
            return ref_object(head)
        if method == "GET" and endpoint.startswith("git/commits/"):
            commit = weekly.sha(endpoint.removeprefix("git/commits/"))
            name, email, message = delivery.git(
                "show", "-s", "--format=%cn%x00%ce%x00%B", commit
            ).split("\0")
            return {"committer": {"name": name, "email": email}, "message": message}
        if method == "POST" and endpoint == "pulls":
            assert not any(field(p, "head", "ref") == f"release/{TARGET}" for p in self.pulls)
            assert body == {
                "base": "main",
                "head": f"release/{TARGET}",
                "title": f"release: {TARGET}",
                "body": BODY,
            }
            assert head
            if self.interrupt == "push":
                raise OSError("Stopped after push")
            pull = pull_record(weekly.Pull(47, TARGET, head), self.main)
            self.pulls.append(pull)
            if self.interrupt == "pr":
                raise OSError("Stopped after PR")
            return pull
        if method == "GET" and endpoint == "pulls/47":
            return pull_record(weekly.Pull(47, TARGET, head), self.main)
        return super().request(endpoint, method, body)

    def submit(self) -> weekly.Pull:
        self.runs.setdefault(
            self.main, [workflow_run(path, self.main) for path in release.REQUIRED_WORKFLOWS]
        )
        fetched = delivery.git(
            "for-each-ref", "--format=%(objectname)", f"refs/remotes/origin/release/{TARGET}"
        )
        return delivery.submit(self, self, REPO, self.main, TARGET, BODY, fetched or "absent")


def commit_notes(text: str, *, weekly_marker: bool = True, version: str = TARGET) -> str:
    Path("CHANGELOG.md").write_text(text, encoding="utf-8")
    delivery.git("add", "--", "CHANGELOG.md")
    delivery.git(
        "commit",
        "--allow-empty",
        "-m",
        f"release: {version}",
        "-m",
        weekly.WEEKLY if weekly_marker else "Manual release",
    )
    return delivery.git("rev-parse", "HEAD")


@pytest.fixture
def branch(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> LocalBranch:
    for name in list(os.environ):
        if name.startswith("GIT_"):
            monkeypatch.delenv(name)
    monkeypatch.setenv("GIT_CONFIG_GLOBAL", str(tmp_path / "no-global-config"))
    monkeypatch.setenv("GIT_ALLOW_PROTOCOL", "file")

    def installed(version: str) -> bool:
        return version == CURRENT

    monkeypatch.setattr(weekly, "npm_published", installed)
    monkeypatch.chdir(tmp_path)
    delivery.git("init", "--bare", "--initial-branch=main", "upstream.git")
    delivery.git("init", "--initial-branch=main", "work")
    monkeypatch.chdir(tmp_path / "work")
    delivery.git("remote", "add", "origin", str(tmp_path / "upstream.git"))
    delivery.git("config", "user.name", "github-actions[bot]")
    delivery.git("config", "user.email", "github-actions[bot]@users.noreply.github.com")
    delivery.git("commit", "--allow-empty", "-m", "initial")
    app = LocalBranch()
    app.main = delivery.git("rev-parse", "HEAD")
    delivery.git("switch", "--detach", app.main)
    return app


PREPARED = f"## [Unreleased]\n\n## [{TARGET}] - 2026-01-01\n\n### Added\n- New\n"


@pytest.mark.parametrize("interrupt", ["push", "pr", ""])
def test_resume_existing_branch_pr_and_refresh_changed_base(
    branch: LocalBranch, interrupt: str
) -> None:
    candidate = commit_notes(PREPARED)
    if interrupt:
        branch.interrupt = interrupt
        with pytest.raises(OSError, match="Stopped"):
            branch.submit()
        branch.interrupt = ""
    opened = branch.submit()
    assert opened == weekly.Pull(47, TARGET, candidate)
    assert delivery.release_date(TARGET, branch.main, candidate) == "2026-01-01"
    assert branch.submit() == opened
    assert len(branch.pulls) == 1

    delivery.git("switch", "main")
    branch.main = commit_notes(NOTES, weekly_marker=False)
    delivery.git("switch", "--detach", branch.main)
    generated = commit_notes(PREPARED + "- Later\n")
    updated = branch.submit()
    assert updated.number == opened.number
    assert updated.head != candidate
    assert delivery.git("rev-parse", f"{updated.head}^1") == branch.main
    assert delivery.git("rev-parse", f"{updated.head}^2") == candidate
    assert delivery.git("rev-parse", f"{updated.head}^{{tree}}") == delivery.git(
        "rev-parse", f"{generated}^{{tree}}"
    )
    assert delivery.git("for-each-ref", "--format=%(objectname)", "refs/tags") == ""


def test_draft_created_after_preparation_preserves_the_existing_tip(branch: LocalBranch) -> None:
    first = commit_notes(PREPARED)
    branch.submit()
    delivery.git("switch", "main")
    branch.main = commit_notes(NOTES, weekly_marker=False)
    delivery.git("switch", "--detach", branch.main)
    commit_notes(PREPARED + "- Later\n")
    branch.listed_releases.append({"tag_name": TARGET, "draft": True})
    with pytest.raises(ValueError, match="draft"):
        branch.submit()
    assert delivery.git("rev-parse", f"origin/release/{TARGET}") == first
    assert not branch.writes


@pytest.mark.parametrize("manual", [True, False])
def test_orphan_branch_must_be_the_exact_weekly_tree(branch: LocalBranch, manual: bool) -> None:
    old = commit_notes(PREPARED, weekly_marker=not manual)
    delivery.git("push", "origin", f"{old}:refs/heads/release/{TARGET}")
    delivery.git("switch", "--detach", branch.main)
    commit_notes(PREPARED + "- Unexpected\n")
    with pytest.raises(ValueError, match=r"person owns|differs from"):
        branch.submit()
    assert delivery.git("rev-parse", f"origin/release/{TARGET}") == old
    assert not branch.pulls


def test_obsolete_weekly_pr_retires_only_after_the_replacement_exists(branch: LocalBranch) -> None:
    old = commit_notes(PREPARED, version="3.8.1")
    delivery.git("switch", "--detach", branch.main)
    commit_notes(PREPARED)
    obsolete = weekly.Pull(46, "3.8.1", old)
    branch.pulls = [pull_record(obsolete)]
    branch.interrupt = "push"
    with pytest.raises(OSError, match="Stopped"):
        branch.submit()
    assert not branch.writes
    branch.interrupt = ""
    branch.submit()
    assert branch.writes == [("PATCH", "pulls/46", {"state": "closed"})]


@pytest.mark.parametrize("change", ["preserved-marker", "different-committer", "closed-pr"])
def test_weekly_branch_cannot_reauthorize_a_human_change(branch: LocalBranch, change: str) -> None:
    if change == "closed-pr":
        branch.history = [{**pull_record(), "state": "closed"}]
    else:
        if change == "different-committer":
            delivery.git("config", "user.name", "Maintainer")
        if change == "preserved-marker":
            commit_notes(PREPARED)
        edit = commit_notes(PREPARED + "- Manual edit")
        delivery.git("push", "origin", f"{edit}:refs/heads/release/{TARGET}")
        branch.pulls = [pull_record(weekly.Pull(47, TARGET, edit), branch.main)]
        delivery.git("switch", "--detach", branch.main)
        delivery.git("config", "user.name", "github-actions[bot]")
    commit_notes(PREPARED)
    with pytest.raises(ValueError, match=r"outside the weekly|person owns|closed PR"):
        branch.submit()
    assert not branch.writes


@pytest.mark.parametrize("state", ["open", "closed"])
def test_preview_respects_a_retargeted_release_pr(service: Service, state: str) -> None:
    changed = pull_record()
    changed.update(state=state, base={"ref": "maintenance", "repo": {"full_name": REPO}})
    service.history.append(changed)
    decision = weekly.decide(service, REPO)
    assert decision.action == "blocked"
    assert decision.version == TARGET
    assert not service.writes


@pytest.mark.parametrize("state", ["open", "closed"])
@pytest.mark.parametrize("moved", [True, False])
def test_retargeted_release_branch_cannot_be_reused(
    branch: LocalBranch, state: str, moved: bool
) -> None:
    old = commit_notes(PREPARED)
    delivery.git("push", "origin", f"{old}:refs/heads/release/{TARGET}")
    changed = pull_record(weekly.Pull(46, TARGET, old))
    changed.update(state=state, base={"ref": "maintenance", "repo": {"full_name": REPO}})
    branch.history.append(changed)
    if moved:
        delivery.git("switch", "main")
        branch.main = commit_notes(NOTES, weekly_marker=False)
        delivery.git("switch", "--detach", branch.main)
        commit_notes(PREPARED + "- Later\n")
    with pytest.raises(ValueError, match=r"ownership|closed PR"):
        branch.submit()
    assert delivery.git("rev-parse", f"origin/release/{TARGET}") == old
    assert not branch.pulls
    assert not branch.writes


@pytest.mark.parametrize(("listing", "reason"), [(1, "branch changed"), (2, "closed PR")])
def test_release_pr_opened_after_listing_blocks_orphan_recovery(
    branch: LocalBranch, monkeypatch: pytest.MonkeyPatch, listing: int, reason: str
) -> None:
    commit_notes(PREPARED)
    original = branch.pages
    seen = 0

    def appeared(endpoint: str, key: str | None = None) -> list[object]:
        nonlocal seen
        result = original(endpoint, key)
        if endpoint.startswith("pulls?state=open"):
            seen += 1
            if seen == listing:
                branch.history.append(pull_record())
        return result

    monkeypatch.setattr(branch, "pages", appeared)
    with pytest.raises(ValueError, match=reason):
        branch.submit()
    assert not delivery.git("for-each-ref", "--format=%(objectname)", "refs/remotes/origin")
    assert not branch.pulls
    assert not branch.writes


def test_new_head_with_a_manual_commit_never_pushes(branch: LocalBranch) -> None:
    delivery.git("config", "user.name", "Maintainer")
    commit_notes(PREPARED, weekly_marker=True)
    with pytest.raises(ValueError, match="person owns"):
        branch.submit()
    assert not branch.pulls
    assert not delivery.git("for-each-ref", "--format=%(objectname)", "refs/remotes/origin")


@pytest.mark.parametrize(
    ("version", "previous", "head"),
    [("main", "", HEAD), ("release/3.9.0", "", HEAD), (TARGET, "main", HEAD), (TARGET, "", "HEAD")],
)
def test_push_requires_a_release_version_and_complete_shas(
    branch: LocalBranch, version: str, previous: str, head: str
) -> None:
    with pytest.raises(ValueError, match=r"version|complete commit"):
        delivery.push_release(branch, version, previous, head)
    assert not delivery.git("ls-remote", "--heads", "origin")


@pytest.mark.parametrize("race", ["create", "delete", "replace", "same"])
def test_branch_change_during_push_keeps_the_maintainers_ref(
    branch: LocalBranch, monkeypatch: pytest.MonkeyPatch, race: str
) -> None:
    ref = f"refs/heads/release/{TARGET}"
    candidate = commit_notes(PREPARED)
    if race in {"delete", "replace"}:
        branch.submit()
        delivery.git("switch", "main")
        branch.main = commit_notes(NOTES, weekly_marker=False)
        delivery.git("switch", "--detach", branch.main)
        commit_notes(PREPARED + "- Updated\n")
    before = list(branch.pulls)
    original = delivery.git
    expected = "" if race == "delete" else candidate if race == "same" else branch.main
    changed = False

    def change_before_push(*args: str, token: str = "") -> str:
        nonlocal changed
        if args[0] == "push":
            assert not changed
            changed = True
            if race in {"delete", "replace"}:
                original("push", "origin", f":{ref}")
            if expected:
                original("push", "origin", f"{expected}:{ref}")
        return original(*args, token=token)

    monkeypatch.setattr(delivery, "git", change_before_push)
    with pytest.raises(ValueError, match=r"push|changed"):
        branch.submit()
    assert changed
    assert branch.pulls == before
    assert not branch.writes
    actual = original("ls-remote", "--heads", "origin", ref)
    assert actual == (f"{expected}\t{ref}" if expected else "")


def test_refresh_cannot_discard_the_previous_tip(
    branch: LocalBranch, monkeypatch: pytest.MonkeyPatch
) -> None:
    first = commit_notes(PREPARED)
    branch.submit()
    delivery.git("switch", "main")
    branch.main = commit_notes(NOTES, weekly_marker=False)
    delivery.git("switch", "--detach", branch.main)
    detached = commit_notes(PREPARED + "- Changed\n")
    original = delivery.git

    def lose_parent(*args: str, token: str = "") -> str:
        if args[0] == "push":
            pytest.fail("A non-fast-forward update must stop before push")
        if args[0] == "commit-tree":
            return detached
        return original(*args, token=token)

    monkeypatch.setattr(delivery, "git", lose_parent)
    with pytest.raises(ValueError, match=r"merge-base|fast-forward"):
        branch.submit()
    assert original("rev-parse", f"origin/release/{TARGET}") == first


@pytest.mark.parametrize("kind", ["branch", "current-pr", "obsolete-pr"])
@pytest.mark.parametrize("change", ["name", "email", "message"])
def test_preview_blocks_a_maintainer_commit_on_the_release_branch(
    service: Service, monkeypatch: pytest.MonkeyPatch, kind: str, change: str
) -> None:
    version = "3.8.1" if kind == "obsolete-pr" else TARGET
    if kind != "branch":
        service.pulls = [pull_record(weekly.Pull(47, version, HEAD))]
    service.refs[f"heads/release/{version}"] = ref_object(HEAD)
    original = service.get

    def changed(endpoint: str) -> object:
        if endpoint == f"git/commits/{HEAD}":
            return {
                "committer": {
                    "name": "Maintainer" if change == "name" else "github-actions[bot]",
                    "email": "user@example.org"
                    if change == "email"
                    else "github-actions[bot]@users.noreply.github.com",
                },
                "message": "Edited"
                if change == "message"
                else f"release: {version}\n\n{weekly.WEEKLY}",
            }
        return original(endpoint)

    monkeypatch.setattr(service, "get", changed)
    plan = weekly.decide(service, REPO)
    assert plan.action == "blocked"
    assert "release branch" in plan.reason
    assert plan.version == TARGET
    assert not service.writes


@pytest.mark.parametrize("major", [False, True])
@pytest.mark.parametrize(
    "change",
    [
        "claim",
        "failed",
        "pending",
        "publication",
        "publisher",
        "draft",
        "main",
        "retarget",
        "close",
        "unchanged",
    ],
)
def test_submit_rechecks_the_plan_after_the_build(
    branch: LocalBranch,
    service: Service,
    monkeypatch: pytest.MonkeyPatch,
    tmp_path: Path,
    major: bool,
    change: str,
) -> None:
    version = "4.0.0" if major else TARGET
    prepared_notes = PREPARED.replace(TARGET, version)
    if major:
        monkeypatch.setattr(sys.modules[__name__], "TARGET", version)
        service.notes = "## [Unreleased]\n### Removed\n- An API"
        prepared_notes = prepared_notes.replace("### Added\n- New", "### Removed\n- An API")
    service.main = branch.main
    service.runs[branch.main] = [
        workflow_run(path, branch.main) for path in release.REQUIRED_WORKFLOWS
    ]
    if change in ("retarget", "close"):
        old = commit_notes(PREPARED, version="3.8.1")
        branch.pulls = [pull_record(weekly.Pull(46, "3.8.1", old), branch.main)]
        branch.interrupt = change
        branch.notes = service.notes
        branch.runs[branch.main] = service.runs[branch.main]
        delivery.git("switch", "--detach", branch.main)
    prepared = commit_notes(prepared_notes, version=version)
    first = weekly.decide(service, REPO)
    assert first.action == "prepare"
    assert first.version == version
    if change == "claim":
        service.refs[f"tags/release-publish-claims/{version}"] = ref_object(MOVED)
    elif change == "failed":
        service.runs[branch.main][1]["conclusion"] = "failure"
    elif change == "pending":
        service.runs[branch.main][1]["status"] = "in_progress"
    elif change == "publication":
        service.refs[f"tags/{version}"] = ref_object(MOVED)
    elif change == "publisher":
        service.published.append({"status": "in_progress"})
    elif change == "draft":
        branch.listed_releases.append({"tag_name": version, "draft": True})
    elif change == "main":
        service.main = MOVED
    body = tmp_path / "body.md"
    body.write_text(BODY, encoding="utf-8")
    output = tmp_path / "outputs"
    summary = tmp_path / "report.md"
    for key, value in {
        **PRODUCTION,
        "BASE_SHA": branch.main,
        "VERSION": version,
        "BUMP": first.bump,
        "PLANNED_HEAD": first.branch_head,
        "GITHUB_STEP_SUMMARY": str(summary),
        "GITHUB_SERVER_URL": "https://github.example.invalid",
        "GITHUB_TOKEN": "reader",
        "GITHUB_REPOSITORY": REPO,
        "GITHUB_OUTPUT": str(output),
        "APP_TOKEN": "app",
        "PR_BODY": str(body),
    }.items():
        monkeypatch.setenv(key, value)

    def clients(repo: str, token: str) -> Service:
        assert repo == REPO
        if change in ("retarget", "close"):
            return branch
        return {"reader": service, "app": branch}[token]

    monkeypatch.setattr(release, "GitHubApi", clients)
    monkeypatch.setattr(sys, "argv", ["weekly_delivery.py", "submit"])
    if change == "unchanged":
        assert delivery.main() == 0
        assert not service.writes
        assert output.read_text(encoding="utf-8") == f"pull=47\nhead={prepared}\n"
        assert delivery.git("ls-remote", "--heads", "origin") == (
            f"{prepared}\trefs/heads/release/{version}"
        )
        return
    assert delivery.main() == 1
    assert not service.writes
    assert not branch.writes
    if change in ("retarget", "close"):
        assert [field(p, "number") for p in branch.pulls] == [46, 47]
        assert output.read_text(encoding="utf-8") == f"pull=47\nhead={prepared}\n"
        assert f"https://github.example.invalid/{REPO}/pull/47" in summary.read_text(
            encoding="utf-8"
        )
        branch.interrupt = ""
        monkeypatch.setenv("PLANNED_HEAD", prepared)
        assert delivery.main() == 0
        assert branch.writes == [("PATCH", "pulls/46", {"state": "closed"})]
        assert len(branch.pulls) == 2
        return
    assert not branch.pulls
    assert not output.exists()
    assert not delivery.git("ls-remote", "--heads", "origin")


def test_missing_plan_output_is_not_permission_to_create_a_branch(branch: LocalBranch) -> None:
    with pytest.raises(ValueError, match="release branch changed"):
        delivery.release_date(TARGET, branch.main, "")
    assert not branch.writes


@pytest.mark.parametrize("when", ["before-checkout", "after-checkout"])
@pytest.mark.parametrize("race", ["create", "delete", "replace"])
def test_prepare_cannot_adopt_changes_since_the_decision(
    branch: LocalBranch,
    monkeypatch: pytest.MonkeyPatch,
    tmp_path: Path,
    capsys: pytest.CaptureFixture[str],
    when: str,
    race: str,
) -> None:
    candidate = commit_notes(PREPARED)
    ref = f"refs/heads/release/{TARGET}"
    tracking = f"refs/remotes/origin/release/{TARGET}"
    branch.runs[branch.main] = [
        workflow_run(path, branch.main) for path in release.REQUIRED_WORKFLOWS
    ]
    if race != "create":
        delivery.git("push", "origin", f"{candidate}:{ref}")
    decision = weekly.decide(branch, REPO)
    assert decision.action == "prepare"
    planned = "absent" if race == "create" else candidate
    assert decision.branch_head == planned

    # A second writer acts in the bare repository, without updating Prepare's checkout.
    remote = str(tmp_path / "upstream.git")
    if race == "delete":
        delivery.git("-C", remote, "update-ref", "-d", ref, candidate)
        actual = ""
    else:
        actual = candidate
        if race == "replace":
            actual = delivery.git(
                "commit-tree",
                f"{candidate}^{{tree}}",
                "-p",
                branch.main,
                "-p",
                candidate,
                "-m",
                f"release: {TARGET}",
                "-m",
                weekly.WEEKLY,
            )
        delivery.git("-C", remote, "fetch", "--no-tags", str(Path.cwd()), f"{actual}:{ref}")
    if when == "before-checkout":
        delivery.git("fetch", "--prune", "--no-tags", "origin")
    fetched = delivery.git("for-each-ref", "--format=%(objectname)", tracking)
    assert (fetched or "absent") == ((actual or "absent") if when == "before-checkout" else planned)
    if when == "before-checkout":
        with pytest.raises(ValueError, match="release branch changed"):
            delivery.release_date(TARGET, branch.main, planned)

    body = tmp_path / "body"
    body.write_text(BODY, encoding="utf-8")
    output = tmp_path / "outputs"
    for name, value in {
        **PRODUCTION,
        "GITHUB_TOKEN": "reader",
        "APP_TOKEN": "app",
        "GITHUB_REPOSITORY": REPO,
        "GITHUB_OUTPUT": str(output),
        "PR_BODY": str(body),
        "BASE_SHA": decision.base,
        "VERSION": decision.version,
        "PLANNED_HEAD": decision.branch_head,
    }.items():
        monkeypatch.setenv(name, value)

    def local(repo: str, token: str) -> LocalBranch:
        assert repo == REPO
        assert token in {"reader", "app"}
        return branch

    monkeypatch.setattr(release, "GitHubApi", local)
    monkeypatch.setattr(sys, "argv", ["weekly_delivery.py", "submit"])
    result = delivery.main()
    tip = delivery.git("ls-remote", "--heads", "origin", ref).partition("\t")[0]
    assert (result, tip, branch.pulls) == (1, actual, [])
    assert "release branch changed" in capsys.readouterr().err.lower()
    assert not branch.writes
    assert not output.exists()


@pytest.mark.parametrize("checks", [None, [], [{}], [{"context": ""}]])
def test_strict_flag_without_any_required_check_cannot_authorize_a_merge(
    service: Service, monkeypatch: pytest.MonkeyPatch, checks: object
) -> None:
    service.pulls = [pull_record()]
    app = Service()
    app.target = service
    original = service.pages

    def rules(endpoint: str, key: str | None = None) -> list[object]:
        if endpoint != "rules/branches/main":
            return original(endpoint, key)
        parameters: dict[str, object] = {"strict_required_status_checks_policy": True}
        if checks is not None:
            parameters["required_status_checks"] = checks
        return [{"type": "required_status_checks", "parameters": parameters}]

    monkeypatch.setattr(service, "pages", rules)
    with pytest.raises(ValueError, match="up to date"):
        delivery.merge(service, app, REPO, PULL, BASE)
    assert not app.writes
