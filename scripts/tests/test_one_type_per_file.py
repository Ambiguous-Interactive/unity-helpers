"""Controls for the one-type-per-file gate and its frozen legacy baseline (#865)."""

from __future__ import annotations

import json
import shutil
import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))

import lint_one_type_per_file as gate  # noqa: E402 - path setup is above.

LINTER = "scripts/lint_one_type_per_file.py"


def test_linter_source_is_named() -> None:
    assert (ROOT / LINTER).is_file()


def write(repository: Path, relative: str, source: str) -> Path:
    path = repository / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(source, encoding="utf-8")
    return path


def run(repository: Path, baseline: Path, *extra: str) -> int:
    return gate.main(["--repo-root", str(repository), "--baseline", str(baseline), *extra])


def empty_baseline(path: Path) -> None:
    path.write_text('{"violations": []}\n', encoding="utf-8")


def test_single_top_level_type_passes(tmp_path: Path) -> None:
    write(tmp_path, "Runtime/A.cs", "namespace N\n{\n    internal sealed class A { }\n}\n")
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    assert run(tmp_path, baseline) == 0
    assert json.loads(baseline.read_text(encoding="utf-8"))["violations"] == []


def test_second_top_level_type_fails(tmp_path: Path, capsys: pytest.CaptureFixture[str]) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class A { }\ninternal enum B { None }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    output = capsys.readouterr().out
    assert "UNH014" in output
    assert "'B' must be in its own file" in output


@pytest.mark.parametrize("access", ["public", "internal", "protected", "private protected"])
def test_non_private_nested_type_fails(
    tmp_path: Path, access: str, capsys: pytest.CaptureFixture[str]
) -> None:
    write(
        tmp_path,
        "Runtime/A.cs",
        f"internal class A {{ {access} class Nested {{ }} }}\n",
    )
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    output = capsys.readouterr().out
    assert "Nested" in output
    assert "is not private" in output


