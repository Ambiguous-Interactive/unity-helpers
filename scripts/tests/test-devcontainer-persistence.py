#!/usr/bin/env python3
"""Regression tests for persistent agent state and conservative container recovery."""

from __future__ import annotations

import hashlib
import importlib.util
import io
import json
import os
import re
import shutil
import sqlite3
import subprocess
import sys
import tarfile
import tempfile
import unittest
from pathlib import Path
from typing import TYPE_CHECKING, Protocol, cast
from unittest import mock

import pytest

if TYPE_CHECKING:
    from types import ModuleType


class AgentState(Protocol):
    shutil: ModuleType

    def prepare(self, home: Path, workspace: Path) -> None: ...


ROOT = Path(__file__).resolve().parents[2]
TARGETS = (
    ".codex",
    ".claude",
    ".claude-zai",
    ".claude-openrouter",
    ".config/opencode",
    ".local/share/opencode",
    ".local/state/opencode",
    ".config/nanocoder",
    ".local/share/nanocoder",
    ".copilot",
    ".config/gh",
    ".mcp-auth",
)

NATIVE_TARGETS = (".local/bin", ".local/share/claude", ".opencode/bin")


def require_tool(name: str) -> str:
    executable = shutil.which(name)
    if executable is None:
        raise RuntimeError(f"Missing required test tool: {name}")
    return executable


def payload_bytes(bundle: tarfile.TarFile, member: tarfile.TarInfo) -> bytes:
    source = bundle.extractfile(member)
    assert source is not None
    with source:
        return source.read()


class MountTests(unittest.TestCase):
    def test_agent_state_and_native_tools_have_workspace_scoped_volumes(self) -> None:
        config = (ROOT / ".devcontainer/devcontainer.json").read_text()
        for relative in TARGETS + NATIVE_TARGETS:
            with self.subTest(relative=relative):
                assert re.search(
                    r"source=unity-helpers-\$\{devcontainerId\}-[^,]+,target=/home/vscode/"
                    + relative.replace(".", r"\.")
                    + r",type=volume",
                    config,
                )


class RecoveryTests(unittest.TestCase):
    def run_case(
        self, status: str, probe: str = "", foreign: bool = False, inspect_failure: bool = False
    ) -> bool:
        with tempfile.TemporaryDirectory(prefix="container-recovery-") as directory:
            temporary = Path(directory)
            fake = temporary / "docker"
            fake.write_text("""#!/usr/bin/env python3
import json, os, sys, time
from pathlib import Path
args = sys.argv[1:]
if args[0] == 'ps': print('candidate')
elif args[0] == 'inspect':
    if os.environ['INSPECT_FAILURE'] == '1': sys.exit(1)
    print(json.dumps([{'Config': {'Labels': {'devcontainer.local_folder': os.environ['WORKSPACE']}}, 'State': {'Status': os.environ['STATUS']}}]))
elif args[0] == 'exec':
    error = os.environ['PROBE']
    if error == 'timeout': time.sleep(3)
    if error: print(error, file=sys.stderr); sys.exit(1)
elif args[0] == 'rm': Path(os.environ['REMOVED']).write_text('removed')
else: sys.exit(2)
""")
            fake.chmod(0o755)
            removed = temporary / "removed"
            environment = dict(
                os.environ,
                PATH=str(temporary) + os.pathsep + os.environ["PATH"],
                WORKSPACE=str(ROOT) + ("-other" if foreign else ""),
                STATUS=status,
                PROBE=probe,
                REMOVED=str(removed),
                INSPECT_FAILURE=str(int(inspect_failure)),
            )
            result = subprocess.run(
                [
                    require_tool("pwsh"),
                    "-NoProfile",
                    "-File",
                    str(ROOT / ".devcontainer/initialize-host.ps1"),
                    "-ExecProbeTimeoutSeconds",
                    "1",
                ],
                env=environment,
                check=False,
                capture_output=True,
                text=True,
                timeout=15,
            )
            assert result.returncode == 0, result.stdout + result.stderr
            return removed.exists()

    def test_normal_states_are_preserved(self) -> None:
        for state in ("created", "exited", "paused", "restarting", "running"):
            with self.subTest(state=state):
                assert not self.run_case(state)

    def test_unknown_probe_failures_are_preserved(self) -> None:
        for failure in (
            "permission denied",
            "OCI runtime exec failed: error executing setns process: operation not permitted",
            "Cannot connect to the Docker daemon",
            "timeout",
        ):
            with self.subTest(failure=failure):
                assert not self.run_case("running", failure)

    def test_dead_and_confirmed_zombies_are_removed(self) -> None:
        assert self.run_case("dead")
        assert self.run_case(
            "running",
            "OCI runtime exec failed: error executing setns process: failed to open /proc/42/ns/ipc: no such file or directory",
        )

    def test_foreign_and_uninspectable_containers_are_preserved(self) -> None:
        assert not self.run_case("dead", foreign=True)
        assert not self.run_case("dead", inspect_failure=True)

    def test_missing_docker_does_not_block_opening(self) -> None:
        pwsh = shutil.which("pwsh")
        assert pwsh is not None
        with tempfile.TemporaryDirectory(prefix="missing-docker-") as directory:
            result = subprocess.run(
                [
                    pwsh,
                    "-NoProfile",
                    "-File",
                    str(ROOT / ".devcontainer/initialize-host.ps1"),
                ],
                env=dict(os.environ, PATH=directory),
                check=False,
                capture_output=True,
                text=True,
                timeout=10,
            )
            assert result.returncode == 0, result.stderr
            assert "docker CLI not found" in result.stdout


class StateTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="agent-state-test-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.home = self.root / "home"
        self.home.mkdir()
        self.workspace = self.root / "workspace"
        self.workspace.mkdir()
        self.archive = self.workspace / "progress/devcontainer-state/migration.tar.gz"

    def run_state(
        self, command: str, home: Path | None = None, success: bool = True
    ) -> subprocess.CompletedProcess[str]:
        result = subprocess.run(
            [
                sys.executable,
                str(ROOT / ".devcontainer/agent-state.py"),
                command,
                "--home",
                str(home or self.home),
                "--workspace",
                str(self.workspace),
            ],
            check=False,
            capture_output=True,
            text=True,
            timeout=30,
        )
        if success:
            assert result.returncode == 0, result.stdout + result.stderr
        else:
            assert result.returncode != 0
        return result

    def populate(self) -> None:
        for relative in TARGETS:
            directory = self.home / relative
            directory.mkdir(parents=True)
            (directory / "synthetic-data").write_text("preserve " + relative)
        (self.home / ".codex/auth.json").write_text('{"token":"synthetic"}')
        (self.home / ".codex/sessions").mkdir()
        (self.home / ".codex/sessions/conversation.jsonl").write_text(
            '{"prompt":"synthetic history"}\n'
        )
        (self.home / ".claude.json").write_text('{"theme":"dark"}')

    def test_round_trip_all_tools_and_sqlite_snapshot(self) -> None:
        self.populate()
        for relative in (".codex/packages/standalone", ".claude/downloads"):
            installer_data = self.home / relative
            installer_data.mkdir(parents=True)
            (installer_data / "binary").write_bytes(b"reinstallable")
        database = self.home / ".codex/state.sqlite"
        with sqlite3.connect(database) as connection:
            connection.execute("PRAGMA journal_mode=WAL")
            connection.execute("CREATE TABLE state (value TEXT)")
            connection.execute("INSERT INTO state VALUES ('synthetic conversation')")
            connection.commit()
            self.run_state("backup")
        assert self.archive.stat().st_mode & 511 == 384
        destination = self.root / "restored"
        self.run_state("restore", destination)
        for relative in TARGETS:
            assert (destination / relative / "synthetic-data").read_text() == "preserve " + relative
        assert not (destination / ".codex/packages").exists()
        assert not (destination / ".claude/downloads").exists()
        assert (destination / ".claude/.claude.json").read_text() == '{"theme":"dark"}'
        with sqlite3.connect(destination / ".codex/state.sqlite") as connection:
            assert connection.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
            assert (
                connection.execute("SELECT value FROM state").fetchone()[0]
                == "synthetic conversation"
            )

    def test_restore_conflict_does_not_modify_any_destination(self) -> None:
        self.populate()
        self.run_state("backup")
        destination = self.root / "restored"
        (destination / ".mcp-auth").mkdir(parents=True)
        (destination / ".mcp-auth/keep").write_text("keep")
        self.run_state("restore", destination, success=False)
        assert not (destination / ".codex").exists()
        assert (destination / ".mcp-auth/keep").read_text() == "keep"

    def test_corrupted_archive_is_rejected(self) -> None:
        self.populate()
        self.run_state("backup")
        with self.archive.open("ab") as stream:
            stream.write(b"corrupt")
        destination = self.root / "restored"
        self.run_state("restore", destination, success=False)
        assert not destination.exists()

    def test_restore_rejects_existing_parent_symlink(self) -> None:
        self.populate()
        self.run_state("backup")
        destination = self.root / "restored"
        destination.mkdir()
        external = self.root / "external"
        external.mkdir()
        (destination / ".config").symlink_to(external)
        self.run_state("restore", destination, success=False)
        assert not (destination / ".codex").exists()
        assert list(external.iterdir()) == []

    def test_backup_refuses_overwrite(self) -> None:
        self.populate()
        self.run_state("backup")
        original = self.archive.read_bytes()
        self.run_state("backup", success=False)
        assert self.archive.read_bytes() == original

    def test_prepare_restores_once_and_preserves_later_changes(self) -> None:
        self.populate()
        self.run_state("backup")
        destination = self.root / "restored"
        self.run_state("prepare", destination)
        changed = destination / ".codex/auth.json"
        changed.write_text("new refreshed token")
        self.run_state("prepare", destination)
        assert changed.read_text() == "new refreshed token"
        assert self.archive.exists()

    def test_prepare_keeps_populated_volumes_when_archive_was_not_applied(self) -> None:
        self.populate()
        self.run_state("backup")
        destination = self.root / "restored"
        current = destination / ".codex/auth.json"
        current.parent.mkdir(parents=True)
        current.write_text("keep refreshed credential")
        original = self.archive.read_bytes()

        result = self.run_state("prepare", destination)

        assert "WARNING" in result.stdout
        assert current.read_text() == "keep refreshed credential"
        assert not (destination / ".codex/.devcontainer-restored-sha256").exists()
        assert self.archive.read_bytes() == original
        self.run_state("restore", destination, success=False)

    def test_prepare_continues_when_archive_checksum_is_missing(self) -> None:
        self.populate()
        self.run_state("backup")
        self.archive.with_suffix(".gz.sha256").unlink()
        destination = self.root / "restored"
        original = self.archive.read_bytes()

        result = self.run_state("prepare", destination)

        assert "WARNING" in result.stdout
        assert not (destination / ".codex/auth.json").exists()
        assert (destination / ".codex/config.toml").is_file()
        assert self.archive.read_bytes() == original
        self.run_state("restore", destination, success=False)

    def test_prepare_continues_when_archive_checksum_does_not_match(self) -> None:
        self.populate()
        self.run_state("backup")
        with self.archive.open("ab") as stream:
            stream.write(b"corrupt")
        destination = self.root / "restored"
        original = self.archive.read_bytes()

        result = self.run_state("prepare", destination)

        assert "WARNING" in result.stdout
        assert not (destination / ".codex/auth.json").exists()
        assert (destination / ".codex/config.toml").is_file()
        assert self.archive.read_bytes() == original
        self.run_state("restore", destination, success=False)

    def test_prepare_does_not_hide_restore_write_failures(self) -> None:
        self.populate()
        self.run_state("backup")
        spec = importlib.util.spec_from_file_location(
            "agent_state", ROOT / ".devcontainer/agent-state.py"
        )
        assert spec is not None
        assert spec.loader is not None
        loaded = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(loaded)
        module = cast("AgentState", loaded)
        destination = self.root / "restored"
        failure = OSError("synthetic restore write failure")

        with (
            mock.patch.object(module.shutil, "copytree", side_effect=failure),
            pytest.raises(OSError, match="synthetic restore write failure") as raised,
        ):
            module.prepare(destination, self.workspace)

        assert raised.value is failure
        assert not (destination / ".codex/.devcontainer-restored-sha256").exists()
        assert self.archive.exists()

    def test_prepare_rejects_invalid_manifests_before_restoring_files(self) -> None:
        self.populate()
        self.run_state("backup")
        original = self.archive.read_bytes()
        for mode in ("unlisted", "manifest", "link", "files-map", "file-hash", "links-map"):
            with self.subTest(mode=mode):
                with tarfile.open(fileobj=io.BytesIO(original), mode="r:gz") as bundle:
                    entries = [
                        (member, payload_bytes(bundle, member) if member.isfile() else None)
                        for member in bundle.getmembers()
                    ]
                with tarfile.open(self.archive, "w:gz") as bundle:
                    for member, payload in entries:
                        if member.name == "agent-state-manifest.json":
                            assert payload is not None
                            manifest: object = json.loads(payload)
                            record = cast("dict[str, object]", manifest)
                            if mode == "manifest":
                                manifest = list[object]()
                            elif mode == "link":
                                cast("dict[str, object]", record["links"])[".codex/broken-link"] = (
                                    42
                                )
                            elif mode == "files-map":
                                record["files"] = list[object]()
                            elif mode == "file-hash":
                                cast("dict[str, object]", record["files"])[".codex/auth.json"] = 42
                            elif mode == "links-map":
                                record["links"] = list[object]()
                            payload = json.dumps(manifest).encode()
                            member.size = len(payload)
                        bundle.addfile(member, io.BytesIO(payload) if payload is not None else None)
                    if mode == "unlisted":
                        member = tarfile.TarInfo(".codex/unverified")
                        member.size = 4
                        bundle.addfile(member, io.BytesIO(b"nope"))
                self.archive.with_suffix(".gz.sha256").write_text(
                    hashlib.sha256(self.archive.read_bytes()).hexdigest()
                )
                destination = self.root / ("restored-" + mode)

                result = self.run_state("prepare", destination)

                assert "WARNING" in result.stdout
                assert not (destination / ".codex/auth.json").exists()
                assert not (destination / ".codex/unverified").exists()
                assert not (destination / ".codex/.devcontainer-restored-sha256").exists()
                self.run_state("restore", destination, success=False)

    def test_prepare_preserves_user_settings_and_links_generated_mcp(self) -> None:
        config = self.home / ".codex/config.toml"
        config.parent.mkdir()
        original = 'model = "personal-model"\ncli_auth_credentials_store = "ephemeral"\n'
        config.write_text(original)
        generated = self.workspace / ".copilot/mcp-config.json"
        generated.parent.mkdir()
        generated.write_text('{"mcpServers":{}}')
        result = self.run_state("prepare")
        assert "WARNING" in result.stdout
        assert config.read_text() == original
        assert (self.home / ".copilot/mcp-config.json").resolve() == generated.resolve()
        self.run_state("prepare")
        for relative in TARGETS:
            assert (self.home / relative).stat().st_mode & 511 == 448

    def test_prepare_defaults_file_auth_without_changing_existing_config(self) -> None:
        self.run_state("prepare")
        config = self.home / ".codex/config.toml"
        assert 'cli_auth_credentials_store = "file"' in config.read_text()
        config.write_text('model = "keep"\n')
        self.run_state("prepare")
        assert config.read_text() == 'model = "keep"\n'

    def test_legacy_copilot_and_external_links_survive(self) -> None:
        (self.workspace / ".copilot").mkdir()
        (self.workspace / ".copilot/config.json").write_text("synthetic auth")
        (self.home / ".codex").mkdir()
        (self.home / ".codex/skills").symlink_to("/opt/image-skills")
        self.run_state("backup")
        destination = self.root / "restored"
        self.run_state("restore", destination)
        assert (destination / ".copilot/config.json").read_text() == "synthetic auth"
        assert str((destination / ".codex/skills").readlink()) == "/opt/image-skills"

    def test_future_backup_uses_migrated_copilot_state(self) -> None:
        (self.workspace / ".copilot").mkdir()
        (self.workspace / ".copilot/config.json").write_text("old token")
        self.run_state("backup")
        destination = self.root / "restored"
        self.run_state("prepare", destination)
        (destination / ".copilot/config.json").write_text("refreshed token")
        later = self.workspace / "later.tar.gz"
        result = subprocess.run(
            [
                sys.executable,
                str(ROOT / ".devcontainer/agent-state.py"),
                "backup",
                str(later),
                "--home",
                str(destination),
                "--workspace",
                str(self.workspace),
            ],
            check=False,
            capture_output=True,
            text=True,
            timeout=30,
        )
        assert result.returncode == 0, result.stderr
        with tarfile.open(later) as archive:
            assert (
                payload_bytes(archive, archive.getmember(".copilot/config.json"))
                == b"refreshed token"
            )

    def test_path_traversal_archive_is_rejected_before_writing(self) -> None:
        self.archive.parent.mkdir(parents=True)
        with tarfile.open(self.archive, "w:gz") as bundle:
            member = tarfile.TarInfo("../escaped")
            member.size = 4
            bundle.addfile(member, io.BytesIO(b"nope"))
        self.archive.with_suffix(".gz.sha256").write_text(
            hashlib.sha256(self.archive.read_bytes()).hexdigest()
        )
        self.run_state("restore", success=False)
        assert not (self.root / "escaped").exists()


