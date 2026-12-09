"""Controls for the production LINQ ban (#847)."""

from __future__ import annotations

import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))

import lint_linq as gate  # noqa: E402 - path setup is above.


def wrap(directive: str) -> str:
    return "namespace Probe\n{\n    " + directive + "\n}\n"


def body(statement: str) -> str:
    return "class C\n{\n    void M()\n    {\n        " + statement + "\n    }\n}\n"


def plant(root: Path, relative: str, directive: str = "using System.Linq;") -> None:
    target = root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(wrap(directive), encoding="utf-8")


def production_tree(root: Path) -> None:
    plant(root, "Runtime/Clean.cs", "using System.Collections.Generic;")
    plant(root, "Editor/Clean.cs", "using System.Collections.Generic;")


@pytest.mark.parametrize(
    "directive",
    [
        pytest.param("using System.Linq;", id="plain"),
        pytest.param("global using System.Linq;", id="global"),
        pytest.param("using  System . Linq ;", id="padded"),
        pytest.param("using System.\n        Linq;", id="line-break"),
        pytest.param("using static System.Linq.Enumerable;", id="static"),
        pytest.param("using Enumerable = System.Linq.Enumerable;", id="alias"),
        pytest.param("using System.Linq.Expressions;", id="expressions"),
        pytest.param("global/*c*/using/*c*/System/*c*/./*c*/Linq;", id="comments"),
    ],
)
def test_linq_directive_is_reported(directive: str) -> None:
    violations = gate.analyze_source("Runtime/New.cs", wrap(directive))
    assert [violation.line for violation in violations] == [3]


def test_alias_qualified_import_is_reported() -> None:
    source = "namespace Probe\n{\n    using S = global::System;\n    using S::Linq;\n}\n"
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [4]


def test_alias_chain_is_reported() -> None:
    source = (
        "namespace Probe\n{\n"
        "    using S = global::System;\n"
        "    using T = S::Linq;\n"
        "    using static T::Enumerable;\n"
        "}\n"
    )
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [5]


def test_simple_alias_of_an_alias_is_reported() -> None:
    source = (
        "namespace Probe\n{\n"
        "    using S = global::System;\n"
        "    using T = S;\n"
        "    using T::Linq;\n"
        "}\n"
    )
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [5]


def test_dotted_alias_import_is_reported() -> None:
    source = "namespace Probe\n{\n    using S = global::System;\n    using S.Linq;\n}\n"
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [4]


def test_dotted_alias_target_is_resolved() -> None:
    source = (
        "namespace Probe\n{\n"
        "    using S = global::System;\n"
        "    using L = S.Linq;\n"
        "    using L::Enumerable;\n"
        "}\n"
    )
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [5]


def test_alias_target_may_contain_whitespace() -> None:
    source = "namespace Probe\n{\n    using S = global :: System;\n    using S::Linq;\n}\n"
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [4]


def test_alias_qualified_import_to_another_namespace_is_accepted() -> None:
    source = "namespace Probe\n{\n    using S = global::System;\n    using S::Collections;\n}\n"
    assert gate.analyze_source("Runtime/New.cs", source) == []


def test_unicode_line_terminator_does_not_hide_the_directive() -> None:
    source = "namespace Probe\n{\n    // note\u2028using System.Linq;\n}\n"
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [4]


def test_conditional_compilation_does_not_hide_the_directive() -> None:
    source = "namespace Probe\n{\n#if DEBUG\n    using System.Linq;\n#endif\n}\n"
    assert [violation.line for violation in gate.analyze_source("Runtime/New.cs", source)] == [4]


@pytest.mark.parametrize(
    "statement",
    [
        pytest.param("using System.Collections.Generic;", id="other-namespace"),
        pytest.param("using System.LinqSomething;", id="longer-namespace"),
        pytest.param("using System.Linqé;", id="unicode-suffix"),
        pytest.param("using System.Linq\u0301;", id="combining-suffix"),
        pytest.param("// using System.Linq;", id="line-comment"),
        pytest.param("/* using System.Linq; */", id="block-comment"),
        pytest.param("/// <summary>using System.Linq;</summary>", id="doc-comment"),
    ],
)
def test_comments_and_other_imports_are_accepted(statement: str) -> None:
    assert gate.analyze_source("Runtime/New.cs", wrap(statement)) == []


