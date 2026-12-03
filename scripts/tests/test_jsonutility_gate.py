"""Controls for the frozen production JsonUtility gate."""

from __future__ import annotations

import sys
from pathlib import Path
from typing import TYPE_CHECKING

if TYPE_CHECKING:
    import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))

import lint_jsonutility as gate  # noqa: E402 - path setup is above.

LINTER = ROOT / "scripts" / "lint_jsonutility.py"


def test_linter_source_is_named() -> None:
    assert LINTER.is_file()


def test_new_use_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/New.cs", "class C { void M() { JsonUtility.ToJson(this); } }"
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_editor_use_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Editor/New.cs",
        "class C { void M() { string json = EditorJsonUtility.ToJson(this); } }",
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_comment_and_string_mentions_are_ignored() -> None:
    source = """
// JsonUtility.ToJson is intentionally avoided here.
/* EditorJsonUtility.FromJsonOverwrite(before, this); */
class C
{
    const string Text = "JsonUtility";
}
"""
    assert gate.analyze_source("Runtime/Comment.cs", source) == []


def test_static_using_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Static.cs",
        "using static UnityEngine.JsonUtility;\nclass C { string M() { return ToJson(1); } }",
    )
    assert reasons == ["static using of JsonUtility hides the call site"]


def test_global_static_using_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Static.cs",
        "using static global::UnityEngine.JsonUtility;\nclass C { string M() { return ToJson(1); } }",
    )
    assert reasons == ["static using of JsonUtility hides the call site"]


def test_unity_editor_static_using_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Static.cs",
        "using static UnityEditor.EditorJsonUtility;\nclass C { string M() { return ToJson(1); } }",
    )
    assert reasons == ["static using of JsonUtility hides the call site"]


def test_global_alias_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Alias.cs",
        "using J = global::UnityEngine.JsonUtility;\nclass C { string M() { return J.ToJson(1); } }",
    )
    assert reasons == ["alias of JsonUtility hides the call site"]


def test_alias_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Alias.cs",
        "using J = UnityEngine.JsonUtility;\nclass C { string M() { return J.ToJson(1); } }",
    )
    assert reasons == ["alias of JsonUtility hides the call site"]


def test_baseline_file_allows_its_frozen_count(monkeypatch: pytest.MonkeyPatch) -> None:
    path = "Runtime/Legacy.cs"
    allowed = 2
    monkeypatch.setitem(gate.BASELINE, path, allowed)
    source = "\n".join(
        "class C { string M() { return JsonUtility.ToJson(this); } }" for _ in range(allowed)
    )
    assert gate.analyze_source(path, source) == []


def test_baseline_file_rejects_one_more_use(monkeypatch: pytest.MonkeyPatch) -> None:
    path = "Runtime/Legacy.cs"
    allowed = 2
    monkeypatch.setitem(gate.BASELINE, path, allowed)
    source = "\n".join(
        "class C { string M() { return JsonUtility.ToJson(this); } }" for _ in range(allowed + 1)
    )
    assert gate.analyze_source(path, source) == [f"{allowed + 1} use(s), frozen baseline {allowed}"]


def test_baseline_file_rejects_one_fewer_use(monkeypatch: pytest.MonkeyPatch) -> None:
    path = "Runtime/Legacy.cs"
    allowed = 2
    monkeypatch.setitem(gate.BASELINE, path, allowed)
    source = "\n".join(
        "class C { string M() { return JsonUtility.ToJson(this); } }" for _ in range(allowed - 1)
    )
    assert gate.analyze_source(path, source) == [f"{allowed - 1} use(s), frozen baseline {allowed}"]


def test_namespace_alias_static_using_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Static.cs",
        "using U = UnityEngine;\nusing static U.JsonUtility;\nclass C { string M() { return ToJson(1); } }",
    )
    assert reasons == ["static using of JsonUtility hides the call site"]


def test_unicode_escaped_identifier_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Unicode.cs",
        "class C { string M() { return UnityEngine.Json\\u0055tility.ToJson(this); } }",
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_interpolated_text_is_ignored() -> None:
    assert (
        gate.analyze_source(
            "Runtime/Text.cs",
            'class C { string M() { return $"JsonUtility is disabled"; } }',
        )
        == []
    )


def test_interpolated_string_expression_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{UnityEngine.JsonUtility.ToJson(this)}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_interpolation_hole_with_braced_string_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{M("}", UnityEngine.JsonUtility.ToJson(this))}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_interpolation_hole_with_verbatim_string_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{M(@"a } b", UnityEngine.JsonUtility.ToJson(this))}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_escaped_braces_in_interpolated_text_are_ignored() -> None:
    assert (
        gate.analyze_source(
            "Runtime/Text.cs", 'class C { string M() { return $"{{ JsonUtility }}"; } }'
        )
        == []
    )


