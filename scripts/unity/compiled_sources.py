"""Fail when Unity compiled another list of package files than the files on disk.

Unity can keep an old file list for an assembly after a file was added. The compiler
then succeeds without the new file, and the tests in it never run. This check reads
the response files that Unity gave the compiler in one run and compares them with the
package. Files outside the package, such as generated anchors, are not compared.
"""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import cast

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from cli_encoding import configure_output

SOURCE_ROOTS = ("Runtime", "Editor", "Styles", "Tests")
# The script graphs whose assemblies each mode runs: E for the editor, P for the player.
MODES = {"editmode": "E", "playmode": "E", "standalone": "EP"}
GRAPH_NAMES = {"E": "editor", "P": "player"}
PLATFORMS = {"E": "Editor", "P": "WindowsStandalone64"}
# Unity names a script graph <build target><output hash><E or P><options>.
GRAPH = re.compile(r'--dagfile="?Library[/\\]Bee[/\\]([0-9]+[0-9a-f]{5}([EP])([A-Za-z]*))\.dag\b')
OPTION = re.compile(r"[-/][A-Za-z]+[:+-]")
TEST_DEFINE = "UNITY_INCLUDE_TESTS"
PROJECT_DEFINES = frozenset((TEST_DEFINE, "WALLSTOP_PROTO_ONLY"))
LISTED_FILES = 20


@dataclass(frozen=True)
class Assembly:
    name: str
    include: frozenset[str]
    exclude: frozenset[str]
    constraints: tuple[str, ...]
    version_defines: tuple[tuple[str, str], ...]
    sources: dict[str, str]


def path_key(path: str | Path) -> str:
    return os.path.normcase(os.path.abspath(path))  # noqa: PTH100 - Unity keeps links in its paths.


def _strings(definition: dict[str, object], field: str) -> tuple[str, ...]:
    return tuple(cast("list[str]", definition.get(field) or []))


def _read_assembly(path: Path) -> Assembly:
    definition = cast("dict[str, object]", json.loads(path.read_text(encoding="utf-8-sig")))
    versions = cast("list[dict[str, str]]", definition.get("versionDefines") or [])
    return Assembly(
        name=str(definition["name"]),
        include=frozenset(_strings(definition, "includePlatforms")),
        exclude=frozenset(_strings(definition, "excludePlatforms")),
        constraints=_strings(definition, "defineConstraints"),
        version_defines=tuple((entry["name"], entry["define"]) for entry in versions),
        sources={},
    )


def package_assemblies(repository: Path) -> list[Assembly]:
    """Give every imported C# file to the assembly definition in its nearest folder."""
    assemblies: list[Assembly] = []
    for root in SOURCE_ROOTS:
        if not (repository / root).is_dir():
            raise ValueError(f"The package has no {root} folder.")
        owners: dict[Path, Assembly | None] = {}
        for name, folders, files in os.walk(repository / root):
            folder = Path(name)
            folders[:] = [
                item
                for item in folders
                if item[0] != "." and item[-1] != "~" and item.lower() != "cvs"
            ]
            paths = [folder / item for item in sorted(files) if item[0] != "."]
            owner = owners.get(folder.parent)
            definitions = [path for path in paths if path.suffix.lower() == ".asmdef"]
            if len(definitions) > 1:
                raise ValueError(f"{folder} has more than one assembly definition.")
            if definitions:
                owner = _read_assembly(definitions[0])
                assemblies.append(owner)
            owners[folder] = owner
            for path in paths:
                relative = path.relative_to(repository).as_posix()
                if path.suffix.lower() == ".asmref":
                    raise ValueError(f"This check cannot assign sources through {relative}.")
                if path.suffix.lower() == ".cs":
                    if owner is None:
                        raise ValueError(f"{relative} belongs to no assembly definition.")
                    owner.sources[path_key(path)] = relative
    return assemblies


def _holds(constraint: str, defined: frozenset[str], known: frozenset[str]) -> bool:
    symbol = constraint.removeprefix("!").strip()
    if symbol not in known:
        raise ValueError(f"This check does not know the define constraint {constraint}")
    return (symbol in defined) != constraint.startswith("!")


def expected_assemblies(
    assemblies: list[Assembly], kind: str, defines: frozenset[str], packages: frozenset[str]
) -> dict[str, Assembly]:
    """Select the assemblies that Unity compiles for the editor (E) or the player (P)."""
    platform = PLATFORMS[kind]
    expected: dict[str, Assembly] = {}
    for assembly in assemblies:
        versions = assembly.version_defines
        enabled = {define for package, define in versions if package in packages}
        defined = defines | {TEST_DEFINE} | enabled
        known = PROJECT_DEFINES | defines | {define for _, define in versions}
        try:
            allowed = [_holds(entry, defined, known) for entry in assembly.constraints]
        except ValueError as error:
            raise ValueError(f"{assembly.name}: {error}.") from error
        included = not assembly.include or platform in assembly.include
        if all(allowed) and included and platform not in assembly.exclude:
            if not assembly.sources:
                raise ValueError(f"{assembly.name} has no source files.")
            expected[assembly.name] = assembly
    return expected


