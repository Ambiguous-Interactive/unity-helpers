"""Exercise the comparison between Unity's compiler file lists and the files on disk."""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "unity"))
from compiled_sources import check_sources, expected_assemblies, package_assemblies

ROOT = Path(__file__).resolve().parents[2]
EDITOR = "1900b0aE"
PLAYER = "1900b0aPChkIns"
CORE = "Package"
TESTS = "Package.Tests"
TOOLS = "Package.Editor"


class Run:
    """One package, one generated project and the log of one Unity run."""

    def __init__(self, folder: Path) -> None:
        self.repository = folder / "package"
        self.project = folder / "project"
        self.log = folder / "unity.log"
        for name in ("Runtime", "Editor", "Styles", "Tests"):
            (self.repository / name).mkdir(parents=True)
        self.assembly("Runtime", CORE)
        self.assembly("Editor", TOOLS, includePlatforms=["Editor"])
        self.assembly("Tests", TESTS, defineConstraints=["UNITY_INCLUDE_TESTS"])
        for path in ("Runtime/A.cs", "Runtime/Deep/B.cs", "Editor/Tool.cs", "Tests/ATests.cs"):
            self.source(path)
        (self.project / "Packages").mkdir(parents=True)
        self.packages("com.unity.test-framework")
        self.graphs(EDITOR, PLAYER, "1900b0aESkipCompile", "Playerdd75ef4e")
        self.compiled(EDITOR, CORE, "Runtime/A.cs", "Runtime/Deep/B.cs")
        self.compiled(EDITOR, TOOLS, "Editor/Tool.cs")
        self.compiled(EDITOR, TESTS, "Tests/ATests.cs")
        self.compiled(PLAYER, CORE, "Runtime/A.cs", "Runtime/Deep/B.cs")
        self.compiled(PLAYER, TESTS, "Tests/ATests.cs")

    def assembly(self, folder: str, name: str, **fields: object) -> None:
        path = self.repository / folder / f"{name}.asmdef"
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps({"name": name, **fields}), encoding="utf-8")

    def source(self, path: str) -> None:
        target = self.repository / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text("", encoding="utf-8")

    def packages(self, *names: str) -> None:
        manifest = {"dependencies": dict.fromkeys(names, "1.0.0")}
        (self.project / "Packages/manifest.json").write_text(json.dumps(manifest), encoding="utf-8")

    def graphs(self, *names: str) -> None:
        lines = [
            f'Starting: bee_backend --ipc --dagfile="Library/Bee/{name}.dag" ScriptAssemblies\n'
            for name in names
        ]
        self.log.write_text("".join(lines), encoding="utf-8")

    def list_path(self, graph: str, assembly: str) -> Path:
        return self.project / f"Library/Bee/artifacts/{graph}.dag/{assembly}.rsp"

    def compiled(self, graph: str, assembly: str, *paths: str) -> None:
        target = self.list_path(graph, assembly)
        target.parent.mkdir(parents=True, exist_ok=True)
        lines = ["-target:library", f'-out:"{assembly}.dll"', '/additionalfile:"Extra.cs"']
        lines += [f'"{self.repository / path}"' for path in paths]
        target.write_text("\n".join(lines), encoding="utf-8")

    def check(
        self, mode: str = "standalone", *defines: str, requested: tuple[str, ...] = (TESTS,)
    ) -> str:
        return check_sources(
            mode=mode,
            repository=self.repository,
            project=self.project,
            log=self.log,
            requested=requested,
            defines=frozenset(defines),
        )


@pytest.fixture
def run(tmp_path: Path) -> Run:
    return Run(tmp_path)


def test_equal_lists_pass_and_name_what_was_compared(run: Run) -> None:
    assert run.check() == (
        "Unity compiled the files on disk: "
        "1900b0aE 3 assemblies and 4 files, 1900b0aPChkIns 2 assemblies and 3 files."
    )
    assert "1900b0aP" not in run.check("editmode")
    assert "1900b0aP" not in run.check("playmode")