class InstallerTests(unittest.TestCase):
    def setUp(self) -> None:
        temporary = tempfile.TemporaryDirectory(prefix="agent-update-")
        self.addCleanup(temporary.cleanup)
        self.home = Path(temporary.name)
        self.binaries = self.home / ".local/bin"
        self.binaries.mkdir(parents=True)
        self.downloads = self.home / "downloads"
        self.npm_prefix = self.home / "npm-prefix"
        self.npm_prefix.write_text(str(self.home / ".local/npm"))
        npm = self.home / "npm"
        npm.write_text("""#!/usr/bin/env bash
case "$*" in
    'config get prefix')
        if [[ -n "${NPM_CONFIG_PREFIX:-}" ]]; then
            echo "$NPM_CONFIG_PREFIX"
        else
            cat "$HOME/npm-prefix"
        fi
        ;;
    'config set prefix '*" --location=user") printf '%s' "$4" > "$HOME/npm-prefix" ;;
    'view '*) echo 2.0.0 ;;
    *) exit 98 ;;
esac
""")
        npm.chmod(0o755)
        curl = self.home / "curl"
        curl.write_text("""#!/usr/bin/env bash
set -eu
[[ "$1" == --fail ]]
case "${@: -1}" in
    https://claude.ai/install.sh) cli=claude ;;
    https://chatgpt.com/codex/install.sh) cli=codex ;;
    https://opencode.ai/v2/install) cli=opencode ;;
    *) exit 99 ;;
esac
echo "$cli" >> "$HOME/downloads"
[[ "${TEST_OFFLINE:-}" != "$cli" ]] || exit 22
cat <<'EOF'
set -eu
test -d "$TMPDIR"
case "$0" in
    */claude.sh)
        test "$1" = latest
        test ! -e "$HOME/.local/bin/claude" || test ! -L "$HOME/.local/bin/claude" ||
            case "$(readlink "$HOME/.local/bin/claude")" in */versions/*) true ;; *) exit 4 ;; esac
        test "${TEST_INSTALL_FAILURE:-}" != claude || exit 7
        target="$HOME/.local/share/claude/versions/$TEST_VERSION"
        ;;
    */codex.sh)
        test "$*" = '--release latest'
        target="$CODEX_HOME/packages/standalone/releases/$TEST_VERSION/bin/codex"
        mkdir -p "$CODEX_HOME/packages/standalone"
        ln -sfnT "releases/$TEST_VERSION" "$CODEX_HOME/packages/standalone/current"
        ;;
    */opencode.sh)
        test "$1" = --no-modify-path
        test "${TMPDIR%/*}" = "$HOME/.opencode/bin"
        target="$HOME/.opencode/bin/opencode"
        ;;
esac
mkdir -p "$(dirname "$target")"
if test "${TEST_INVALID_RELEASE:-}" = "${0##*/}"; then
    printf '#!/bin/sh\nexit 1\n' > "$target"
else
    printf '#!/bin/sh\necho %s\n' "$TEST_VERSION" > "$target"
fi
chmod +x "$target"
case "$0" in
    */claude.sh)
        if test "${TEST_MISSING_LAUNCHER:-}" != claude; then
            ln -sfnT "$target" "$HOME/.local/bin/claude"
        fi
        ;;
    */codex.sh) ln -sfnT "$CODEX_HOME/packages/standalone/current/bin/codex" "$CODEX_INSTALL_DIR/codex" ;;
esac
EOF
""")
        curl.chmod(0o755)
        self.state = self.home / ".codex/auth.json"
        self.state.parent.mkdir()
        self.state.write_text("synthetic refreshed credential")
        self.environment = dict(
            os.environ,
            HOME=str(self.home),
            CODEX_HOME=str(self.state.parent),
            CLAUDE_CONFIG_DIR=str(self.home / ".claude"),
            XDG_CACHE_HOME=str(self.home / ".cache"),
            XDG_DATA_HOME=str(self.home / ".local/share"),
            TMPDIR=str(self.home / "unusable-tmp"),
            PATH=os.pathsep.join((str(self.home), str(self.binaries), os.environ["PATH"])),
            TEST_VERSION="2.0.0",
        )
        self.environment.pop("NPM_CONFIG_PREFIX", None)

    def legacy(self, cli: str, package: str, version: str) -> Path:
        launcher = self.binaries / cli
        target = self.home / ".local/lib/node_modules" / package / cli
        target.parent.mkdir(parents=True)
        target.write_text(f"#!/bin/sh\n{version}\n")
        target.chmod(0o755)
        launcher.symlink_to(target)
        return target

    def run_installer(
        self, *arguments: str, success: bool = True
    ) -> subprocess.CompletedProcess[str]:
        result = subprocess.run(
            [
                require_tool("bash"),
                str(ROOT / ".devcontainer/install-native-agent-clis.sh"),
                *arguments,
            ],
            env=self.environment,
            check=False,
            capture_output=True,
            text=True,
            timeout=20,
        )
        assert (result.returncode == 0) is success, result.stdout + result.stderr
        assert self.state.read_text() == "synthetic refreshed credential"
        return result

    def version(self, cli: str) -> str:
        return subprocess.check_output(
            [str(self.binaries / cli), "--version"], text=True, timeout=10
        ).strip()

    def test_bootstrap_replaces_npm_launchers_and_restart_skips_downloads(self) -> None:
        self.npm_prefix.write_text(str(self.home / ".local"))
        self.legacy("claude", "@anthropic-ai/claude-code", "exit 1")
        self.legacy("codex", "@openai/codex", "echo 1.0.0")
        self.legacy("opencode", "@opencode/cli", "echo 1.0.0")
        self.run_installer("--ensure")
        assert self.npm_prefix.read_text() == str(self.home / ".local/npm")
        assert set(self.downloads.read_text().splitlines()) == {"claude", "codex", "opencode"}
        for cli in ("claude", "codex", "opencode"):
            assert self.version(cli) == "2.0.0"
        self.downloads.unlink()
        self.run_installer("--ensure")
        assert not self.downloads.exists()
        self.environment["TEST_VERSION"] = "3.0.0"
        self.run_installer("codex")
        assert self.downloads.read_text() == "codex\n"
        assert self.version("codex") == "3.0.0"
        assert self.version("claude") == "2.0.0"

    def test_failed_migration_restores_the_npm_launcher(self) -> None:
        original = self.legacy("claude", "@anthropic-ai/claude-code", "exit 1")
        self.environment["TEST_INSTALL_FAILURE"] = "claude"
        self.run_installer("--ensure", success=False)
        assert (self.binaries / "claude").resolve() == original
        assert self.version("codex") == self.version("opencode") == "2.0.0"

    def test_failed_native_verification_restores_a_working_claude_launcher(self) -> None:
        original = self.legacy("claude", "@anthropic-ai/claude-code", "echo 1.0.0")
        self.environment["TEST_INVALID_RELEASE"] = "claude.sh"
        self.run_installer("claude", success=False)
        assert (self.binaries / "claude").resolve() == original
        assert self.version("claude") == "1.0.0"

    def test_failed_native_update_restores_previous_claude_release(self) -> None:
        self.run_installer("claude")
        self.environment["TEST_VERSION"] = "3.0.0"
        self.environment["TEST_INVALID_RELEASE"] = "claude.sh"
        self.run_installer("claude", success=False)
        assert self.version("claude") == "2.0.0"

    def test_claude_migration_repairs_missing_native_launcher(self) -> None:
        self.legacy("claude", "@anthropic-ai/claude-code", "exit 1")
        self.environment["TEST_MISSING_LAUNCHER"] = "claude"
        self.run_installer("claude")
        assert self.version("claude") == "2.0.0"

    def test_offline_update_keeps_the_working_native_launcher(self) -> None:
        self.run_installer("opencode")
        self.environment["TEST_OFFLINE"] = "opencode"
        self.run_installer("opencode", success=False)
        assert self.version("opencode") == "2.0.0"

    def test_npm_tools_retain_legacy_commands_with_the_isolated_prefix(self) -> None:
        self.run_installer("--ensure")
        self.downloads.unlink()
        prefix = self.home / ".local/npm"
        (prefix / "bin").mkdir(parents=True)
        for package, cli in (
            ("@nanocollective/nanocoder", "nanocoder"),
            ("@z_ai/mcp-server", "zai-mcp-server"),
            ("mcp-remote", "mcp-remote"),
        ):
            self.legacy(cli, package, "echo 1.0.0")
            package_dir = prefix / "lib/node_modules" / package
            package_dir.mkdir(parents=True)
            (package_dir / "package.json").write_text('{"version":"2.0.0"}')
            launcher = prefix / "bin" / cli
            launcher.write_text("#!/bin/sh\necho 2.0.0\n")
            launcher.chmod(0o755)
        self.environment["TMPDIR"] = str(self.home)
        result = subprocess.run(
            [require_tool("bash"), str(ROOT / ".devcontainer/install-agent-clis.sh")],
            env=self.environment,
            check=False,
            capture_output=True,
            text=True,
            timeout=20,
        )
        assert result.returncode == 0, result.stdout + result.stderr
        assert not self.downloads.exists()
        for cli in ("nanocoder", "zai-mcp-server", "mcp-remote"):
            assert (self.binaries / cli).resolve() == prefix / "bin" / cli
            assert self.version(cli) == "2.0.0"

    def test_native_launchers_are_repaired_without_a_download(self) -> None:
        self.run_installer("--ensure")
        for cli in ("claude", "codex", "opencode"):
            with self.subTest(cli=cli):
                self.downloads.unlink(missing_ok=True)
                (self.binaries / cli).unlink()
                self.run_installer("--ensure", cli)
                assert self.version(cli) == "2.0.0"
                assert not self.downloads.exists()

    def test_normalized_codex_home_and_claude_data_paths_keep_working_launchers(self) -> None:
        self.run_installer("--ensure")
        self.downloads.unlink()
        self.environment["CODEX_HOME"] += "/"
        self.environment["XDG_DATA_HOME"] += "/."
        self.run_installer("--ensure")
        assert not self.downloads.exists()

    def test_dangling_codex_current_link_allows_reinstallation(self) -> None:
        self.run_installer("codex")
        (self.state.parent / "packages/standalone/current").unlink()
        self.downloads.unlink()
        self.run_installer("--ensure", "codex")
        assert self.downloads.read_text() == "codex\n"
        assert self.version("codex") == "2.0.0"

    def test_claude_repairs_offline_with_an_older_working_release(self) -> None:
        self.run_installer("claude")
        (self.binaries / "claude").unlink()
        self.downloads.unlink()
        newest = self.home / ".local/share/claude/versions/3.0.0"
        newest.write_text("#!/bin/sh\nexit 1\n")
        newest.chmod(0o755)
        self.environment["TEST_OFFLINE"] = "claude"
        self.run_installer("--ensure", "claude")
        assert self.version("claude") == "2.0.0"
        assert not self.downloads.exists()

    def test_npm_prefix_override_cannot_report_a_successful_move(self) -> None:
        self.environment["NPM_CONFIG_PREFIX"] = str(self.home / ".local")
        result = self.run_installer("codex", success=False)
        assert "NPM_CONFIG_PREFIX" in result.stderr
        assert "Moved future global npm installs" not in result.stdout
        assert self.version("codex") == "2.0.0"