def used_graphs(log: Path, kind: str) -> list[str]:
    """Name the script graphs of one kind that this run built, from its Unity log."""
    graphs = {
        name
        for name, graph_kind, options in GRAPH.findall(
            log.read_text(encoding="utf-8", errors="replace")
        )
        if graph_kind == kind and "SkipCompile" not in options
    }
    if not graphs:
        raise ValueError(f"The Unity log {log} names no {GRAPH_NAMES[kind]} script graph.")
    return sorted(graphs)


def compiled_sources(project: Path, graph: str, assembly: str) -> set[str]:
    path = project / f"Library/Bee/artifacts/{graph}.dag/{assembly}.rsp"
    if not path.is_file():
        raise ValueError(f"The script graph {graph} has no source list for {assembly}: {path}")
    entries = (line.strip() for line in path.read_text(encoding="utf-8-sig").splitlines())
    return {
        path_key(project / entry.strip('"'))
        for entry in entries
        if entry.strip('"').lower().endswith(".cs") and not OPTION.match(entry)
    }


def _describe(problem: str, paths: list[str]) -> list[str]:
    lines = [f"  {problem}: {path}" for path in sorted(paths)]
    if len(lines) > LISTED_FILES:
        rest = len(lines) - LISTED_FILES
        lines[LISTED_FILES:] = [f"  {problem}: and {rest} more"]
    return lines


def check_sources(
    *,
    mode: str,
    repository: Path,
    project: Path,
    log: Path,
    requested: tuple[str, ...],
    defines: frozenset[str],
) -> str:
    if not requested:
        raise ValueError("The run requests no test assembly, so there is nothing to compare.")
    manifest = json.loads((project / "Packages/manifest.json").read_text(encoding="utf-8-sig"))
    packages = frozenset(cast("dict[str, str]", manifest["dependencies"]))
    assemblies = package_assemblies(repository)
    package = path_key(repository) + os.sep
    for name in set(requested) - {assembly.name for assembly in assemblies}:
        raise ValueError(f"The package has no assembly {name}, which this run requests.")
    skipped: set[str] = set()
    problems: list[str] = []
    compared: list[str] = []
    for kind in MODES[mode]:
        expected = expected_assemblies(assemblies, kind, defines, packages)
        # The player runs the requested assemblies in standalone mode, the editor otherwise.
        # Unity passes over a requested assembly whose constraints fail, such as the Odin tests.
        if kind == MODES[mode][-1]:
            skipped = set(requested) - expected.keys()
            if skipped == set(requested):
                raise ValueError(f"{mode} compiles none of the requested assemblies.")
        for graph in used_graphs(log, kind):
            files = 0
            for name, assembly in sorted(expected.items()):
                compiled = compiled_sources(project, graph, name)
                on_disk = assembly.sources
                missing = [on_disk[key] for key in on_disk.keys() - compiled]
                extra = [
                    key.removeprefix(package).replace(os.sep, "/")
                    for key in compiled - on_disk.keys()
                    if key.startswith(package)
                ]
                problems += _describe(f"{graph} {name}: on disk but not compiled", missing)
                problems += _describe(f"{graph} {name}: compiled but not on disk", extra)
                files += len(on_disk)
            compared.append(f"{graph} {len(expected)} assemblies and {files} files")
    if problems:
        raise ValueError("\n".join(["Unity compiled an old source list:", *problems]))
    report = f"Unity compiled the files on disk: {', '.join(compared)}."
    if skipped:
        report += f" Requested but not part of this mode: {', '.join(sorted(skipped))}."
    return report


def main() -> int:
    configure_output()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=sorted(MODES), required=True)
    parser.add_argument("--repository", type=Path, required=True)
    parser.add_argument("--project", type=Path, required=True)
    parser.add_argument("--log", type=Path, required=True, help="Unity log of the run to check")
    parser.add_argument("--assembly-names", required=True, help="semicolon-separated names")
    parser.add_argument("--define", action="append", default=[])
    options = parser.parse_args()
    try:
        print(
            check_sources(
                mode=options.mode,
                repository=options.repository,
                project=options.project,
                log=options.log,
                requested=tuple(filter(None, map(str.strip, options.assembly_names.split(";")))),
                defines=frozenset(options.define),
            )
        )
    except (KeyError, OSError, ValueError) as error:
        print(error)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
