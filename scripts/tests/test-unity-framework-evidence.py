#!/usr/bin/env python3
"""Compile the actual collector against labeled host shims and test its receipts."""

from __future__ import annotations

import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path
from typing import TypedDict, cast

ROOT = Path(__file__).resolve().parents[2]
# Allow cold .NET startup outside the collector's own 30-second watchdog.
DRIVER_TIMEOUT_SECONDS = 60


class EvidenceFile(TypedDict):
    OriginalPath: str
    Path: str
    Sha256: str
    Length: int


class AssemblyIdentity(TypedDict):
    FullName: str
    ModuleVersionId: str


class EvidenceReceipt(TypedDict):
    SchemaVersion: int
    SourceArchive: str
    UnityVersion: str
    SourceCount: int
    ProcessId: int
    ProjectPath: str
    PackageVersion: str
    Files: list[EvidenceFile]
    Assemblies: list[AssemblyIdentity]


class Invocation(TypedDict):
    ProcessId: int
    ProjectPath: str
    LogRelativePath: str
    OriginalLogRelativePath: str


def require_tool(name: str) -> str:
    executable = shutil.which(name)
    if executable is None:
        raise RuntimeError(f"Missing framework-evidence test tool: {name}")
    return executable


class FrameworkEvidenceTests(unittest.TestCase):
    workspace: tempfile.TemporaryDirectory[str]
    root: Path
    verifier: Path
    invoker: Path

    @classmethod
    def setUpClass(cls) -> None:
        cls.workspace = tempfile.TemporaryDirectory(prefix="framework-evidence-controls-")
        cls.root = Path(cls.workspace.name)
        sources = {
            "nunit.framework": "namespace NUnit.Framework { public class TestAttribute : System.Attribute {} }",
            "UnityEngine.TestRunner": """namespace UnityEngine {
                public enum CompressionLevel { None, Fast, Normal, Best }
                public static class Application {
                    public static string dataPath => System.Environment.GetEnvironmentVariable("CONTROL_PROJECT") + "/Assets";
                    public static string unityVersion => "HOST-SHIM-NOT-UNITY";
                }
                public static class JsonUtility { public static string ToJson(object value, bool pretty) =>
                    System.Text.Json.JsonSerializer.Serialize(value, value.GetType(), new System.Text.Json.JsonSerializerOptions { IncludeFields = true, WriteIndented = pretty }); }
                public static class Debug { public static void LogError(string value) { System.Console.WriteLine(value); } }
                } namespace UnityEngine.TestTools { public class UnityTestAttribute : System.Attribute {} }""",
            "UnityEditor.TestRunner": """namespace UnityEditor { public class InitializeOnLoadAttribute : System.Attribute {} public class PackageInfo {} }
                namespace UnityEditor.TestTools.TestRunner.Api { public class TestRunnerApi {} }
                namespace UnityEditor.PackageManager {
                    public class PackageInfo {
                        public string name = "com.unity.test-framework";
                        public string version = System.Environment.GetEnvironmentVariable("CONTROL_VERSION") ?? "1.4.6";
                        public string source = "HOST-SHIM-NOT-UNITY";
                        public string resolvedPath = System.Environment.GetEnvironmentVariable("CONTROL_PACKAGE");
                        public static PackageInfo FindForAssembly(System.Reflection.Assembly assembly) => new PackageInfo();
                    }
                }""",
            "Driver": """namespace Controls {
                using System;
                using System.Diagnostics;
                using System.Threading;

                internal static class Program {
                    private const int CaptureSeconds = 30;

                    private static void Main() {
                        TimeSpan limit = TimeSpan.FromSeconds(CaptureSeconds);
                        Stopwatch clock = Stopwatch.StartNew();
                        using Timer watchdog = new Timer(_ => FailTimeout(), null, limit, Timeout.InfiniteTimeSpan);
                        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(
                            typeof(WallstopStudios.UnityHelpers.Ci.UhCiTestFrameworkEvidence).TypeHandle);
                        if (limit <= clock.Elapsed) { FailTimeout(); }
                    }

                    private static void FailTimeout() {
                        Console.Error.WriteLine($"Framework evidence collector timed out after {CaptureSeconds} seconds.");
                        Environment.Exit(1);
                    }
                }
            }""",
        }
        for name, source in sources.items():
            folder = cls.root / name
            folder.mkdir()
            (folder / "Source.cs").write_text(source)
            references = ""
            if name == "Driver":
                references = "".join(
                    f'<ProjectReference Include="../{other}/{other}.csproj" />'
                    for other in sources
                    if other != "Driver"
                )
                template = ROOT / "scripts/unity/test-framework-evidence.cs.txt"
                references += f'<Compile Include="{template}" Link="Collector.cs" />'
            (folder / f"{name}.csproj").write_text(
                '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
                "<TargetFramework>net9.0</TargetFramework><LangVersion>9.0</LangVersion>"
                f"<OutputType>{'Exe' if name == 'Driver' else 'Library'}</OutputType>"
                "</PropertyGroup><ItemGroup>" + references + "</ItemGroup></Project>"
            )
        build = subprocess.run(
            [
                require_tool("dotnet"),
                "build",
                str(cls.root / "Driver/Driver.csproj"),
                "--nologo",
                "-v:q",
                "-o",
                str(cls.root / "bin"),
            ],
            capture_output=True,
            text=True,
            check=False,
            timeout=120,
        )
        if build.returncode:
            raise AssertionError(build.stdout + build.stderr)
        cls.verifier = cls.root / "verify.ps1"
        cls.verifier.write_text(
            r"""param([string]$Library, [string]$Directory, [int]$ExpectedProcessId, [string]$Project, [string]$ChangeAfterRead, [switch]$AfterDigest, [switch]$ReplaceFile)
            Set-StrictMode -Version Latest
            $ErrorActionPreference = 'Stop'
            . $Library
            if ($ChangeAfterRead) {
                $script:Changed = $false
                $script:TargetMatched = $false
                function Get-FileHash {
                    [CmdletBinding()]
                    param([string[]]$LiteralPath, [IO.Stream]$InputStream, [string]$Algorithm)
                    if ($InputStream) {
                        if (-not $script:Changed -and (-not $AfterDigest -or $script:TargetMatched)) {
                            if ($ReplaceFile) {
                                $replacement = "$ChangeAfterRead.replacement"
                                [IO.File]::Copy($ChangeAfterRead, $replacement)
                                [IO.File]::Move($replacement, $ChangeAfterRead, $true)
                            } else {
                                [IO.File]::AppendAllText($ChangeAfterRead, 'changed')
                            }
                            $script:Changed = $true
                        }
                        $hash = Microsoft.PowerShell.Utility\Get-FileHash -InputStream $InputStream -Algorithm $Algorithm
                        if ($InputStream.Name -ceq $ChangeAfterRead) { $script:TargetMatched = $true }
                        $hash
                    } else {
                        Microsoft.PowerShell.Utility\Get-FileHash -LiteralPath $LiteralPath -Algorithm $Algorithm
                    }
                }
            }
            Assert-UnityTestFrameworkEvidence -Directory $Directory -ProcessId $ExpectedProcessId -Project $Project
        """
        )

        cls.invoker = cls.root / "invoke.ps1"
        cls.invoker.write_text(
            r"""param([string]$Root, [string]$Project, [string]$Driver, [int]$DriverTimeoutSeconds, [string]$LogPath, [string]$ArtifactsPath, [string]$Control)
            Set-StrictMode -Version Latest
            $ErrorActionPreference = 'Stop'
            $script:ArtifactsPath = $ArtifactsPath
            $UnityVersion = '6000.6.0f1'
            . (Join-Path $Root 'scripts/unity/lib/test-framework-evidence.ps1')
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $Root 'scripts/unity/run-ci-tests.ps1'), [ref]$tokens, [ref]$errors)
            foreach ($name in @('New-UnityImportArguments', 'Invoke-UnityObservedEditor')) {
                $definition = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
                Invoke-Expression $definition.Extent.Text
            }
            function Get-UnityNativeEvidence { param($Capture, $LogPath) return @{ State = 'HOST-SHIM-NOT-UNITY' } }
            function Write-UnityExecutionObservation {
                param($LogPath, $ProcessObservation, $Label)
                $savedObservation = $ProcessObservation.Clone()
                if ($Control -ceq 'stale-diagnostics') { $savedObservation.ProcessId = 1 }
                @{ Process = $savedObservation } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath ([IO.Path]::ChangeExtension($LogPath, 'execution-diagnostics.json'))
            }
            function Invoke-ProcessWithTreeKillTimeout {
                param($FilePath, $Arguments, $TimeoutSeconds, $LogPath, $Label, $CompletionPattern, $CompletionGraceSeconds, $StallSeconds, $ProcessObservation)
                $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
                $start.ArgumentList.Add($Driver)
                foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
                $process = [Diagnostics.Process]::Start($start)
                try {
                    $ProcessObservation.ProcessId = $process.Id
                    $ProcessObservation.LaunchUtc = if ($Control -ceq 'offset-time') { [DateTimeOffset]::UtcNow.ToOffset([TimeSpan]::FromMinutes(330)).ToString('o') } else { [DateTime]::UtcNow.ToString('o') }
                    $ProcessObservation.LogPersistence = if ($Control -ceq 'stale-log') { 'write-failed' } else { 'written' }
                    if (-not $process.WaitForExit($TimeoutSeconds * 1000)) { $process.Kill($true); throw 'Host collector control timed out.' }
                    if ($process.ExitCode -ne 0) { throw 'Host collector control failed.' }
                } finally { $process.Dispose() }
                $null = New-Item -ItemType Directory -Path (Split-Path -Parent $LogPath) -Force
                [IO.File]::WriteAllText($LogPath, ('HOST ORIGINAL PID ' + $ProcessObservation.ProcessId))
                $capture = $Arguments[[Array]::IndexOf($Arguments, '-uhFrameworkEvidenceDirectory') + 1]
                if ($Control -ceq 'missing') { Get-ChildItem -LiteralPath $capture -Directory | Remove-Item -Recurse -Force }
                if ($Control -ceq 'wrong-process') { $ProcessObservation.ProcessId = 1 }
                return @{ ExitCode = 0 }
            }
            if ($IsWindows) { throw 'These process-integration controls run in the Linux host suite.' }
            $first = Invoke-UnityObservedEditor -EditorPath 'labeled-host-shim' -Arguments @('-projectPath', $Project) -LogPath $LogPath -Label 'HOST CONTROL' -TimeoutSeconds $DriverTimeoutSeconds
            if ($Control -ceq 'twice') {
                $second = Invoke-UnityObservedEditor -EditorPath 'labeled-host-shim' -Arguments @('-projectPath', $Project) -LogPath $LogPath -Label 'HOST CONTROL' -TimeoutSeconds $DriverTimeoutSeconds
                if (@(Get-ChildItem -LiteralPath (Join-Path $ArtifactsPath 'framework') -Directory).Count -ne 2) { throw 'Invocations reused evidence directories.' }
            }
            [IO.File]::WriteAllText($LogPath, 'OVERWRITTEN RETRY LOG')
            [IO.File]::WriteAllText([IO.Path]::ChangeExtension($LogPath, 'execution-diagnostics.json'), '{"Process":{"ProcessId":1}}')
        """
        )

    @classmethod
    def tearDownClass(cls) -> None:
        cls.workspace.cleanup()

    def setUp(self) -> None:
        self.case = Path(tempfile.mkdtemp(prefix="case-", dir=self.root))
        self.project = self.case / "project with spaces"
        self.package = self.case / "package"
        self.output = self.case / "evidence"
        (self.project / "Assets").mkdir(parents=True)
        (self.project / "Packages").mkdir()
        (self.package / "Editor").mkdir(parents=True)
        self.manifest = {"dependencies": {"com.unity.test-framework": "1.4.6"}}
        (self.project / "Packages/manifest.json").write_text(json.dumps(self.manifest))
        (self.project / "Packages/packages-lock.json").write_text(
            json.dumps(
                {
                    "dependencies": {
                        "com.unity.test-framework": {
                            "version": "1.4.6",
                            "source": "registry",
                        }
                    }
                }
            )
        )
        (self.package / "package.json").write_text(
            '{"name":"com.unity.test-framework","version":"1.4.6"}'
        )
        (self.package / "Editor/Source.cs").write_bytes(b"// HOST SHIM package source\r\n")
        (self.package / "Editor/Source.asmdef").write_text('{"name":"HostControl"}')
        self.environment = {
            **os.environ,
            "CONTROL_PROJECT": str(self.project),
            "CONTROL_PACKAGE": str(self.package),
            "CONTROL_VERSION": "1.4.6",
        }

    def capture(self, *, with_argument: bool = True) -> None:
        args = [require_tool("dotnet"), str(self.root / "bin/Driver.dll")]
        if with_argument:
            args += ["-uhFrameworkEvidenceDirectory", str(self.output)]
        result = subprocess.run(
            args,
            env=self.environment,
            capture_output=True,
            text=True,
            check=False,
            timeout=DRIVER_TIMEOUT_SECONDS,
        )
        assert result.returncode == 0, result.stdout + result.stderr

    def receipt(self) -> tuple[Path, EvidenceReceipt]:
        paths = list(self.output.glob("*/receipt.json"))
        assert len(paths) == 1
        return paths[0], cast("EvidenceReceipt", json.loads(paths[0].read_text()))

    def retained(self, original: str) -> bytes:
        receipt_path, receipt = self.receipt()
        entry = next(e for e in receipt["Files"] if e["OriginalPath"] == original)
        if entry["Path"].startswith("package/") and entry["Path"] != "package/package.json":
            with zipfile.ZipFile(receipt_path.parent / receipt["SourceArchive"]) as archive:
                return archive.read(entry["Path"])
        return (receipt_path.parent / entry["Path"]).read_bytes()

    def replace_retained(self, original: str, payload: bytes) -> None:
        receipt_path, receipt = self.receipt()
        entry = next(e for e in receipt["Files"] if e["OriginalPath"] == original)
        if entry["Path"].startswith("package/") and entry["Path"] != "package/package.json":
            archive_path = receipt_path.parent / receipt["SourceArchive"]
            with zipfile.ZipFile(archive_path) as archive:
                entries = {name: archive.read(name) for name in archive.namelist()}
            entries[entry["Path"]] = payload
            with zipfile.ZipFile(archive_path, "w") as archive:
                for name, data in entries.items():
                    archive.writestr(name, data)
        else:
            (receipt_path.parent / entry["Path"]).write_bytes(payload)

    def verify(
        self,
        process_id: int | None = None,
        project: Path | None = None,
        *,
        change_after_read: Path | None = None,
        after_digest: bool = False,
        replace_file: bool = False,
        recorded_revision: str | None = None,
    ) -> subprocess.CompletedProcess[str]:
        if process_id is None:
            _, receipt = self.receipt()
            process_id = receipt["ProcessId"]
        environment = self.environment.copy()
        if recorded_revision is not None:
            environment["GITHUB_SHA"] = recorded_revision
        return subprocess.run(
            [
                require_tool("pwsh"),
                "-NoProfile",
                "-File",
                str(self.verifier),
                "-Library",
                str(ROOT / "scripts/unity/lib/test-framework-evidence.ps1"),
                "-Directory",
                str(self.output),
                "-ExpectedProcessId",
                str(process_id),
                "-Project",
                str(project or self.project),
                *(["-ChangeAfterRead", str(change_after_read)] if change_after_read else []),
                *(["-AfterDigest"] if after_digest else []),
                *(["-ReplaceFile"] if replace_file else []),
            ],
            env=environment,
            capture_output=True,
            text=True,
            check=False,
            timeout=30,
        )

    def test_actual_collector_retains_source_metadata_and_three_bound_modules(
        self,
    ) -> None:
        self.capture()
        _path, receipt = self.receipt()
        assert receipt["UnityVersion"] == "HOST-SHIM-NOT-UNITY"
        assert receipt["SourceCount"] == 1
        assert len(receipt["Assemblies"]) == 3
        assert (
            self.retained("package/Editor/Source.cs")
            == (self.package / "Editor/Source.cs").read_bytes()
        )
        for entry in receipt["Files"]:
            payload = self.retained(entry["OriginalPath"])
            assert hashlib.sha256(payload).hexdigest() == entry["Sha256"]
        verified = self.verify()
        assert verified.returncode == 0, verified.stdout + verified.stderr

    def test_sources_are_packed_without_losing_per_file_hashes(self) -> None:
        for index in range(400):
            (self.package / f"Editor/Source{index}.cs").write_text(f"// Source {index}")
        self.capture()
        path, receipt = self.receipt()
        assert receipt["SchemaVersion"] == 3
        assert receipt["SourceArchive"] == "sources.zip"
        with zipfile.ZipFile(path.parent / receipt["SourceArchive"]) as archive:
            assert len(archive.namelist()) == 402
        assert len(list(path.parent.rglob("*.*"))) < 15
        assert self.verify().returncode == 0

    def test_unpacked_historical_receipts_remain_verifiable(self) -> None:
        self.capture()
        path, receipt = self.receipt()
        archive_path = path.parent / receipt["SourceArchive"]
        with zipfile.ZipFile(archive_path) as archive:
            archive.extractall(path.parent)
        archive_path.unlink()
        receipt["SchemaVersion"] = 2
        path.write_text(json.dumps(receipt))
        assert self.verify().returncode == 0

    def test_missing_or_unlisted_archive_sources_are_rejected(self) -> None:
        self.capture()
        path, receipt = self.receipt()
        archive_path = path.parent / receipt["SourceArchive"]
        with zipfile.ZipFile(archive_path) as archive:
            entries = {name: archive.read(name) for name in archive.namelist()}
        for mode in ("missing", "extra", "unsafe", "duplicate"):
            with zipfile.ZipFile(archive_path, "w") as archive:
                for index, (name, data) in enumerate(entries.items()):
                    if mode != "missing" or index != 0:
                        archive.writestr(name, data)
                if mode == "extra":
                    archive.writestr("package/4095.cs", b"// extra")
                elif mode == "unsafe":
                    archive.writestr("../escape.cs", b"// unsafe")
                elif mode == "duplicate":
                    with self.assertWarns(UserWarning):
                        archive.writestr(next(iter(entries)), b"// duplicate")
            assert self.verify().returncode != 0, mode

    def test_archive_cannot_register_as_a_second_physical_input(self) -> None:
        self.capture()
        path, receipt = self.receipt()
        archive = path.parent / receipt["SourceArchive"]
        payload = archive.read_bytes()
        receipt["Files"].append(
            {
                "Path": archive.name,
                "OriginalPath": archive.name,
                "Length": len(payload),
                "Sha256": hashlib.sha256(payload).hexdigest(),
            }
        )
        path.write_text(json.dumps(receipt))
        result = self.verify()
        assert result.returncode != 0
        assert "Duplicate physical Test Framework evidence path" in result.stderr
        assert "[test-framework]" not in result.stdout

    def test_archive_path_cannot_escape_snapshot(self) -> None:
        self.capture()
        path, receipt = self.receipt()
        for value in ("../sources.zip", "/sources.zip", "SOURCES.ZIP", "", None):
            changed: dict[str, object] = dict(receipt)
            changed["SourceArchive"] = value
            path.write_text(json.dumps(changed))
            assert self.verify().returncode != 0, value

    def test_core_resolution_is_reported_separately_from_manifest_request(self) -> None:
        self.environment["CONTROL_VERSION"] = "1.8.0"
        (self.package / "package.json").write_text(
            '{"name":"com.unity.test-framework","version":"1.8.0"}'
        )
        (self.project / "Packages/packages-lock.json").write_text(
            json.dumps(
                {
                    "dependencies": {
                        "com.unity.test-framework": {
                            "version": "1.8.0",
                            "source": "builtin",
                        }
                    }
                }
            )
        )
        self.capture()
        path, receipt = self.receipt()
        requested = json.loads((path.parent / "manifest.json").read_text())
        assert requested["dependencies"]["com.unity.test-framework"] == "1.4.6"
        assert receipt["PackageVersion"] == "1.8.0"
        result = self.verify()
        assert result.returncode == 0, result.stdout + result.stderr

    def test_collector_is_inactive_without_capture_argument(self) -> None:
        self.capture(with_argument=False)
        assert not self.output.exists()

    def test_missing_lock_retains_error_and_is_rejected(self) -> None:
        (self.project / "Packages/packages-lock.json").unlink()
        self.capture()
        assert len(list(self.output.glob("*/capture-error.txt"))) == 1
        result = self.verify(process_id=1)
        assert result.returncode != 0
        assert "capture was incomplete" in result.stderr

    def test_empty_source_scope_is_rejected(self) -> None:
        (self.package / "Editor/Source.cs").unlink()
        self.capture()
        assert len(list(self.output.glob("*/capture-error.txt"))) == 1
        assert self.verify(process_id=1).returncode != 0

    def test_valid_unity_package_source_paths_are_retained(self) -> None:
        relative = "Samples~/1_RunningTest_Project_Solution/Tests_1s/MyMathTests.cs"
        source = self.package / relative
        source.parent.mkdir(parents=True)
        source.write_text("// Registry sample path control")
        additional = self.package / "Samples~/Space and plus+/Unicode-λ.cs"
        additional.parent.mkdir(parents=True)
        additional.write_text("// Legal relative source path control")
        self.capture()
        result = self.verify()
        assert result.returncode == 0, result.stdout + result.stderr
        _, receipt = self.receipt()
        assert receipt["SourceCount"] == 3
        assert self.retained("package/" + relative) == source.read_bytes()

    def test_nested_package_sources_have_short_storage_paths_and_original_names(
        self,
    ) -> None:
        relative = (
            "Samples~/10_LongRunningTests_Solution/PlayModeTests_10s/PlayModeTests_10s.asmdef"
        )
        source = self.package / relative
        source.parent.mkdir(parents=True)
        source.write_text('{"name":"LongPathControl"}')
        self.capture()
        _path, receipt = self.receipt()
        entry = next(e for e in receipt["Files"] if e.get("OriginalPath") == "package/" + relative)
        assert len(entry["Path"]) <= 19
        assert self.retained(entry["OriginalPath"]) == source.read_bytes()
        assert self.verify().returncode == 0

    def test_oversized_source_is_refused_before_copy(self) -> None:
        (self.package / "Editor/Source.cs").write_bytes(b"x" * (16777216 + 1))
        self.capture()
        errors = list(self.output.glob("*/capture-error.txt"))
        assert len(errors) == 1
        assert "oversized" in errors[0].read_text()
        assert not (errors[0].parent / "package/Editor/Source.cs").exists()
        assert self.verify(process_id=1).returncode != 0

    def test_changed_source_after_capture_does_not_rewrite_retained_bytes(self) -> None:
        self.capture()
        _path, _ = self.receipt()
        before = self.retained("package/Editor/Source.cs")
        (self.package / "Editor/Source.cs").write_text("CHANGED EXTERNAL PACKAGE")
        assert self.retained("package/Editor/Source.cs") == before
        assert self.verify().returncode == 0

    def test_stale_process_or_project_is_rejected(self) -> None:
        self.capture()
        assert self.verify(process_id=1).returncode != 0
        assert self.verify(project=self.case / "other project").returncode != 0

    def test_tampered_metadata_source_and_module_bytes_are_rejected(self) -> None:
        self.capture()
        _path, receipt = self.receipt()
        for entry in receipt["Files"]:
            original = self.retained(entry["OriginalPath"])
            self.replace_retained(entry["OriginalPath"], original + b"tampered")
            result = self.verify()
            assert result.returncode != 0, entry["Path"]
            assert "evidence bytes differ" in result.stderr
            self.replace_retained(entry["OriginalPath"], original)

    def test_removed_module_duplicate_identity_and_wrong_mvid_are_rejected(
        self,
    ) -> None:
        self.capture()
        path, original = self.receipt()
        for mutation in (
            "removed",
            "duplicate",
            "mvid",
            "fullname",
            "source-count",
            "package-version",
        ):
            receipt = cast("EvidenceReceipt", json.loads(json.dumps(original)))
            if mutation == "removed":
                receipt["Assemblies"].pop()
            elif mutation == "duplicate":
                receipt["Assemblies"][1] = receipt["Assemblies"][0]
            elif mutation == "mvid":
                receipt["Assemblies"][0]["ModuleVersionId"] = "00000000-0000-0000-0000-000000000000"
            elif mutation == "fullname":
                receipt["Assemblies"][0]["FullName"] = "Wrong, Version=0.0.0.0"
            elif mutation == "source-count":
                receipt["SourceCount"] = 0
            else:
                receipt["PackageVersion"] = "1.4.99"
            path.write_text(json.dumps(receipt))
            assert self.verify().returncode != 0, mutation
        path.write_text(json.dumps(original))
        assert self.verify().returncode == 0

    def test_missing_metadata_and_unsafe_paths_are_rejected(self) -> None:
        self.capture()
        path, original = self.receipt()
        for relative in (
            "../escape",
            "/absolute",
            "package/../escape",
            "package\\escape",
            "package//escape",
            "package/./escape",
            "C:/absolute",
            "package/name:stream",
            "package/control\ncharacter",
            "   ",
        ):
            receipt = cast("EvidenceReceipt", json.loads(json.dumps(original)))
            receipt["Files"][0]["Path"] = relative
            path.write_text(json.dumps(receipt))
            result = self.verify()
            assert result.returncode != 0
            assert "Malformed or duplicate" in result.stderr
        receipt = cast("EvidenceReceipt", json.loads(json.dumps(original)))
        receipt["Files"] = [entry for entry in receipt["Files"] if entry["Path"] != "manifest.json"]
        path.write_text(json.dumps(receipt))
        assert self.verify().returncode != 0

    def test_invalid_original_paths_and_duplicate_source_mappings_are_rejected(
        self,
    ) -> None:
        self.capture()
        path, original = self.receipt()
        for value in (
            "../escape",
            "/absolute",
            "package/name:stream",
            "package//empty",
            "package/./part",
            "package/control\nname",
            "package\\part",
        ):
            receipt = cast("EvidenceReceipt", json.loads(json.dumps(original)))
            receipt["Files"][0]["OriginalPath"] = value
            path.write_text(json.dumps(receipt))
            assert self.verify().returncode != 0, value
        receipt = cast("EvidenceReceipt", json.loads(json.dumps(original)))
        receipt["Files"][1]["OriginalPath"] = receipt["Files"][0]["OriginalPath"]
        path.write_text(json.dumps(receipt))
        assert self.verify().returncode != 0

    @unittest.skipIf(os.name == "nt", "Linux host orchestration control")
    def test_real_invocation_path_binds_pid_and_never_reuses_capture(self) -> None:
        source = (
            self.project / "Assets/UhCiTestFrameworkEvidence/Editor/UhCiTestFrameworkEvidence.cs"
        )
        source.parent.mkdir(parents=True)
        source.write_text((ROOT / "scripts/unity/test-framework-evidence.cs.txt").read_text())
        rejections = {
            "missing": "No loaded Test Framework snapshot was captured",
            "wrong-process": "Test Framework snapshot does not match this Unity process/project",
            "stale-log": "Current invocation log was not persisted",
            "stale-diagnostics": "Current invocation diagnostics were not persisted",
        }
        for control in ("twice", "deep", "offset-time", *rejections):
            launches = 2 if control == "twice" else 1
            result = subprocess.run(
                [
                    require_tool("pwsh"),
                    "-NoProfile",
                    "-File",
                    str(self.invoker),
                    "-Root",
                    str(ROOT),
                    "-Project",
                    str(self.project),
                    "-Driver",
                    str(self.root / "bin/Driver.dll"),
                    "-DriverTimeoutSeconds",
                    str(DRIVER_TIMEOUT_SECONDS),
                    "-LogPath",
                    str(
                        self.case
                        / control
                        / (
                            "migration/OdinMigrationDictionaryImportVerificationTests/unity.log"
                            if control == "deep"
                            else control + ".log"
                        )
                    ),
                    "-ArtifactsPath",
                    str(self.case / control),
                    "-Control",
                    control,
                ],
                env=self.environment,
                capture_output=True,
                text=True,
                check=False,
                # Leave time for PowerShell and verification after all driver launches.
                timeout=(launches + 1) * DRIVER_TIMEOUT_SECONDS,
            )
            if control not in rejections:
                assert result.returncode == 0, result.stdout + result.stderr
                for capture in (self.case / control / "framework").iterdir():
                    assert (
                        json.loads((capture / "requested-manifest.json").read_text())
                        == self.manifest
                    )
                    invocation = cast(
                        "Invocation",
                        json.loads((capture / "invocation.json").read_text()),
                    )
                    receipt = cast(
                        "EvidenceReceipt",
                        json.loads(next(capture.glob("*/receipt.json")).read_text()),
                    )
                    assert invocation["ProcessId"] == receipt["ProcessId"]
                    assert invocation["ProjectPath"] == receipt["ProjectPath"]
                    retained_log = self.case / control / invocation["LogRelativePath"]
                    assert retained_log.read_text() == "HOST ORIGINAL PID " + str(
                        receipt["ProcessId"]
                    )
                    retained_diagnostics = retained_log.with_suffix(".execution-diagnostics.json")
                    assert (
                        json.loads(retained_diagnostics.read_text())["Process"]["ProcessId"]
                        == receipt["ProcessId"]
                    )
                    assert invocation["OriginalLogRelativePath"] == (
                        "migration/OdinMigrationDictionaryImportVerificationTests/unity.log"
                        if control == "deep"
                        else control + ".log"
                    )
            else:
                assert result.returncode != 0, control
                assert rejections[control] in result.stderr, result.stdout + result.stderr

    def test_persistent_changes_after_python_verification_are_refused(self) -> None:
        self.capture()
        receipt, _ = self.receipt()
        for relative in (
            "manifest.json",
            "sources.zip",
            "assemblies/nunit.framework.dll",
        ):
            path = receipt.parent / relative
            payload = path.read_bytes()
            result = self.verify(change_after_read=path)
            assert result.returncode != 0
            assert "Test Framework evidence changed during verification" in result.stderr
            assert "[test-framework]" not in result.stdout
            assert path.read_bytes() == payload + b"changed"
            path.write_bytes(payload)
        assert self.verify().returncode == 0

    @unittest.skipIf(os.name == "nt", "Windows holds read shares through verification")
    def test_posix_rejects_a_write_to_an_already_matched_file(self) -> None:
        self.capture()
        receipt, _ = self.receipt()
        manifest = receipt.parent / "manifest.json"
        original = manifest.read_bytes()
        result = self.verify(change_after_read=manifest, after_digest=True)
        assert manifest.read_bytes() == original + b"changed"
        assert result.returncode != 0
        assert "Test Framework evidence changed during verification" in result.stderr
        assert "[test-framework]" not in result.stdout
        manifest.write_bytes(original)
        assert self.verify().returncode == 0

    def test_identical_bytes_cannot_replace_an_already_observed_file(self) -> None:
        self.capture()
        receipt, _ = self.receipt()
        manifest = receipt.parent / "manifest.json"
        original = manifest.read_bytes()
        inode = manifest.stat().st_ino
        result = self.verify(change_after_read=manifest, replace_file=True)
        assert manifest.read_bytes() == original
        assert manifest.stat().st_ino != inode
        assert result.returncode != 0
        assert "Test Framework evidence changed during verification" in result.stderr
        assert "[test-framework]" not in result.stdout

    def test_isolated_worker_checks_evidence_without_powershell_native_commands(self) -> None:
        self.capture()
        _, receipt = self.receipt()
        driver = self.case / "worker.ps1"
        (self.project / "--owned Ω.log").write_text("Native Crash Reporting")
        (self.project / "result Ω.xml").write_text(
            '<test-run><test-case classname="Fixture.Ω" result="Passed"/></test-run>',
            encoding="utf-8",
        )
        driver.write_text(
            r"""param($Library, $Directory, $ProcessId, $Project)
            Set-StrictMode -Version Latest
            $ErrorActionPreference = 'Stop'
            . (Join-Path $Library 'catastrophic-patterns.ps1')
            . (Join-Path $Library 'test-framework-evidence.ps1')
            . (Join-Path $Library 'compilation-fixture-results.ps1')
            Set-Location -LiteralPath $Project
            $commands = Set-PSBreakpoint -Command git*,uv* -Action {}
            $null = git --version
            $null = & (Get-Command uv -CommandType Application | Select-Object -First 1).Source --version
            if ($commands[0].HitCount -ne 1 -or $commands[1].HitCount -ne 1) { throw 'Unobserved native launch control.' }
            $global:LASTEXITCODE = 41
            $summary = Get-NativeReportSummary -LogPath '--owned Ω.log'
            if ($summary.NativeReportHeaderCount -ne 1) { throw 'The worker lost its native observation.' }
            Assert-UnityTestFrameworkEvidence -Directory $Directory -ProcessId $ProcessId -Project $Project
            Assert-UnityCompilationFixtureResults -Path 'result Ω.xml' -FixtureName 'Fixture.Ω'
            if ($commands[0].HitCount -ne 1 -or $commands[1].HitCount -ne 1) {
                throw "Evidence used the PowerShell native command processor. Git and uv counts including controls were $($commands.HitCount)."
            }
            if ($global:LASTEXITCODE -ne 41) { throw 'Evidence replaced the caller exit status.' }
            """,
            encoding="utf-8",
        )
        result = subprocess.run(
            [
                require_tool("pwsh"),
                "-NoProfile",
                "-NonInteractive",
                "-File",
                str(driver),
                str(ROOT / "scripts/unity/lib"),
                str(self.output),
                str(receipt["ProcessId"]),
                str(self.project),
            ],
            env=self.environment,
            capture_output=True,
            text=True,
            timeout=30,
        )
        assert result.returncode == 0, result.stdout + result.stderr
        assert "[test-framework]" in result.stdout

    def test_git_failure_is_distinct_from_a_recorded_revision_mismatch(self) -> None:
        self.capture()
        self.environment["GIT_DIR"] = str(self.case / "missing")
        result = self.verify()
        assert result.returncode != 0
        assert "git rev-parse exited 128" in result.stderr
        assert "checkout does not match" not in result.stderr
        assert "[test-framework]" not in result.stdout

    def test_verifier_rejects_an_unrelated_recorded_checkout(self) -> None:
        self.capture()
        result = self.verify(recorded_revision="0" * 40)
        assert result.returncode != 0
        assert "verifier checkout does not match" in result.stderr
        assert "[test-framework]" not in result.stdout

    def test_no_snapshot_is_not_success(self) -> None:
        self.output.mkdir()
        assert self.verify(process_id=1).returncode != 0


if __name__ == "__main__":
    unittest.main(verbosity=2)
