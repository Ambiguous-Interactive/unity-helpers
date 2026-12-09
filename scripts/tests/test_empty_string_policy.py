"""Controls for the production empty-string policy gate (#867)."""

from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))

import lint_empty_string_policy as gate  # noqa: E402 - path setup is above.


def wrap(statement: str) -> str:
    return "class C\n{\n    void M()\n    {\n        " + statement + "\n    }\n}\n"


def plant(
    root: Path, relative: str, statement: str = "if (string.IsNullOrEmpty(value)) return;"
) -> None:
    target = root / relative
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(wrap(statement), encoding="utf-8")


def production_tree(root: Path) -> None:
    for folder in ("Runtime", "Editor"):
        (root / folder).mkdir()
    plant(root, "Runtime/Clean.cs", "if (string.IsNullOrWhiteSpace(value)) return;")


def write_manifest(root: Path, entries: object) -> Path:
    target = root / "manifest.json"
    target.write_text(json.dumps(entries), encoding="utf-8")
    return target


def entry(
    path: str, sites: tuple[str, ...] = ("value",), category: str = "identifier"
) -> dict[str, object]:
    return {"path": path, "sites": list(sites), "category": category, "reason": "test contract"}


def run(root: Path, manifest: Path, *extra: str) -> int:
    return gate.main(["--root", str(root), "--manifest", str(manifest), *extra])