@pytest.mark.parametrize("graph", [EDITOR, PLAYER])
def test_old_list_without_an_added_file_fails(run: Run, graph: str) -> None:
    run.compiled(graph, CORE, "Runtime/A.cs")
    with pytest.raises(ValueError, match="old source list") as failure:
        run.check()
    assert str(failure.value).splitlines()[1:] == [
        f"  {graph} {CORE}: on disk but not compiled: Runtime/Deep/B.cs"
    ]


def test_old_list_with_a_removed_or_moved_file_fails(run: Run) -> None:
    (run.repository / "Runtime/A.cs").rename(run.repository / "Runtime/Renamed.cs")
    with pytest.raises(ValueError, match="old source list") as failure:
        run.check("editmode")
    assert str(failure.value).splitlines()[1:] == [
        f"  {EDITOR} {CORE}: on disk but not compiled: Runtime/Renamed.cs",
        f"  {EDITOR} {CORE}: compiled but not on disk: Runtime/A.cs",
    ]


def test_long_differences_are_counted(run: Run) -> None:
    for index in range(25):
        run.source(f"Runtime/Many/F{index:02}.cs")
    with pytest.raises(ValueError, match="and 5 more"):
        run.check("editmode")


@pytest.mark.parametrize("graph", [EDITOR, PLAYER])
def test_missing_list_fails(run: Run, graph: str) -> None:
    run.list_path(graph, TESTS).unlink()
    with pytest.raises(ValueError, match=rf"{graph} has no source list for {TESTS}"):
        run.check()


@pytest.mark.parametrize(
    ("graphs", "missing"),
    [
        ((), "editor"),
        ((PLAYER,), "editor"),
        ((EDITOR,), "player"),
        ((EDITOR, "Playerdd75ef4e"), "player"),
        ((PLAYER, "1900b0aESkipCompile"), "editor"),
    ],
)
def test_run_without_a_script_graph_fails(run: Run, graphs: tuple[str, ...], missing: str) -> None:
    run.graphs(*graphs)
    with pytest.raises(ValueError, match=f"names no {missing} script graph"):
        run.check()


def test_every_graph_of_the_run_is_compared(run: Run) -> None:
    run.graphs(EDITOR, "1900b0aEDbg")
    with pytest.raises(ValueError, match="1900b0aEDbg has no source list"):
        run.check("editmode")


def test_list_of_an_assembly_that_this_mode_does_not_compile_is_ignored(run: Run) -> None:
    run.assembly("Tests/Reflex", "Package.Reflex", defineConstraints=["!WALLSTOP_PROTO_ONLY"])
    run.source("Tests/Reflex/R.cs")
    run.compiled(EDITOR, "Package.Reflex", "Tests/Reflex/Old.cs")
    assert "3 assemblies" in run.check("editmode", "WALLSTOP_PROTO_ONLY")
    with pytest.raises(ValueError, match=r"Tests/Reflex/Old\.cs"):
        run.check("editmode")


def test_installed_package_enables_its_assembly(run: Run) -> None:
    run.assembly(
        "Runtime/Reflex",
        "Package.Reflex",
        defineConstraints=["REFLEX_PRESENT"],
        versionDefines=[{"name": "reflex", "expression": "0.0.1", "define": "REFLEX_PRESENT"}],
    )
    run.source("Runtime/Reflex/R.cs")
    assert "3 assemblies" in run.check("editmode")
    run.packages("com.unity.test-framework", "reflex")
    with pytest.raises(ValueError, match=r"no source list for Package\.Reflex"):
        run.check("editmode")


def test_requested_assembly_that_lost_its_last_source_fails(run: Run) -> None:
    (run.repository / "Tests/ATests.cs").unlink()
    with pytest.raises(ValueError, match=rf"{TESTS} has no source files"):
        run.check("editmode", requested=(TESTS, TOOLS))


def test_requested_assembly_that_the_mode_leaves_out_is_named(run: Run) -> None:
    assert "not part of this mode" not in run.check("editmode", requested=(TESTS, TOOLS))
    report = run.check("standalone", requested=(TESTS, TOOLS))
    assert report.endswith(" Requested but not part of this mode: Package.Editor.")
    with pytest.raises(ValueError, match="standalone compiles none of the requested assemblies"):
        run.check("standalone", requested=(TOOLS,))
    with pytest.raises(ValueError, match=r"The package has no assembly Package\.Typo"):
        run.check("standalone", requested=(TESTS, "Package.Typo"))