@pytest.mark.parametrize(
    "statement",
    [
        pytest.param('string text = "using System.Linq;";', id="string-literal"),
        pytest.param('string text = @"using System.Linq;";', id="verbatim-string"),
        pytest.param('string text = """using System.Linq;""";', id="raw-string"),
        pytest.param(
            "using (var stream = new System.IO.MemoryStream()) { }",
            id="using-statement",
        ),
    ],
)
def test_literals_and_disposal_statements_are_accepted(statement: str) -> None:
    assert gate.analyze_source("Runtime/New.cs", body(statement)) == []


def test_planted_violation_is_red(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Editor/Planted.cs")
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 1
    error = capsys.readouterr().err
    assert "Editor/Planted.cs:3:" in error
    assert "System.Linq is banned in production code" in error


@pytest.mark.parametrize(
    "relative",
    ["Tests/Editor/Fixture.cs", "Samples~/Fixture.cs"],
    ids=["tests", "samples"],
)
def test_exempt_trees_are_out_of_scope(tmp_path: Path, relative: str) -> None:
    production_tree(tmp_path)
    plant(tmp_path, relative)
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 0


def test_ignore_allowlist_isolates_fixture_trees(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch
) -> None:
    production_tree(tmp_path)
    monkeypatch.setattr(
        gate, "ALLOWLIST", {"Runtime/Missing.cs": gate.Allowance(1, "fixture reason")}
    )
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 0


def allow(monkeypatch: pytest.MonkeyPatch, count: int = 1) -> None:
    monkeypatch.setattr(
        gate,
        "ALLOWLIST",
        {"Runtime/Allowed.cs": gate.Allowance(count, "fixture reason")},
    )


def test_allowlisted_import_is_accepted(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Allowed.cs")
    allow(monkeypatch)
    assert gate.main(["--root", str(tmp_path)]) == 0


def test_removing_the_file_from_the_allowlist_reports_it(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Allowed.cs")
    allow(monkeypatch)
    assert gate.main(["--root", str(tmp_path)]) == 0
    monkeypatch.setattr(gate, "ALLOWLIST", {})
    assert gate.main(["--root", str(tmp_path)]) == 1
    assert "Runtime/Allowed.cs:3:" in capsys.readouterr().err


def test_second_directive_on_allowlisted_file_is_red(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    (tmp_path / "Runtime" / "Allowed.cs").write_text(
        "namespace Probe\n{\n    using System.Linq;\n    using System.Linq;\n}\n",
        encoding="utf-8",
    )
    allow(monkeypatch)
    assert gate.main(["--root", str(tmp_path)]) == 1
    error = capsys.readouterr().err
    assert "Runtime/Allowed.cs:3:" in error
    assert "Runtime/Allowed.cs:4:" in error
    assert "(1 System.Linq import(s) allowlisted in this file)" in error


@pytest.mark.parametrize("remaining", [0, 1], ids=["removed", "one-of-two"])
def test_stale_allowlist_count_is_red(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, remaining: int
) -> None:
    production_tree(tmp_path)
    if remaining:
        plant(tmp_path, "Runtime/Allowed.cs")
    allow(monkeypatch, count=2)
    assert gate.main(["--root", str(tmp_path)]) == 1


def test_empty_corpus_fails(tmp_path: Path) -> None:
    (tmp_path / "Runtime").mkdir()
    (tmp_path / "Editor").mkdir()
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 1


@pytest.mark.parametrize(
    ("directive", "expected"),
    [
        pytest.param("using System.Linq;", 1, id="linq-red"),
        pytest.param("using System.Collections.Generic;", 0, id="loop-green"),
    ],
)
def test_command_line_reports_through_its_exit_code(
    tmp_path: Path, directive: str, expected: int
) -> None:
    production_tree(tmp_path)
    (tmp_path / "Runtime" / "Probe.cs").write_text(wrap(directive), encoding="utf-8")
    result = subprocess.run(
        [
            sys.executable,
            str(ROOT / "scripts/lint_linq.py"),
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
    if expected:
        assert "Runtime/Probe.cs:3:" in result.stderr


@pytest.mark.parametrize(
    "directive",
    [
        pytest.param("using System.@Linq;", id="verbatim-marker"),
        pytest.param("using System.\\u004Cinq;", id="lowercase-escape"),
        pytest.param("using System.\\U0000004Cinq;", id="uppercase-escape"),
        pytest.param("using System.L\\u0069nq;", id="escape-inside-name"),
        pytest.param("using System.Lin\\u0071;", id="escape-at-end"),
        pytest.param("using System.L\\u200Dinq;", id="escaped-format-character"),
        pytest.param("using System.L\u200dinq;", id="literal-format-character"),
        pytest.param("using É = System.Linq.Enumerable;", id="unicode-alias"),
        pytest.param("using System.\\u00A0Linq;", id="escaped-space"),
        pytest.param("using static System.@Linq.Enumerable;", id="verbatim-static"),
    ],
)
def test_escaped_and_verbatim_directives_are_reported(directive: str) -> None:
    assert [
        violation.line for violation in gate.analyze_source("Runtime/New.cs", wrap(directive))
    ] == [3]


def test_second_escaped_directive_on_allowlisted_file_is_red(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    (tmp_path / "Runtime" / "Allowed.cs").write_text(
        "namespace Probe\n{\n    using System.Linq;\n    using System.@Linq;\n}\n",
        encoding="utf-8",
    )
    allow(monkeypatch)
    assert gate.main(["--root", str(tmp_path)]) == 1
    assert "Runtime/Allowed.cs:4:" in capsys.readouterr().err


def test_descendant_namespace_is_not_the_allowlisted_one(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Allowed.cs", "using System.Linq.Expressions.Interpreter;")
    monkeypatch.setattr(
        gate,
        "ALLOWLIST",
        {
            "Runtime/Allowed.cs": gate.Allowance(
                1, "fixture reason", namespace="System.Linq.Expressions"
            )
        },
    )
    assert gate.main(["--root", str(tmp_path)]) == 1
    assert "System.Linq.Expressions.Interpreter" in capsys.readouterr().err


def test_allowlisted_namespace_swap_is_red(
    tmp_path: Path, monkeypatch: pytest.MonkeyPatch, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Allowed.cs", "using System.Linq;")
    monkeypatch.setattr(
        gate,
        "ALLOWLIST",
        {
            "Runtime/Allowed.cs": gate.Allowance(
                1, "fixture reason", namespace="System.Linq.Expressions"
            )
        },
    )
    assert gate.main(["--root", str(tmp_path)]) == 1
    error = capsys.readouterr().err
    assert "Runtime/Allowed.cs:3:" in error
    assert "System.Linq is banned in production code" in error


def test_test_support_subtree_is_exempt(tmp_path: Path) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/TestSupport/Probe.cs")
    assert gate.main(["--root", str(tmp_path), "--ignore-allowlist"]) == 0


def test_repository_is_green() -> None:
    assert gate.main([]) == 0


def test_allowlist_entries_carry_reasons_counts_real_paths_and_namespaces() -> None:
    assert all(entry.reason.strip() and entry.count > 0 for entry in gate.ALLOWLIST.values())
    assert all(
        relative.startswith(("Runtime/", "Editor/")) and (ROOT / relative).is_file()
        for relative in gate.ALLOWLIST
    )
    assert all(
        entry.namespace in {"System.Linq", "System.Linq.Expressions"}
        for entry in gate.ALLOWLIST.values()
    )
    assert (
        gate.ALLOWLIST["Runtime/Core/Helper/ReflectionHelpers.cs"].namespace
        == "System.Linq.Expressions"
    )