def test_interpolated_string_in_comment_is_ignored() -> None:
    assert gate.analyze_source("Runtime/Comment.cs", '// $"JsonUtility"\nclass C { }') == []


def test_verbatim_static_using_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Static.cs",
        "using static UnityEngine.@JsonUtility;\nclass C { string M() { return ToJson(1); } }",
    )
    assert reasons == ["static using of JsonUtility hides the call site"]


def test_verbatim_alias_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Alias.cs",
        "using J = UnityEngine.@JsonUtility;\nclass C { string M() { return J.ToJson(1); } }",
    )
    assert reasons == ["alias of JsonUtility hides the call site"]


def test_verbatim_identifier_call_is_counted() -> None:
    reasons = gate.analyze_source(
        "Runtime/verbatim.cs",
        "class C { string M() { return UnityEngine.@JsonUtility.ToJson(this); } }",
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_raw_interpolated_string_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"""{JsonUtility.ToJson(this)}"""; } }',
    )
    assert reasons == ["raw interpolated string may hide a JsonUtility call"]


def test_interpolation_format_specifier_is_ignored() -> None:
    assert (
        gate.analyze_source(
            "Runtime/Interp.cs",
            'class C { string M() { return $"{value:JsonUtility}"; } }',
        )
        == []
    )


def test_string_mention_in_interpolation_hole_is_ignored() -> None:
    assert (
        gate.analyze_source(
            "Runtime/Interp.cs",
            'class C { string M() { return $"{M("JsonUtility.ToJson")}"; } }',
        )
        == []
    )


def test_nested_verbatim_interpolation_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{ $@"{UnityEngine.JsonUtility.ToJson(this)}" }"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_static_using_with_whitespace_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Static.cs",
        "using static UnityEngine . JsonUtility;\nclass C { string M() { return ToJson(1); } }",
    )
    assert reasons == ["static using of JsonUtility hides the call site"]


def test_raw_plain_string_is_ignored() -> None:
    assert (
        gate.analyze_source(
            "Runtime/Text.cs",
            'class C { const string Text = """JsonUtility.ToJson"""; }',
        )
        == []
    )


def test_unicode_alias_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Alias.cs",
        "using π = UnityEngine.JsonUtility;\nclass C { string M() { return π.ToJson(1); } }",
    )
    assert reasons == ["alias of JsonUtility hides the call site"]


def test_format_text_does_not_hide_a_following_call() -> None:
    reasons = gate.analyze_source(
        "Runtime/Format.cs",
        'class C { string M() { var text = $"{0://}"; return UnityEngine.JsonUtility.ToJson(this); } }',
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_zero_width_identifier_is_counted() -> None:
    reasons = gate.analyze_source(
        "Runtime/Unicode.cs",
        "class C { string M() { return UnityEngine.Json\\u200DUtility.ToJson(this); } }",
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_verbatim_backslash_in_interpolation_hole_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { var text = $"{string.Concat(@"\\", UnityEngine.JsonUtility.ToJson(this))}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_comment_in_interpolation_hole_does_not_hide_a_call() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{M(/* } */ UnityEngine.JsonUtility.ToJson(this))}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_call_like_format_text_is_ignored() -> None:
    assert (
        gate.analyze_source(
            "Runtime/Interp.cs",
            'class C { string M() { return $"{value:JsonUtility.ToJson}"; } }',
        )
        == []
    )


def test_verbatim_string_of_quotes_does_not_mask_following_code() -> None:
    reasons = gate.analyze_source(
        "Runtime/Text.cs",
        'class C { string M() { var quote = @""""; return UnityEngine.JsonUtility.ToJson(this); } }',
    )
    assert reasons == ["1 use(s), frozen baseline 0"]


def test_global_qualified_call_in_interpolation_hole_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{global::UnityEngine.JsonUtility.ToJson(this)}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_skipped_directories_are_relative_to_the_scan_root(tmp_path: Path) -> None:
    root = tmp_path / "obj" / "repo"
    runtime = root / "Runtime"
    runtime.mkdir(parents=True)
    source = runtime / "New.cs"
    source.write_text("class C { }", encoding="utf-8")
    assert gate.source_files(root) == [source]


def test_named_argument_in_interpolation_hole_is_rejected() -> None:
    reasons = gate.analyze_source(
        "Runtime/Interp.cs",
        'class C { string M() { return $"{Serialize(value: UnityEngine.JsonUtility.ToJson(this))}"; } }',
    )
    assert reasons == ["interpolated string may hide a JsonUtility call"]


def test_repository_matches_baseline() -> None:
    assert gate.scan(ROOT) == []
