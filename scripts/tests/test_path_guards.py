"""Controls for the production path-guard whitespace gate (#867)."""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))

import lint_path_guards as gate  # noqa: E402 - path setup is above.


def wrap(statement: str) -> str:
    return "class C\n{\n    void M()\n    {\n        " + statement + "\n    }\n}\n"


@pytest.mark.parametrize(
    ("statement", "argument"),
    [
        pytest.param("if (string.IsNullOrEmpty(path)) return;", "path", id="bare-path"),
        pytest.param("if (IsNullOrEmpty(assetPath)) return;", "assetPath", id="static-using"),
        pytest.param(
            "if (string.IsNullOrEmpty(settings.OutputFolder)) return;",
            "settings.OutputFolder",
            id="member-folder",
        ),
        pytest.param(
            "if (string.IsNullOrEmpty( targetDirectory )) return;",
            "targetDirectory",
            id="padded-directory",
        ),
        pytest.param("if (String.IsNullOrEmpty(_outputDir)) return;", "_outputDir", id="dir"),
        pytest.param(
            "if (string.IsNullOrEmpty(settings.IOPath)) return;",
            "settings.IOPath",
            id="acronym-path",
        ),
        pytest.param(
            "if (Text.IsNullOrEmpty(outputPath)) return;",
            "outputPath",
            id="string-type-alias",
        ),
        pytest.param(
            "if (System.String.IsNullOrEmpty(entry?.FileName)) return;",
            "entry?.FileName",
            id="conditional-filename",
        ),
        pytest.param("if (string.IsNullOrEmpty(file)) return;", "file", id="whole-file"),
    ],
)
def test_path_guard_is_rejected(statement: str, argument: str) -> None:
    violations = gate.analyze_source("Runtime/New.cs", wrap(statement))
    assert [(violation.line, violation.argument) for violation in violations] == [(5, argument)]


@pytest.mark.parametrize(
    "statement",
    [
        pytest.param("if (!string.IsNullOrEmpty(PropertyPathFilter)) return;", id="filter"),
        pytest.param("if (string.IsNullOrEmpty(contents)) return;", id="contents"),
        pytest.param("if (string.IsNullOrEmpty(manifestText)) return;", id="text"),
        pytest.param("if (string.IsNullOrWhiteSpace(path)) return;", id="whitespace-aware"),
        pytest.param("if (string.IsNullOrEmpty(profile)) return;", id="lowercase-file-suffix"),
        pytest.param("if (paths.IsNullOrEmpty()) return;", id="list-extension"),
        pytest.param("if (string.IsNullOrEmpty(GetPath())) return;", id="call-argument"),
        pytest.param("// string.IsNullOrEmpty(path)", id="line-comment"),
        pytest.param("/* string.IsNullOrEmpty(path) */", id="block-comment"),
        pytest.param('string text = "string.IsNullOrEmpty(path)";', id="string-literal"),
    ],
)
def test_non_path_guard_is_accepted(statement: str) -> None:
    assert gate.analyze_source("Runtime/New.cs", wrap(statement)) == []


def test_path_guard_inside_an_interpolation_hole_is_rejected() -> None:
    statement = 'string text = $"{(string.IsNullOrEmpty(assetPath) ? "a" : "b")}";'
    violations = gate.analyze_source("Runtime/New.cs", wrap(statement))
    assert [(violation.line, violation.argument) for violation in violations] == [(5, "assetPath")]


@pytest.mark.parametrize(
    ("statement", "expected"),
    [
        pytest.param(
            'string text = $"{(string.IsNullOrEmpty(contents) ? "a" : "b")}";',
            [],
            id="non-path-hole",
        ),
        pytest.param(
            'string text = $"string.IsNullOrEmpty(path) {value}";',
            [],
            id="literal-text",
        ),
        pytest.param(
            'string text = $@"{(string.IsNullOrEmpty(outputFolder) ? "a" : "b")}";',
            ["outputFolder"],
            id="verbatim-hole",
        ),
        pytest.param(
            'string text = $"""{(string.IsNullOrEmpty(targetDirectory) ? "a" : "b")}""";',
            ["targetDirectory"],
            id="raw-hole",
        ),
        pytest.param(
            'string text = @$"{(string.IsNullOrEmpty(assetFolder) ? "a" : "b")}";',
            ["assetFolder"],
            id="at-dollar-hole",
        ),
        pytest.param(
            'string text = $@"{{ string.IsNullOrEmpty(assetPath) }}";',
            [],
            id="verbatim-escaped-braces",
        ),
        pytest.param(
            'string text = $"{number:string.IsNullOrEmpty(filePath)}";',
            [],
            id="format-text",
        ),
        pytest.param(
            'string text = $"{flag ? "a" : string.IsNullOrEmpty(assetPath) ? "e" : "s"}";',
            ["assetPath"],
            id="conditional-colon",
        ),
    ],
)
def test_interpolation_forms_keep_the_path_verdict(statement: str, expected: list[str]) -> None:
    violations = gate.analyze_source("Runtime/New.cs", wrap(statement))
    assert [violation.argument for violation in violations] == expected


