"""Check real YAML rules, literal Git paths, staged bytes and legacy invocation."""

from __future__ import annotations

import os
import re
import shlex
import shutil
import subprocess
import sys
from pathlib import Path

import pytest
import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from lint_yaml import main, sources

ROOT = Path(__file__).resolve().parents[2]
CONFIG = b"extends: default\nrules:\n  document-start: disable\n  truthy: disable\n"


@pytest.mark.parametrize(
    ("name", "escaped"),
    [
        ("::warning::subject.yml", "%3A%3Awarning%3A%3Asubject.yml"),
        (" ::stop-commands::subject.yaml", " %3A%3Astop-commands%3A%3Asubject.yaml"),
        ("##[warning]subject.yml", "##%5Bwarning%5Dsubject.yml"),
        ("prefix##[group]subject.yml", "prefix##%5Bgroup%5Dsubject.yml"),
        ("##[warning subject]file.yml", "##%5Bwarning subject%5Dfile.yml"),
    ],
)
@pytest.mark.parametrize("content", [b"key: [\n", None])
def test_workflow_command_names_remain_plain_diagnostics(
    repository: Path,
    capsys: pytest.CaptureFixture[str],
    name: str,
    escaped: str,
    content: bytes | None,
) -> None:
    if sys.platform == "win32" and ":" in name:
        pytest.skip("Windows filenames forbid colons")
    if content is not None:
        (repository / name).write_bytes(content)
    assert main(["--repo-root", str(repository), "--paths", name]) == 1
    output = capsys.readouterr().out
    assert escaped in output
    assert re.search(r"^\s*::(?:warning|stop-commands)::", output, re.MULTILINE) is None
    assert "##[" not in output


def git(root: Path, *arguments: str) -> bytes:
    return subprocess.run(
        [str(shutil.which("git")), "-C", str(root), *arguments],
        capture_output=True,
        check=True,
        timeout=20,
    ).stdout


@pytest.fixture
def repository(tmp_path: Path) -> Path:
    root = tmp_path / "YAML repository café"
    root.mkdir()
    git(root, "init", "--quiet")
    git(root, "config", "core.autocrlf", "false")
    (root / ".yamllint.yaml").write_bytes(CONFIG)
    (root / ".gitignore").write_text(".yamllint.yaml\nignored/\n", encoding="utf-8")
    return root


@pytest.mark.parametrize("name", ["one.yml", "two.yaml", "with spaces café.yml", "--help.yml"])
@pytest.mark.parametrize("bad", [False, True])
def test_real_yaml_rules_and_literal_names(
    repository: Path, name: str, bad: bool, capsys: pytest.CaptureFixture[str]
) -> None:
    (repository / name).write_bytes(b"key: [\n" if bad else b"key: value\n")
    assert main(["--repo-root", str(repository), "--paths", str(repository / name)]) == int(bad)
    if bad:
        assert f"{name}:" in capsys.readouterr().out