@pytest.mark.parametrize(
    "nested",
    [
        "private class Nested { }",
        "class Nested { }",
        "private struct Nested { }",
        "private interface Nested { }",
        "private enum Nested { None }",
    ],
)
def test_private_or_default_nested_type_passes(tmp_path: Path, nested: str) -> None:
    write(tmp_path, "Runtime/A.cs", f"internal class A {{ {nested} }}\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 0


def test_noise_and_generic_constraints_do_not_declare_types(tmp_path: Path) -> None:
    source = """
// class Commented { }
/* interface Blocked { } */
internal class A<T>
    where T : class
{
    private const string Text = "public class Literal { }";
    private const string Raw = \"\"\"
public enum RawLiteral { None }
\"\"\";
}
"""
    write(tmp_path, "Runtime/A.cs", source)
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 0


def test_multiline_and_attributed_declarations_are_found(tmp_path: Path) -> None:
    source = """
[System.Obsolete("x")]
internal
class A
{
    [System.Obsolete(new object[] { 1, 2 })]
    public
    class Nested { }
}
"""
    write(tmp_path, "Runtime/A.cs", source)
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1


def test_partial_types_in_separate_files_pass(tmp_path: Path) -> None:
    write(tmp_path, "Runtime/A.cs", "internal partial class A { }\n")
    write(tmp_path, "Runtime/A.Extra.cs", "internal partial class A { }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 0


def test_records_and_same_line_declarations_are_detected(tmp_path: Path) -> None:
    write(
        tmp_path,
        "Runtime/A.cs",
        "internal record A(int Value) { }\ninternal record struct B(int Value);\n",
    )
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1


def test_baseline_freezes_existing_but_rejects_a_new_violation(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class A { }\ninternal class Frozen { }\n")
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    assert run(tmp_path, baseline) == 0
    write(tmp_path, "Runtime/B.cs", "internal class B { }\ninternal class Fresh { }\n")
    assert run(tmp_path, baseline) == 1
    output = capsys.readouterr().out
    assert "Fresh" in output
    assert "A.cs" not in output


def test_stale_baseline_entry_fails_until_it_is_updated(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    path = write(tmp_path, "Runtime/A.cs", "internal class A { }\ninternal class Gone { }\n")
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    path.write_text("internal class A { }\n", encoding="utf-8")
    assert run(tmp_path, baseline) == 1
    output = capsys.readouterr().out
    assert "no longer exists" in output
    assert "Gone" in output
    assert run(tmp_path, baseline, "--update-baseline") == 0
    assert run(tmp_path, baseline) == 0


def test_update_baseline_records_counts_and_scope(tmp_path: Path) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class A { }\ninternal class B { }\n")
    write(tmp_path, "Editor/C.cs", "internal class C { }\ninternal class D { }\n")
    write(tmp_path, "Runtime/Utils/SevenZip/Vendor.cs", "class V { }\nclass W { }\n")
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    payload = json.loads(baseline.read_text(encoding="utf-8"))
    assert payload["checkedFiles"] == 2
    assert payload["counts"] == {"Editor": 1, "Runtime": 1}
    assert len(payload["violations"]) == 2
    assert all("SevenZip" not in entry["path"] for entry in payload["violations"])


def test_missing_or_malformed_baseline_fails(tmp_path: Path) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class A { }\n")
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline) == 1
    baseline.write_text("{", encoding="utf-8")
    assert run(tmp_path, baseline) == 1
    baseline.write_text('{"violations": [{"path": 1}]}', encoding="utf-8")
    assert run(tmp_path, baseline) == 1


def test_empty_scan_cannot_pass(tmp_path: Path) -> None:
    (tmp_path / "Runtime").mkdir()
    assert run(tmp_path, tmp_path / "baseline.json", "--update-baseline") == 1


def test_staged_selection_checks_the_index_and_ignores_stale_entries(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    git = shutil.which("git")
    assert git is not None
    subprocess.run([git, "-C", str(tmp_path), "init", "-q"], check=True, capture_output=True)
    subprocess.run(
        [git, "-C", str(tmp_path), "config", "user.name", "One Type Fixture"],
        check=True,
        capture_output=True,
    )
    subprocess.run(
        [git, "-C", str(tmp_path), "config", "user.email", "fixture@example.invalid"],
        check=True,
        capture_output=True,
    )
    path = write(tmp_path, "Runtime/A.cs", "internal class A { }\ninternal class Frozen { }\n")
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    subprocess.run([git, "-C", str(tmp_path), "add", "Runtime/A.cs"], check=True)
    subprocess.run(
        [git, "-C", str(tmp_path), "commit", "-qm", "fixture"],
        check=True,
        capture_output=True,
    )
    path.write_text("internal class A { }\n", encoding="utf-8")
    subprocess.run([git, "-C", str(tmp_path), "add", "Runtime/A.cs"], check=True)
    assert run(tmp_path, baseline, "--staged-only") == 0
    write(tmp_path, "Runtime/B.cs", "internal class B { }\ninternal class Fresh { }\n")
    subprocess.run([git, "-C", str(tmp_path), "add", "Runtime/B.cs"], check=True)
    assert run(tmp_path, baseline, "--staged-only") == 1
    output = capsys.readouterr().out
    assert "Fresh" in output


def test_duplicate_baseline_keys_track_occurrences(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    path = write(
        tmp_path,
        "Runtime/A.cs",
        "internal class A { }\ninternal class Partial { }\ninternal class Partial { }\n",
    )
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    payload = json.loads(baseline.read_text(encoding="utf-8"))
    assert len(payload["violations"]) == 2
    assert run(tmp_path, baseline) == 0
    path.write_text("internal class A { }\ninternal class Partial { }\n", encoding="utf-8")
    assert run(tmp_path, baseline) == 1
    assert "no longer exists" in capsys.readouterr().out


def test_update_baseline_rejects_staged_mode(tmp_path: Path) -> None:
    assert run(tmp_path, tmp_path / "baseline.json", "--staged-only", "--update-baseline") == 1


def test_interface_members_do_not_close_the_body_early(tmp_path: Path) -> None:
    source = """
internal interface I
{
    void M()
    {
        System.Console.WriteLine(1);
    }
}

internal class After { }
"""
    write(tmp_path, "Runtime/A.cs", source)
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1


def test_delegate_declarations_count_as_named_types(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    write(
        tmp_path,
        "Runtime/A.cs",
        "internal class First { }\n"
        "internal delegate T Generic<T>(T value) where T : class;\n"
        "internal delegate (int, int) Tuple(int value);\n"
        "internal delegate void Attributed([System.Obsolete(new int[] { 1 })] int value);\n",
    )
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    output = capsys.readouterr().out
    assert "'Generic'" in output
    assert "'Tuple'" in output
    assert "'Attributed'" in output


def test_anonymous_delegates_and_function_pointers_do_not_count(tmp_path: Path) -> None:
    source = """
internal class First
{
    private unsafe void M()
    {
        System.Action action = delegate { };
        System.Func<int, int> function = delegate (int value) { return value; };
        delegate*<void> pointer = null;
    }
}
"""
    write(tmp_path, "Runtime/A.cs", source)
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 0


@pytest.mark.parametrize("access", ["private", "public", "internal"])
def test_nested_delegate_accessibility(tmp_path: Path, access: str) -> None:
    write(
        tmp_path,
        "Runtime/A.cs",
        f"internal class First {{ {access} delegate void Callback(); }}\n",
    )
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == (0 if access == "private" else 1)


def test_escaped_keyword_identifier_counts_as_a_type(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    write(
        tmp_path,
        "Runtime/A.cs",
        "internal class First { }\ninternal class @class { }\n",
    )
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    assert "@class" in capsys.readouterr().out


def test_a_single_escaped_keyword_type_passes(tmp_path: Path) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class @class { }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 0


def test_interface_nested_type_is_implicitly_public(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    write(tmp_path, "Runtime/A.cs", "internal interface I { class Nested { } }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    assert "Nested" in capsys.readouterr().out


def test_private_nested_type_in_interface_passes(tmp_path: Path) -> None:
    write(tmp_path, "Runtime/A.cs", "internal interface I { private class Nested { } }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 0


def test_long_comment_does_not_hide_a_public_modifier(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    comment = "/*" + ("x" * 600) + "*/"
    write(tmp_path, "Runtime/A.cs", f"internal class A {{ public {comment} class Nested {{ }} }}\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    assert "Nested" in capsys.readouterr().out


def test_repository_baseline_totals_match_its_counts() -> None:
    payload = json.loads(gate.BASELINE_PATH.read_text(encoding="utf-8"))
    violations = payload["violations"]
    counts = payload["counts"]
    assert len(violations) == sum(counts.values())
    by_root = {
        root: sum(1 for entry in violations if entry["path"].split("/")[0] == root)
        for root in counts
    }
    assert by_root == counts


def test_escaped_name_without_whitespace_after_the_keyword(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class Existing { }\ninternal class@A { }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    assert "@A" in capsys.readouterr().out
    write(tmp_path, "Runtime/A.cs", "internal class@A { }\n")
    assert run(tmp_path, baseline) == 0


def test_contextual_keyword_type_name_is_detected(
    tmp_path: Path, capsys: pytest.CaptureFixture[str]
) -> None:
    write(tmp_path, "Runtime/A.cs", "internal class First { }\ninternal class record { }\n")
    baseline = tmp_path / "baseline.json"
    empty_baseline(baseline)
    assert run(tmp_path, baseline) == 1
    assert "'record'" in capsys.readouterr().out
    write(tmp_path, "Runtime/A.cs", "internal class record { }\n")
    assert run(tmp_path, baseline) == 0


def test_baseline_key_includes_the_declaring_type(tmp_path: Path) -> None:
    path = write(
        tmp_path,
        "Runtime/A.cs",
        "internal class HostA { public class Helper { } }\n",
    )
    baseline = tmp_path / "baseline.json"
    assert run(tmp_path, baseline, "--update-baseline") == 0
    payload = json.loads(baseline.read_text(encoding="utf-8"))
    assert payload["violations"][0]["container"] == "HostA"
    assert run(tmp_path, baseline) == 0
    path.write_text("internal class HostB { public class Helper { } }\n", encoding="utf-8")
    assert run(tmp_path, baseline) == 1