def plant(root: Path, relative: str, statement: str) -> None:
    target = root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(wrap(statement), encoding="utf-8")


def production_tree(root: Path) -> None:
    plant(root, "Runtime/Clean.cs", "if (string.IsNullOrWhiteSpace(path)) return;")
    plant(root, "Editor/Clean.cs", "if (string.IsNullOrWhiteSpace(folder)) return;")


def test_planted_violation_is_red(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Editor/Planted.cs", "if (string.IsNullOrEmpty(assetPath)) return;")
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 1
    error = capsys.readouterr().err
    assert "file=Editor/Planted.cs,line=5" in error
    assert "use string.IsNullOrWhiteSpace, or add an ALLOWLIST entry" in error


def test_tests_tree_is_out_of_scope(tmp_path: Path) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Tests/Editor/Fixture.cs", "if (string.IsNullOrEmpty(path)) return;")
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 0


def test_ignore_allowlist_isolates_fixture_trees(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    production_tree(tmp_path)
    monkeypatch.setattr(
        gate, "ALLOWLIST", {("Runtime/Missing.cs", "filePath"): gate.Allowance(1, "reason")}
    )
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 0


def allow(monkeypatch: pytest.MonkeyPatch, count: int) -> None:
    monkeypatch.setattr(
        gate, "ALLOWLIST", {("Runtime/Allowed.cs", "rawPath"): gate.Allowance(count, "reason")}
    )


def test_allowlisted_guard_is_accepted(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Allowed.cs", "if (string.IsNullOrEmpty(rawPath)) return;")
    allow(monkeypatch, 1)
    assert gate.main(["--root", str(tmp_path)]) == 0


def test_new_guard_on_allowlisted_argument_is_red(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    plant(
        tmp_path,
        "Runtime/Allowed.cs",
        "if (string.IsNullOrEmpty(rawPath)) return; if (string.IsNullOrEmpty(rawPath)) return;",
    )
    allow(monkeypatch, 1)
    assert gate.main(["--root", str(tmp_path)]) == 1
    assert "(1 allowlisted in this file)" in capsys.readouterr().err


@pytest.mark.parametrize("remaining", [0, 1], ids=["removed", "reduced"])
def test_stale_allowlist_count_is_red(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, remaining: int
) -> None:
    production_tree(tmp_path)
    if remaining:
        plant(tmp_path, "Runtime/Allowed.cs", "if (string.IsNullOrEmpty(rawPath)) return;")
    allow(monkeypatch, 2)
    assert gate.main(["--root", str(tmp_path)]) == 1


def test_empty_corpus_fails(tmp_path: Path) -> None:
    (tmp_path / "Runtime").mkdir()
    (tmp_path / "Editor").mkdir()
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 1


@pytest.mark.parametrize(
    ("guard", "expected"),
    [
        pytest.param("string.IsNullOrEmpty(path)", 1, id="empty-guard-red"),
        pytest.param("string.IsNullOrWhiteSpace(path)", 0, id="whitespace-guard-green"),
    ],
)
def test_command_line_reports_through_its_exit_code(
    tmp_path: Path, guard: str, expected: int
) -> None:
    for folder in ("Runtime", "Editor"):
        (tmp_path / folder).mkdir()
        source = wrap(f"if ({guard}) return;").replace("void M()", "void M(string path)")
        (tmp_path / folder / "Guard.cs").write_text(source, encoding="utf-8")
    result = subprocess.run(
        [
            sys.executable,
            str(ROOT / "scripts/lint_path_guards.py"),
            "--root",
            str(tmp_path),
            "--ignore-allowlist",
        ],
        capture_output=True,
        text=True,
        check=False,
        timeout=60,
    )
    assert result.returncode == expected, result.stdout + result.stderr


def test_repository_is_green() -> None:
    assert gate.main([]) == 0


def test_allowlist_entries_carry_reasons_and_counts() -> None:
    assert all(entry.reason.strip() and entry.count > 0 for entry in gate.ALLOWLIST.values())