@pytest.mark.skipif(sys.platform == "win32", reason="Windows paths forbid newlines")
def test_nul_inventory_and_diagnostics_preserve_newline_filename(
    repository: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    name = "first\n::error file=injected.yml"
    (repository / name).write_bytes(b"key: [\n")
    assert main(["--repo-root", str(repository)]) == 1
    output = capsys.readouterr().out
    assert "first%0A%3A%3Aerror file=injected.yml:" in output
    assert "\n::error" not in output


def test_inventory_checks_tracked_and_untracked_without_ignored_trees(
    repository: Path,
) -> None:
    (repository / "tracked.yml").write_bytes(b"key: value\n")
    git(repository, "add", "--", "tracked.yml")
    (repository / "untracked.yaml").write_bytes(b"key: value\n")
    (repository / "ignored").mkdir()
    (repository / "ignored" / "invalid.yml").write_bytes(b"\xff")
    assert [name for name, _ in sources(repository, None, staged=False)] == [
        "tracked.yml",
        "untracked.yaml",
    ]
    assert main(["--repo-root", str(repository)]) == 0


@pytest.mark.parametrize("rename", [False, True])
def test_inventory_ignores_unstaged_deletions_but_preserves_explicit_and_index_checks(
    repository: Path, rename: bool
) -> None:
    retained = repository / "retained.yml"
    retained.write_bytes(b"key: value\n")
    removed = repository / "removed café.yml"
    removed.write_bytes(b"key: [\n")
    git(repository, "add", "--", retained.name, removed.name)
    if rename:
        renamed = repository / "renamed.yaml"
        removed.rename(renamed)
        assert main(["--repo-root", str(repository)]) == 1
        renamed.write_bytes(b"key: value\n")
    else:
        removed.unlink()
    assert main(["--repo-root", str(repository)]) == 0
    assert main(["--repo-root", str(repository), "--paths", removed.name]) == 1
    assert main(["--repo-root", str(repository), "--staged-only"]) == 1


@pytest.mark.parametrize("indexed_bad", [False, True])
@pytest.mark.parametrize("deleted", [False, True])
def test_staged_mode_lints_index_even_when_worktree_differs_or_is_absent(
    repository: Path, indexed_bad: bool, deleted: bool
) -> None:
    path = repository / "subject.yml"
    path.write_bytes(b"key: [\n" if indexed_bad else b"key: value\n")
    git(repository, "add", "--", path.name)
    if deleted:
        path.unlink()
    else:
        path.write_bytes(b"key: value\n" if indexed_bad else b"key: [\n")
    before = git(repository, "ls-files", "--stage", "-z")
    assert main(["--repo-root", str(repository), "--staged-only"]) == int(indexed_bad)
    assert git(repository, "ls-files", "--stage", "-z") == before


def test_staged_explicit_paths_are_literal_not_pathspecs(repository: Path) -> None:
    (repository / "part[1].yml").write_bytes(b"key: value\n")
    (repository / "part1.yml").write_bytes(b"key: [\n")
    git(repository, "add", "--", "part[1].yml", "part1.yml")
    assert main(["--repo-root", str(repository), "--staged-only", "--paths", "part[1].yml"]) == 0


def test_empty_staged_selection_is_expected_but_empty_repository_fails(
    repository: Path,
) -> None:
    assert main(["--repo-root", str(repository), "--staged-only"]) == 0
    assert main(["--repo-root", str(repository)]) == 1


@pytest.mark.parametrize("problem", ["missing", "directory", "invalid-utf8"])
def test_explicit_inputs_cannot_disappear_silently(repository: Path, problem: str) -> None:
    path = repository / "subject.yml"
    if problem == "directory":
        path.mkdir()
    elif problem == "invalid-utf8":
        path.write_bytes(b"\xff")
    assert main(["--repo-root", str(repository), "--paths", "subject.yml"]) == 1


@pytest.mark.parametrize("problem", ["missing", "invalid", "unknown-rule"])
def test_config_failures_are_reported(repository: Path, problem: str) -> None:
    config = repository / ".yamllint.yaml"
    if problem == "missing":
        config.unlink()
    else:
        config.write_bytes(
            b"rules: [\n" if problem == "invalid" else b"rules: {no-such-rule: enable}\n"
        )
    (repository / "subject.yml").write_bytes(b"key: value\n")
    assert main(["--repo-root", str(repository)]) == 1


def test_ignores_and_per_rule_ignores_use_repository_relative_paths(
    repository: Path,
) -> None:
    (repository / ".yamllint.yaml").write_bytes(CONFIG + b"ignore: 'skipped.yml'\n")
    (repository / "skipped.yml").write_bytes(b"key: [\n")
    (repository / "subject.yml").write_bytes(b"key: value\n")
    assert main(["--repo-root", str(repository)]) == 0
    (repository / ".yamllint.yaml").write_bytes(
        b"rules:\n  trailing-spaces:\n    ignore: 'subject.yml'\n"
    )
    (repository / "subject.yml").write_bytes(b"key: value  \n")
    (repository / "skipped.yml").unlink()
    assert main(["--repo-root", str(repository)]) == 0


def test_warnings_keep_non_strict_exit_contract(repository: Path) -> None:
    (repository / ".yamllint.yaml").write_bytes(b"rules:\n  trailing-spaces:\n    level: warning\n")
    (repository / "subject.yml").write_bytes(b"key: value  \n")
    assert main(["--repo-root", str(repository)]) == 0


@pytest.mark.parametrize("parent", [False, True])
def test_linked_files_and_directories_are_rejected(repository: Path, parent: bool) -> None:
    outside = repository.parent / "outside"
    outside.mkdir()
    (outside / "subject.yml").write_bytes(b"key: value\n")
    link = repository / ("linked" if parent else "subject.yml")
    try:
        link.symlink_to(outside if parent else outside / "subject.yml", target_is_directory=parent)
    except OSError as error:
        pytest.skip(f"This host cannot create symbolic links: {error}")
    name = "linked/subject.yml" if parent else "subject.yml"
    assert main(["--repo-root", str(repository), "--paths", name]) == 1


def test_git_inventory_failure_cannot_pass(
    repository: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setenv("PATH", "")
    assert main(["--repo-root", str(repository)]) == 1


def test_multiple_paths_and_bom_preserve_all_subjects(repository: Path) -> None:
    (repository / "one.yml").write_bytes(b"\xef\xbb\xbfkey: value\n")
    (repository / "two.yaml").write_bytes(b"key: [\n")
    assert main(["--repo-root", str(repository), "--paths", "one.yml", "two.yaml"]) == 1


@pytest.mark.parametrize("launcher", ["python", "powershell"])
def test_foreign_directory_launcher_reports_every_explicit_file(
    tmp_path: Path, launcher: str
) -> None:
    if launcher == "powershell" and shutil.which("pwsh") is None:
        pytest.skip("PowerShell is unavailable")
    if launcher == "powershell":
        command = [
            "pwsh",
            "-NoProfile",
            "-File",
            str(ROOT / "scripts/lint-yaml.ps1"),
            "-Paths",
        ]
    else:
        command = [sys.executable, str(ROOT / "scripts/lint_yaml.py"), "--paths"]
    command += [str(ROOT / ".yamllint.yaml"), str(ROOT / "does-not-exist.yml")]
    result = subprocess.run(command, cwd=tmp_path, capture_output=True, timeout=60, check=False)
    assert result.returncode == 1
    assert b"does-not-exist.yml" in result.stdout + result.stderr


def test_environment_does_not_change_input_scope(
    repository: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    monkeypatch.setenv("YAMLLINT_CONFIG_FILE", str(repository / "ignored-config.yml"))
    (repository / "subject.yml").write_bytes(b"key: [\n")
    assert main(["--repo-root", str(repository)]) == 1


def test_staged_blob_does_not_follow_an_unstaged_worktree_link(
    repository: Path,
) -> None:
    path = repository / "subject.yml"
    path.write_bytes(b"key: value\n")
    git(repository, "add", "--", path.name)
    outside = repository.parent / "outside.yml"
    outside.write_bytes(b"key: [\n")
    path.unlink()
    try:
        path.symlink_to(outside)
    except OSError as error:
        pytest.skip(f"This host cannot create symbolic links: {error}")
    assert main(["--repo-root", str(repository), "--staged-only"]) == 0
    assert outside.read_bytes() == b"key: [\n"


@pytest.mark.parametrize("content", [b"key: [\n", b"\xff"])
def test_config_ignored_selection_is_counted_as_an_explicit_exclusion(
    repository: Path, capsys: pytest.CaptureFixture[str], content: bytes
) -> None:
    (repository / ".yamllint.yaml").write_bytes(CONFIG + b"ignore: 'subject.yml'\n")
    (repository / "subject.yml").write_bytes(content)
    assert main(["--repo-root", str(repository), "--verbose"]) == 0
    assert "Checked 0 YAML file(s), ignored 1" in capsys.readouterr().out


def test_staged_link_is_not_treated_as_yaml_content(repository: Path) -> None:
    outside = repository.parent / "outside.yml"
    outside.write_bytes(b"key: value\n")
    path = repository / "subject.yml"
    try:
        path.symlink_to(outside)
    except OSError as error:
        pytest.skip(f"This host cannot create symbolic links: {error}")
    git(repository, "add", "--", path.name)
    assert main(["--repo-root", str(repository), "--staged-only"]) == 1


def test_every_checkout_can_retry_a_stalled_fetch() -> None:
    """Git waits forever for a silent server, and the checkout action retries only a failed fetch."""
    found = 0
    for source in sorted((ROOT / ".github").rglob("*.yml")):
        steps = re.split(
            r"^ *- (?=[a-z-]+:)", source.read_text(encoding="utf-8"), flags=re.MULTILINE
        )
        for step in steps:
            if "uses: actions/checkout@" not in step:
                continue
            found += 1
            assert re.search(
                r'^ +env:\n(?: +\S.*\n)*? +GIT_HTTP_LOW_SPEED_LIMIT: "1000"\n'
                r' +GIT_HTTP_LOW_SPEED_TIME: "30"\n',
                step + "\n",
                re.MULTILINE,
            ), f"{source.name}: {step[:120]}"
    assert found


@pytest.mark.parametrize("block_template_cache", [False, True])
def test_windows_checkout_bounds_fetch_and_releases_its_helper(
    repository: Path, block_template_cache: bool
) -> None:
    steps = yaml.safe_load(
        (ROOT / ".github/workflows/local-gates.yml").read_text(encoding="utf-8")
    )["jobs"]["windows-tool-phases"]["steps"]
    setup = steps[0]["run"]
    assert setup.count("38000") == 1
    assert "WaitForExit(3000)" in setup
    output = repository / "step output"
    temp = repository / "runner temp"
    temp.mkdir()
    env = {**os.environ, "GITHUB_OUTPUT": str(output), "RUNNER_TEMP": str(temp)}
    if block_template_cache:
        # The runner must be able to check out the repository even when the SDK cannot scan templates.
        home = repository / "CLI home"
        home.mkdir()
        (home / ".templateengine").touch()
        env["DOTNET_CLI_HOME"] = str(home)
    shell = shutil.which("pwsh")
    assert shell
    subprocess.run(
        [shell, "-NoProfile", "-NonInteractive", "-Command", setup.replace("38000", "1500")],
        env=env,
        cwd=repository,
        check=True,
        timeout=60,
    )
    (line,) = output.read_text(encoding="utf-8").splitlines()
    name, _, path = line.partition("=")
    assert name == "path"
    directory, _, original = path.partition(os.pathsep)
    # PowerShell can prepend its own installation on startup.
    assert original.endswith(env["PATH"])
    assert (Path(directory) / "path.txt").read_text(encoding="utf-8") == original
    wrapper = Path(directory) / ("git.exe" if sys.platform == "win32" else "git")
    assert wrapper.is_file()
    assert wrapper.is_relative_to(temp)
    located = shutil.which("git", path=path)
    assert located
    assert Path(located).samefile(wrapper)
    env["PATH"] = path

    def invoke(*args: str) -> subprocess.CompletedProcess[bytes]:
        return subprocess.run(
            [str(wrapper), *args],
            env=env,
            cwd=repository,
            capture_output=True,
            timeout=8,
            check=False,
        )

    key = "example.value"
    for value in ("two words", "", 'some & % "quotes"'):
        result = invoke("-c", f"{key}={value}", "config", "--get", key)
        assert result.returncode == 0
        assert result.stdout.splitlines() == [value.encode()]
    assert invoke("config", "--get", "example.unset").returncode == 1
    git(
        repository,
        "-c",
        "user.name=Actor",
        "-c",
        "user.email=a@example.com",
        "commit",
        "--quiet",
        "--allow-empty",
        "-m",
        "fixture",
    )
    assert invoke("fetch", "--depth=1", ".", "HEAD").returncode == 0
    helper = repository / "wait for fetch.py"
    helper.write_text(
        "import sys, time\n"
        "print('transfer helper started', file=sys.stderr, flush=True)\n"
        "time.sleep(15)\n",
        encoding="utf-8",
    )
    upload = shlex.join([Path(sys.executable).as_posix(), helper.as_posix()])
    stalled = invoke(
        "-c",
        "protocol.version=2",
        "-c",
        "gc.auto=0",
        "fetch",
        "--no-tags",
        "--depth=1",
        f"--upload-pack={upload}",
        ".",
        "HEAD",
    )
    assert b"transfer helper started" in stalled.stderr
    assert b"Git fetch exceeded its checkout deadline." in stalled.stderr
    assert stalled.returncode == 124
    assert invoke("fetch", "--depth=1", ".", "HEAD").returncode == 0