def test_new_unclassified_site_is_red(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Unclassified.cs")
    manifest = write_manifest(tmp_path, [])
    assert run(tmp_path, manifest) == 1
    error = capsys.readouterr().err
    assert "Runtime/Unclassified.cs: expected 0 site(s) [] found 1 [value]" in error
    assert "add an entry to scripts/empty_string_policy.json" in error


def test_site_set_mismatch_is_red(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Counted.cs")
    manifest = write_manifest(tmp_path, [entry("Runtime/Counted.cs", ("value", "other"))])
    assert run(tmp_path, manifest) == 1
    assert "Runtime/Counted.cs: expected 2 site(s) [value, other] found 1 [value]" in (
        capsys.readouterr().err
    )


def test_same_count_site_swap_is_red(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Swapped.cs", "if (string.IsNullOrEmpty(humanName)) return;")
    manifest = write_manifest(tmp_path, [entry("Runtime/Swapped.cs", ("oldName",))])
    assert run(tmp_path, manifest) == 1
    error = capsys.readouterr().err
    assert "Runtime/Swapped.cs: expected 1 site(s) [oldName] found 1 [humanName]" in error


@pytest.mark.parametrize("planted", [False, True], ids=["file-missing", "file-without-site"])
def test_stale_entry_is_red(
    tmp_path: Path, planted: bool, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    if planted:
        plant(tmp_path, "Runtime/Stale.cs", "if (string.IsNullOrWhiteSpace(value)) return;")
    manifest = write_manifest(tmp_path, [entry("Runtime/Stale.cs")])
    assert run(tmp_path, manifest) == 1
    error = capsys.readouterr().err
    assert "Runtime/Stale.cs: expected 1 site(s) [value] found 0" in error
    assert "stale" in error


def test_duplicate_manifest_path_is_red(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    production_tree(tmp_path)
    manifest = write_manifest(tmp_path, [entry("Runtime/Clean.cs"), entry("Runtime/Clean.cs")])
    assert run(tmp_path, manifest) == 1
    assert "duplicate path: Runtime/Clean.cs" in capsys.readouterr().err


def test_two_calls_on_one_line_are_two_sites(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    plant(
        tmp_path,
        "Runtime/Pair.cs",
        "if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right)) return;",
    )
    manifest = write_manifest(tmp_path, [entry("Runtime/Pair.cs", ("left", "right"))])
    assert run(tmp_path, manifest, "--verbose") == 0
    output = capsys.readouterr().out
    assert "2 guard(s) across 1 production file(s)" in output


def test_comments_and_string_literals_do_not_count() -> None:
    source = wrap(
        "// string.IsNullOrEmpty(value)\n"
        "        /* string.IsNullOrEmpty(value) */\n"
        '        string text = "string.IsNullOrEmpty(value)";\n'
        '        string verbatim = @"string.IsNullOrEmpty(value)";\n'
        "        if (string.IsNullOrWhiteSpace(value)) return;"
    )
    assert gate.count_sites(source) == 0


def test_guard_inside_an_interpolation_hole_is_counted() -> None:
    source = wrap('string text = $"{(string.IsNullOrEmpty(value) ? "empty" : "set")}";')
    assert gate.collect_sites(source) == ["value"]


def test_literal_text_around_a_hole_stays_masked() -> None:
    source = wrap('string text = $"string.IsNullOrEmpty(fake) {value}";')
    assert gate.count_sites(source) == 0


@pytest.mark.parametrize(
    "statement",
    [
        pytest.param('string text = $"literal {value} text";', id="plain-hole"),
        pytest.param('string text = $@"literal {value} text";', id="verbatim-hole"),
        pytest.param(
            'string text = $"{(flag ? "string.IsNullOrEmpty(fake)" : "")}";', id="nested-quote"
        ),
        pytest.param('string text = $"{{ string.IsNullOrEmpty(fake) }}";', id="escaped-braces"),
        pytest.param('string text = $@"{{ string.IsNullOrEmpty(fake) }}";', id="verbatim-braces"),
        pytest.param(
            'string text = @$"{{ string.IsNullOrEmpty(fake) }}";', id="verbatim-braces-at"
        ),
        pytest.param('string text = $$"""literal {{value}}""";', id="multi-dollar-raw"),
        pytest.param('string text = $"{number:string.IsNullOrEmpty(fake)}";', id="format-text"),
        pytest.param(
            'string text = $"{number,10:string.IsNullOrEmpty(fake)}";', id="aligned-format"
        ),
        pytest.param(
            'string text = $"{maybeNull ?? fallback:string.IsNullOrEmpty(fake)}";',
            id="format-after-coalesce",
        ),
        pytest.param(
            'string text = $"{(flag ? 1 : 2):string.IsNullOrEmpty(fake)}";',
            id="format-after-ternary",
        ),
    ],
)
def test_interpolation_forms_without_a_guard_report_nothing(statement: str) -> None:
    assert gate.count_sites(wrap(statement)) == 0


@pytest.mark.parametrize(
    "statement",
    [
        pytest.param(
            'string text = $@"{(string.IsNullOrEmpty(value) ? "e" : "s")}";', id="verbatim"
        ),
        pytest.param('string text = $"""{(string.IsNullOrEmpty(value) ? "e" : "s")}""";', id="raw"),
        pytest.param(
            'string text = @$"\\{(string.IsNullOrEmpty(value) ? "e" : "s")}";',
            id="verbatim-escaped-brace",
        ),
        pytest.param(
            'string text = $@"""{string.IsNullOrEmpty(value)}""";',
            id="verbatim-leading-quote",
        ),
        pytest.param(
            'string text = $$"""{{(string.IsNullOrEmpty(value) ? "e" : "s")}}""";',
            id="raw-two-dollar",
        ),
        pytest.param(
            'string text = $$$"""{{{(string.IsNullOrEmpty(value) ? "e" : "s")}}}""";',
            id="raw-three-dollar",
        ),
        pytest.param(
            'string text = $$"""{{(flag ? $"{(string.IsNullOrEmpty(value) ? "e" : "s")}" : "")}}""";',
            id="raw-two-dollar-nested-interpolation",
        ),
        pytest.param(
            'string text = $$"""{{(new { A = string.IsNullOrEmpty(value) }).A ? "e" : "s"}}""";',
            id="raw-two-dollar-object-initializer",
        ),
        pytest.param(
            'string text = $"{flag ? "a" : string.IsNullOrEmpty(value) ? "e" : "s"}";',
            id="conditional-colon",
        ),
        pytest.param(
            'string text = $"{(maybeNull ?? fallback) == null ? string.IsNullOrEmpty(value) : false}";',
            id="coalesce-conditional",
        ),
        pytest.param(
            'string text = $"""{string.Concat($"{value}", string.IsNullOrEmpty(value))}""";',
            id="raw-nested-interpolation-argument",
        ),
    ],
)
def test_guard_inside_an_interpolation_hole_of_every_form_is_counted(statement: str) -> None:
    assert gate.collect_sites(wrap(statement)) == ["value"]


@pytest.mark.parametrize(
    ("statement", "argument"),
    [
        pytest.param(
            'string text = $"""{(string.IsNullOrEmpty("}") ? "e" : "s")}""";',
            '"}"',
            id="raw-closing-brace-in-string",
        ),
        pytest.param(
            'string text = $$"""{{(string.IsNullOrEmpty("}") ? "e" : "s")}}""";',
            '"}"',
            id="raw-two-dollar-closing-brace-in-string",
        ),
        pytest.param(
            'string text = $$"""{{(string.IsNullOrEmpty("{{{") ? "e" : "s")}}""";',
            '"{{{"',
            id="raw-two-dollar-open-brace-in-string",
        ),
    ],
)
def test_a_brace_in_a_nested_string_does_not_end_the_hole(statement: str, argument: str) -> None:
    assert gate.collect_sites(wrap(statement)) == [argument]


def test_guard_inside_a_nested_hole_is_counted_once() -> None:
    source = wrap('string text = $"{(a ? $"{(string.IsNullOrEmpty(value) ? "e" : "s")}" : "")}";')
    assert gate.collect_sites(source) == ["value"]


def test_guard_inside_a_raw_hole_keeps_its_argument() -> None:
    sites = gate.collect_sites(
        wrap(
            'string text = $"""{(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("N")) '
            '? "e" : "s")}""";'
        )
    )
    assert sites == ['Environment.GetEnvironmentVariable("N")']


def test_unclassified_guard_inside_a_hole_fails_the_command(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    production_tree(tmp_path)
    plant(
        tmp_path,
        "Runtime/Hole.cs",
        'string text = $"{(string.IsNullOrEmpty(value) ? "empty" : "set")}";',
    )
    manifest = write_manifest(tmp_path, [])
    assert run(tmp_path, manifest) == 1
    assert "Runtime/Hole.cs: expected 0 site(s) [] found 1 [value]" in capsys.readouterr().err


def test_a_real_site_beside_noise_is_counted(tmp_path: Path) -> None:
    production_tree(tmp_path)
    plant(
        tmp_path,
        "Runtime/Mixed.cs",
        "// string.IsNullOrEmpty(value)\n"
        '        string text = "string.IsNullOrEmpty(value)";\n'
        "        if (string.IsNullOrEmpty(value)) return;",
    )
    manifest = write_manifest(tmp_path, [entry("Runtime/Mixed.cs")])
    assert run(tmp_path, manifest) == 0


@pytest.mark.parametrize(
    "guard",
    [
        pytest.param("string.IsNullOrEmpty(value)", id="keyword"),
        pytest.param("String.IsNullOrEmpty(value)", id="type-name"),
        pytest.param("System.String.IsNullOrEmpty(value)", id="qualified"),
        pytest.param("global::System.String.IsNullOrEmpty(value)", id="global-qualified"),
        pytest.param("string . IsNullOrEmpty(value)", id="spaced-dot"),
        pytest.param("@string.IsNullOrEmpty(value)", id="escaped-identifier"),
        pytest.param("!string.IsNullOrEmpty(value)", id="negated"),
    ],
)
def test_qualifier_spellings_are_counted(guard: str) -> None:
    assert gate.count_sites(wrap(f"if ({guard}) return;")) == 1


def test_extension_method_calls_are_outside_the_policy() -> None:
    assert gate.count_sites(wrap("if (text.IsNullOrEmpty()) return;")) == 0


def test_string_alias_is_counted() -> None:
    source = (
        "using Text = System.String;\n"
        "class C\n{\n    void M()\n    {\n        if (Text.IsNullOrEmpty(value)) return;\n    }\n}\n"
    )
    assert gate.count_sites(source) == 1


def test_guarded_argument_keeps_its_literals() -> None:
    sites = gate.collect_sites(
        wrap('if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NAME"))) return;')
    )
    assert sites == ['Environment.GetEnvironmentVariable("NAME")']


def test_escaped_string_alias_is_counted() -> None:
    source = (
        "using @Text = System.String;\n"
        "class C\n{\n    void M()\n    {\n        if (@Text.IsNullOrEmpty(value)) return;\n    }\n}\n"
    )
    assert gate.count_sites(source) == 1


def test_alias_named_string_is_counted_once() -> None:
    source = (
        "using String = System.String;\n"
        "class C\n{\n    void M()\n    {\n        if (String.IsNullOrEmpty(value)) return;\n    }\n}\n"
    )
    assert gate.count_sites(source) == 1


def test_only_test_support_files_is_an_empty_corpus(tmp_path: Path) -> None:
    (tmp_path / "Runtime").mkdir()
    (tmp_path / "Editor").mkdir()
    plant(tmp_path, "Runtime/TestSupport/Probe.cs")
    manifest = write_manifest(tmp_path, [])
    assert run(tmp_path, manifest) == 1


def test_test_support_subtree_is_out_of_scope(tmp_path: Path) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/TestSupport/Probe.cs")
    manifest = write_manifest(tmp_path, [])
    assert run(tmp_path, manifest) == 0


def test_tests_and_samples_are_out_of_scope(tmp_path: Path) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Tests/Editor/Fixture.cs")
    plant(tmp_path, "Samples~/Fixture.cs")
    manifest = write_manifest(tmp_path, [])
    assert run(tmp_path, manifest) == 0


def test_empty_corpus_fails(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    (tmp_path / "Runtime").mkdir()
    (tmp_path / "Editor").mkdir()
    manifest = write_manifest(tmp_path, [])
    assert run(tmp_path, manifest) == 1
    assert "no C# files" in capsys.readouterr().err


@pytest.mark.parametrize(
    ("manifest_text", "message"),
    [
        pytest.param("{", "Cannot read", id="invalid-json"),
        pytest.param("{}", "must be a JSON array", id="not-an-array"),
        pytest.param("[[]]", "is not an object", id="not-an-object"),
        pytest.param(
            '[{"sites": ["value"], "category": "identifier", "reason": "x"}]',
            "has no path",
            id="no-path",
        ),
        pytest.param(
            '[{"path": "Tests/Fixture.cs", "sites": ["value"], "category": "identifier", "reason": "x"}]',
            "outside Runtime/ or Editor/",
            id="outside-scope",
        ),
        pytest.param(
            '[{"path": "Runtime/A.cs", "sites": [], "category": "identifier", "reason": "x"}]',
            "non-empty sites list",
            id="empty-sites",
        ),
        pytest.param(
            '[{"path": "Runtime/A.cs", "sites": [""], "category": "identifier", "reason": "x"}]',
            "has an empty site",
            id="empty-site",
        ),
        pytest.param(
            '[{"path": "Runtime/A.cs", "sites": ["value"], "category": "other", "reason": "x"}]',
            "known category",
            id="unknown-category",
        ),
        pytest.param(
            '[{"path": "Runtime/A.cs", "sites": ["value"], "category": "identifier", "reason": " "}]',
            "needs a reason",
            id="blank-reason",
        ),
    ],
)
def test_malformed_manifest_is_red(
    tmp_path: Path,
    manifest_text: str,
    message: str,
    capsys: pytest.CaptureFixture[str],
) -> None:
    production_tree(tmp_path)
    manifest_path = tmp_path / "manifest.json"
    manifest_path.write_text(manifest_text, encoding="utf-8")
    assert run(tmp_path, manifest_path) == 1
    assert message in capsys.readouterr().err


@pytest.mark.parametrize(
    ("classified", "expected"),
    [
        pytest.param(False, 1, id="unclassified-red"),
        pytest.param(True, 0, id="classified-green"),
    ],
)
def test_command_line_reports_through_its_exit_code(
    tmp_path: Path, classified: bool, expected: int
) -> None:
    production_tree(tmp_path)
    plant(tmp_path, "Runtime/Guard.cs")
    manifest = write_manifest(tmp_path, [entry("Runtime/Guard.cs")] if classified else [])
    result = subprocess.run(
        [
            sys.executable,
            str(ROOT / "scripts/lint_empty_string_policy.py"),
            "--root",
            str(tmp_path),
            "--manifest",
            str(manifest),
        ],
        capture_output=True,
        text=True,
        check=False,
        timeout=60,
    )
    assert result.returncode == expected, result.stdout + result.stderr


def test_repository_is_green() -> None:
    assert gate.main([]) == 0


def test_manifest_entries_are_unique_classified_and_reasoned() -> None:
    entries = gate.read_manifest(gate.MANIFEST_PATH)
    paths = [entry.path for entry in entries]
    assert paths == sorted(paths)
    assert len(paths) == len(set(paths))
    assert all(entry.sites for entry in entries)
    assert all(entry.category in gate.CATEGORIES for entry in entries)
    assert all(entry.reason and entry.reason == entry.reason.strip() for entry in entries)


def test_manifest_matches_the_current_tree_once() -> None:
    scanned, _ = gate.scan(ROOT)
    entries = {entry.path: sorted(entry.sites) for entry in gate.read_manifest(gate.MANIFEST_PATH)}
    assert {path: sorted(sites) for path, sites in scanned.items()} == entries