@pytest.mark.parametrize(
    ("path", "problem"),
    [
        ("Styles/Loose.cs", "Styles/Loose.cs belongs to no assembly"),
        ("Tests/Joined/Other.asmref", "cannot assign sources through Tests/Joined/Other.asmref"),
        ("Tests/Second.asmdef", "more than one assembly definition"),
    ],
)
def test_files_without_one_clear_assembly_fail(run: Run, path: str, problem: str) -> None:
    run.source(path)
    with pytest.raises(ValueError, match=problem):
        run.check()


def test_unknown_constraint_fails(run: Run) -> None:
    run.assembly("Styles", "Package.Styles", defineConstraints=["SOMETHING_NEW"])
    run.source("Styles/S.cs")
    with pytest.raises(ValueError, match=r"Package.Styles.*SOMETHING_NEW"):
        run.check()


def test_files_that_unity_does_not_import_are_ignored(run: Run) -> None:
    for path in (
        "Tests/Acceptance~/Loose.cs",
        "Tests/.hidden/Loose.cs",
        "Tests/.Loose.cs",
        "Tests/CvS/Local.cs",
    ):
        run.source(path)
    run.check()


def test_missing_source_root_fails(run: Run) -> None:
    (run.repository / "Styles").rmdir()
    with pytest.raises(ValueError, match="Styles"):
        run.check()


@pytest.mark.parametrize(
    ("mode", "requested", "code", "text"),
    [
        ("standalone", TESTS, 0, "Unity compiled the files on disk"),
        ("standalone", "", 1, "requests no test assembly"),
        ("export", TESTS, 2, "invalid choice"),
    ],
)
def test_command_reports_its_verdict(
    run: Run, mode: str, requested: str, code: int, text: str
) -> None:
    result = subprocess.run(
        [
            sys.executable,
            str(ROOT / "scripts/unity/compiled_sources.py"),
            f"--mode={mode}",
            f"--repository={run.repository}",
            f"--project={run.project}",
            f"--log={run.log}",
            f"--assembly-names={requested}",
            "--define=SINGLE_THREADED",
        ],
        capture_output=True,
        check=False,
        encoding="utf-8",
        timeout=60,
    )
    assert result.returncode == code
    assert text in result.stdout + result.stderr


def test_real_package_has_an_expectation_for_every_mode() -> None:
    assemblies = package_assemblies(ROOT)
    framework = frozenset(("com.unity.test-framework",))
    editor = expected_assemblies(assemblies, "E", frozenset(), framework)
    player = expected_assemblies(assemblies, "P", frozenset(), framework)
    proto = expected_assemblies(assemblies, "P", frozenset(("WALLSTOP_PROTO_ONLY",)), framework)
    prefix = "WallstopStudios.UnityHelpers"
    assert {prefix, f"{prefix}.Editor", f"{prefix}.Tests.Editor"} <= editor.keys()
    assert {prefix, f"{prefix}.Tests.Runtime"} <= player.keys() < editor.keys()
    assert {prefix, f"{prefix}.Tests.ProtoOnly"} <= proto.keys() < player.keys()
    assert f"{prefix}.Tests.Runtime" not in proto
    # The EditMode jobs request this assembly, but no runner has Odin Inspector.
    assert f"{prefix}.Tests.Editor.Utils.Odin" not in editor
    for assembly in assemblies:
        assert assembly.sources, assembly.name


def test_real_constraints_use_version_defines_that_accept_every_version() -> None:
    for path in ROOT.glob("[RESTU]*/**/*.asmdef"):
        if any(part.endswith("~") for part in path.parts):
            continue
        definition = json.loads(path.read_text(encoding="utf-8-sig"))
        constraints = " ".join(definition.get("defineConstraints", []))
        for entry in definition.get("versionDefines", []):
            if entry["define"] in constraints.replace("!", "").split():
                assert entry["expression"] == "0.0.1", f"{path}: {entry}"