@unittest.skipUnless(
    os.environ.get("DEVCONTAINER_PERSISTENCE_IMAGE"),
    "Set DEVCONTAINER_PERSISTENCE_IMAGE to a local devcontainer image for real Docker checks",
)
class DockerPersistenceTests(unittest.TestCase):
    def test_replacement_permissions_and_database_integrity(self) -> None:
        import uuid

        identifier = "agent-state-test-" + uuid.uuid4().hex[:12]
        image = identifier + ":test"
        containers: list[str] = []
        volumes: list[str] = []

        def docker(*arguments: str, stdin: str | None = None) -> str:
            result = subprocess.run(
                [require_tool("docker"), *arguments],
                check=False,
                capture_output=True,
                text=True,
                timeout=60,
                input=stdin,
            )
            assert result.returncode == 0, result.stdout + result.stderr
            return result.stdout.strip()

        try:
            source = (ROOT / ".devcontainer/Dockerfile").read_text()
            block = source[
                source.index("RUN mkdir -p /home/vscode/.codex") : source.index(
                    "RUN mkdir -p /home/vscode/.npm"
                )
            ]
            docker(
                "build",
                "-t",
                image,
                "-",
                stdin="FROM "
                + os.environ["DEVCONTAINER_PERSISTENCE_IMAGE"]
                + "\nUSER root\n"
                + block,
            )
            mounts: list[str] = []
            for index, relative in enumerate(TARGETS + NATIVE_TARGETS):
                volume = identifier + "-" + str(index)
                volumes.append(volume)
                mounts.extend(
                    [
                        "--mount",
                        f"type=volume,source={volume},target=/home/vscode/{relative}",
                    ]
                )
            for iteration in range(2):
                container = identifier + "-container-" + str(iteration)
                containers.append(container)
                docker(
                    "run",
                    "-d",
                    "--name",
                    container,
                    *mounts,
                    "--entrypoint",
                    "/bin/sh",
                    image,
                    "-c",
                    "sleep 120",
                )
                if iteration == 0:
                    code = f"""from pathlib import Path
import sqlite3
home = Path('/home/vscode')
for relative in {TARGETS + NATIVE_TARGETS!r}:
    path = home / relative
    assert path.stat().st_uid == 1000
    (path / 'synthetic').write_text('persistent')
for name, relative in {{
    'claude': '.local/share/claude/versions/current',
    'codex': '.codex/packages/standalone/current/bin/codex',
    'opencode': '.opencode/bin/opencode',
}}.items():
    binary = home / relative
    binary.parent.mkdir(parents=True, exist_ok=True)
    binary.write_text('#!/bin/sh\\necho persistent\\n')
    binary.chmod(0o755)
    (home / '.local/bin' / name).symlink_to(binary)
with sqlite3.connect(home / '.codex/state.sqlite') as connection:
    connection.execute('CREATE TABLE history (prompt TEXT)')
    connection.execute("INSERT INTO history VALUES ('synthetic conversation')")
"""  # noqa: S608 - fixed synthetic SQL with fixture-only paths.
                    docker("exec", "--user", "vscode", container, "python3", "-c", code)
                    docker(
                        "exec",
                        container,
                        "chown",
                        "-R",
                        "1234:1234",
                        "/home/vscode/.codex",
                    )
                else:
                    lifecycle = (ROOT / ".devcontainer/post-start.sh").read_text()
                    repair = lifecycle[
                        lifecycle.index("USER_OWNED_DIRS=(") : lifecycle.index(
                            'log_ok "Volume mount ownership verified"'
                        )
                    ]
                    docker(
                        "exec",
                        "--user",
                        "vscode",
                        container,
                        "bash",
                        "-c",
                        'set -euo pipefail; log_ok() { :; }; log_warn() { echo "$*" >&2; }; '
                        + repair,
                    )
                    code = f"""from pathlib import Path
import sqlite3
import subprocess
home = Path('/home/vscode')
for cli in ('claude', 'codex', 'opencode'):
    assert subprocess.check_output([str(home / '.local/bin' / cli), '--version']) == b'persistent\\n'
for relative in {TARGETS + NATIVE_TARGETS!r}:
    path = home / relative
    assert (path / 'synthetic').read_text() == 'persistent'
    (path / 'still-writable').write_text('yes')
assert (home / '.codex').stat().st_uid == 1000
with sqlite3.connect(home / '.codex/state.sqlite') as connection:
    assert connection.execute('PRAGMA integrity_check').fetchone()[0] == 'ok'
    assert connection.execute('SELECT prompt FROM history').fetchone()[0] == 'synthetic conversation'
"""  # noqa: S608 - fixed synthetic SQL with fixture-only paths.
                    docker("exec", "--user", "vscode", container, "python3", "-c", code)
                docker("rm", "-f", container)
                containers.remove(container)
        finally:
            for container in containers:
                subprocess.run(
                    [require_tool("docker"), "rm", "-f", container],
                    check=False,
                    capture_output=True,
                )
            for volume in volumes:
                subprocess.run(
                    [require_tool("docker"), "volume", "rm", volume],
                    check=False,
                    capture_output=True,
                )
            subprocess.run(
                [require_tool("docker"), "image", "rm", image], check=False, capture_output=True
            )


if __name__ == "__main__":
    unittest.main()
