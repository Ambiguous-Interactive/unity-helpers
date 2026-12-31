// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Tools
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Writes compiler-readable Unity Helpers analyzer policies without opening a window.</summary>
    /// <remarks>Writes repair legacy XML namespaces while preserving other rules and includes.</remarks>
    public static class AnalyzerPolicyAPI
    {
        public const string DefaultRulesetAssetPath = "Assets/Default.ruleset";

        internal static readonly AnalyzerPolicy[] Policies =
        {
            new(
                "WUH001",
                "Lookup factory allocation",
                "Reports method groups that allocate a delegate on every cache lookup."
            ),
            new(
                "WUH002",
                "Nested serialized collection",
                "Reports nested collections that Unity silently fails to serialize."
            ),
            new(
                "WUH003",
                "Unity object null propagation",
                "Reports CLR null propagation that misses destroyed Unity objects."
            ),
            new(
                "WUH004",
                "Unity object null assertion",
                "Reports NUnit null assertions that miss destroyed Unity objects."
            ),
            new(
                "WUH005",
                "UnityEngine.Random",
                "Reports global random state that isolated tests cannot replay."
            ),
            new(
                "WUH006",
                "Discarded effect handle",
                "Reports an EffectHandle that cannot later remove an infinite effect."
            ),
            new(
                "WUH007",
                "Discarded coroutine handle",
                "Reports a coroutine handle that cannot later stop its routine."
            ),
            new(
                "WUH008",
                "Untested Try out value",
                "Reports a Try-pattern out value read without testing success."
            ),
            new(
                "WUH009",
                "Teardown base-call order",
                "Reports teardown work that runs after its base teardown."
            ),
            new(
                "WUH010",
                "Dictionary indexer read",
                "Reports reads that throw when a key is absent. This policy is opt-in by default."
            ),
            new(
                "WUH011",
                "Comparer mutation after use",
                "Reports serialized comparer modes changed after collection construction."
            ),
            new(
                "WUH012",
                "Unchecked serialized row",
                "Reports a serialized row dereferenced without a null test."
            ),
            new(
                "WUH013",
                "Index-only counting loop",
                "Reports counting loops that can be allocation-free foreach loops. This policy is opt-in by default."
            ),
            new(
                "WUH014",
                "Assigning disposable struct",
                "Reports disposable structs whose Dispose mutates a copy."
            ),
            new(
                "WUH015",
                "Invalid Unity callback",
                "Reports Unity lifecycle methods whose signature prevents invocation."
            ),
            new(
                "WUH016",
                "Hidden Unity callback",
                "Reports Unity callbacks that hide an inherited callback."
            ),
            new(
                "WUH017",
                "GetComponent null comparison",
                "Reports GetComponent probes that allocate instead of using TryGetComponent."
            ),
            new(
                "WUH018",
                "Implicit string equality",
                "Reports string equality whose comparison policy is unstated. This policy is opt-in by default."
            ),
            new(
                "WUH019",
                "Repeated stable loop bound",
                "Reports counting loops that repeatedly read a stable size. This policy is opt-in by default."
            ),
            new(
                "WUH020",
                "Throwing collection retrieval",
                "Reports stack and queue retrievals that can use a compatible Try method."
            ),
            new(
                "WUH021",
                "Repeated size observations",
                "Reports repeated Count or Length observations when one snapshot is intended. This policy is opt-in by default."
            ),
            new(
                "WUH022",
                "Disposable value boxing",
                "Reports boxing conversions of disposable value types. Runtime copy safety remains required."
            ),
            new(
                "WUH023",
                "Public struct equality",
                "Reports public structs without IEquatable of themselves. This policy is opt-in by default."
            ),
            new(
                "WUH024",
                "Typed enum helpers",
                "Suggests typed flag checks and cached enum names where available. This policy is opt-in; cached names retain previously seen values."
            ),
            new(
                "WUH025",
                "Unsupported relational field",
                "Reports relational fields with unsupported declared types. Select Error to reject these declarations during compilation."
            ),
            new(
                "WUH026",
                "Boolean bitwise operators",
                "Reports bitwise operators on bool and bool? operands. Preserve required evaluations and nullable truth tables when replacing them."
            ),
            new(
                "WUH027",
                "Implicit caller names",
                "Reports explicit current-method names passed to CallerMemberName parameters when omission preserves overload selection."
            ),
            new(
                "WUH028",
                "Fresh pooled collection clears",
                "Reports an immediate Clear after a known Buffers rental. Collections are already empty; retain clears after use and custom-pool cleanup."
            ),
            new(
                "WUH029",
                "Member declaration order",
                "Reports member order and nested types before ordinary members. This policy is opt-in; review initializer and conditional-compilation dependencies before moving code."
            ),
            new(
                "WUH030",
                "Explicit string comparison and culture",
                "Reports string comparisons, searches and casing without an explicit comparison or culture policy. This policy is opt-in; preserve required culture-sensitive behavior."
            ),
            new(
                "WUH031",
                "Editor-only namespace import",
                "Reports a player-assembly import of a namespace whose types exist only while editor symbols are defined."
            ),
            new(
                "WUH032",
                "System.Linq namespace import",
                "Reports a System.Linq import after resolving aliases in their lexical scope. This policy is opt-in; suppress intentional imports."
            ),
            new(
                "WUH033",
                "Manual copy loop",
                "Reports an element-by-element copy loop over exact arrays or lists. This policy is opt-in; suppress loops that must stay manual."
            ),
            new(
                "WUH034",
                "Discarded pool lease",
                "Reports a WallstopGenericPool rental that discards the lease needed to return the item."
            ),
            new(
                "WUH035",
                "Discarded iterator",
                "Reports a discarded IEnumerator result that can leave a coroutine unstarted."
            ),
            new(
                "WUH036",
                "Manual step ignores Current",
                "Reports MoveNext calls that can skip a nested iterator. This policy is opt-in."
            ),
            new(
                "WUH037",
                "Wait for a rendered frame",
                "Reports WaitForEndOfFrame in iterators that may stall without rendering. This policy is opt-in."
            ),
            new(
                "WUH038",
                "Yield allocation in a loop",
                "Reports a new yield instruction on every loop pass. This policy is opt-in."
            ),
        };

        /// <summary>Enables or disables every Unity Helpers analyzer in the default ruleset.</summary>
        public static bool TrySetEnabled(bool enabled, out string message)
        {
            return TrySetEnabled(DefaultRulesetAssetPath, enabled, out message);
        }

        /// <summary>Enables or disables every Unity Helpers analyzer in an asset ruleset.</summary>
        public static bool TrySetEnabled(string rulesetAssetPath, bool enabled, out string message)
        {
            return TrySetPolicy(rulesetAssetPath, enabled, null, null, out message);
        }

        /// <summary>Sets one analyzer's ruleset action to Default, None, Info, Warning, Error, or Hidden.</summary>
        public static bool TrySetSeverity(string diagnosticId, string action, out string message)
        {
            return TrySetSeverity(DefaultRulesetAssetPath, diagnosticId, action, out message);
        }

        /// <summary>Sets one analyzer's severity in an asset ruleset, preserving other rules.</summary>
        public static bool TrySetSeverity(
            string rulesetAssetPath,
            string diagnosticId,
            string action,
            out string message
        )
        {
            if (string.IsNullOrWhiteSpace(diagnosticId))
            {
                message = "A Unity Helpers analyzer diagnostic ID is required.";
                return false;
            }
            return TrySetPolicy(rulesetAssetPath, false, diagnosticId, action, out message);
        }

        private static bool TrySetPolicy(
            string rulesetAssetPath,
            bool enabled,
            string diagnosticId,
            string action,
            out string message
        )
        {
            string normalizedPath = rulesetAssetPath?.SanitizePath();
            if (
                string.IsNullOrWhiteSpace(normalizedPath)
                || !normalizedPath.StartsWith("Assets/", StringComparison.Ordinal)
                || !string.Equals(
                    Path.GetExtension(normalizedPath),
                    ".ruleset",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                message = "A .ruleset asset path under Assets is required.";
                return false;
            }

            string[] segments = normalizedPath.Split('/');
            foreach (string segment in segments)
            {
                if (
                    segment.Length == 0
                    || string.Equals(segment, ".", StringComparison.Ordinal)
                    || string.Equals(segment, "..", StringComparison.Ordinal)
                )
                {
                    message = "The ruleset asset path cannot contain empty or parent segments.";
                    return false;
                }
            }

            string folder;
            try
            {
                folder = Path.GetDirectoryName(normalizedPath)?.SanitizePath();
                if (string.IsNullOrWhiteSpace(folder) || !AssetDatabase.IsValidFolder(folder))
                {
                    message = "The ruleset asset folder does not exist.";
                    return false;
                }
            }
            catch (Exception exception)
            {
                message = $"The ruleset asset folder is invalid: {exception.Message}";
                return false;
            }

            string assetsRoot;
            string fullPath;
            try
            {
                assetsRoot = Path.GetFullPath(Application.dataPath);
                fullPath = Path.GetFullPath(
                    Path.Combine(assetsRoot, normalizedPath.Substring("Assets/".Length))
                );
            }
            catch (Exception exception)
            {
                message = $"The ruleset asset path is invalid: {exception.Message}";
                return false;
            }

            if (
                !fullPath.StartsWith(
                    assetsRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                message = "The ruleset asset path must remain under Assets.";
                return false;
            }

            AnalyzerPolicyState state = enabled
                ? AnalyzerPolicyState.Enabled
                : AnalyzerPolicyState.Disabled;
            try
            {
                bool written =
                    diagnosticId == null
                        ? AnalyzerPolicyRuleset.TryWrite(fullPath, state, Policies, out message)
                        : AnalyzerPolicyRuleset.TryWriteSeverity(
                            fullPath,
                            diagnosticId,
                            action,
                            Policies,
                            out message
                        );
                if (!written)
                {
                    return false;
                }
            }
            catch (Exception exception)
            {
                message = $"The ruleset could not be written: {exception.Message}";
                return false;
            }

            try
            {
                AssetDatabase.ImportAsset(normalizedPath, ImportAssetOptions.ForceUpdate);
                return true;
            }
            catch (Exception exception)
            {
                message = $"The ruleset was written but could not be imported: {exception.Message}";
                return false;
            }
        }
    }
#endif
}
