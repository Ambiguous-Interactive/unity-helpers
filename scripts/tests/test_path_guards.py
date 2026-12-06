"""Controls for the production path-guard whitespace gate (#867)."""

from __future__ import annotations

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
    assert gate.main(["--root", str(tmp_path)]) == 1
    error = capsys.readouterr().err
    assert "file=Editor/Planted.cs,line=5" in error
    assert "use string.IsNullOrWhiteSpace, or add an ALLOWLIST entry" in error


def test_tests_tree_is_out_of_scope(tmp_path: Path) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Tests/Editor/Fixture.cs", "if (string.IsNullOrEmpty(path)) return;")
    assert gate.main(["--root", str(tmp_path)]) == 0


def test_allowlist_entry_suppresses_and_stale_entry_fails(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Allowed.cs", "if (string.IsNullOrEmpty(rawPath)) return;")
    monkeypatch.setattr(gate, "ALLOWLIST", {("Runtime/Allowed.cs", "rawPath"): "reason"})
    assert gate.main(["--root", str(tmp_path)]) == 0
    (tmp_path / "Runtime" / "Allowed.cs").unlink()
    assert gate.main(["--root", str(tmp_path)]) == 1


def test_empty_corpus_fails(tmp_path: Path) -> None:
    (tmp_path / "Runtime").mkdir()
    (tmp_path / "Editor").mkdir()
    assert gate.main(["--root", str(tmp_path)]) == 1


def test_repository_is_green() -> None:
    assert gate.main([]) == 0


def test_allowlist_entries_carry_reasons() -> None:
    assert all(reason.strip() for reason in gate.ALLOWLIST.values())
