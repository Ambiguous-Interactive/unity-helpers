// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation.Continuous
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Settings;

    /// <summary>Persists validation profiles and authored rules with the project.</summary>
    [FilePath(SettingsPath, FilePathAttribute.Location.ProjectFolder)]
    public sealed partial class ValidationWorkspaceSettings
        : ScriptableSingleton<ValidationWorkspaceSettings>,
            ISerializationCallbackReceiver
    {
        internal const string SettingsPath = "ProjectSettings/UnityHelpersValidation.asset";
        internal const string RenameToPatternFix = "Rename to pattern";
        internal const string SetImportMaxSizeFix = "Set import max size";

        internal static event Action Changed;

        internal static readonly string[] Categories =
        {
            "Prefabs",
            "Scenes",
            "ScriptableObjects",
            "Materials",
            "Scripts",
            "Addressables",
            "Settings",
            "Build Profiles",
        };

        internal static readonly string[] Properties =
        {
            "AudioSource.spatialBlend",
            "AudioSource.clip.channels",
            "Rigidbody.mass",
            "Renderer.sharedMaterial",
            "Transform.localScale.y",
            "[Required] fields",
            "Texture.maxSize",
            "Collider.isTrigger",
        };

        internal static readonly string[] Conditions =
        {
            "==",
            "!=",
            ">",
            "<",
            "contains",
            "is null",
            "is missing",
        };
        internal static readonly string[] Fixes =
        {
            "None (report only)",
            "Force mono on import",
            "Remove component",
            RenameToPatternFix,
            SetImportMaxSizeFix,
        };

        internal Profile ActiveProfile
        {
            get
            {
                foreach (Profile profile in profiles)
                {
                    if (string.Equals(profile.name, selectedProfile, StringComparison.Ordinal))
                    {
                        return profile;
                    }
                }
                return profiles.Count == 0 ? new Profile() : profiles[0];
            }
        }

        [SerializeField]
        internal string selectedProfile = "Default";

        [SerializeField]
        internal int frameBudget = 8;

        [SerializeField]
        internal List<Profile> profiles = new List<Profile>
        {
            new Profile { name = "Default", triggers = new[] { 0, 0, 0, 0, 0, 0, 2, 2 } },
            new Profile
            {
                name = "Release",
                triggers = new[] { 1, 1, 1, 1, 1, 1, 1, 1 },
                gateBuild = true,
            },
            new Profile
            {
                name = "CI Gate",
                triggers = new[] { 2, 2, 2, 2, 2, 2, 2, 2 },
                gateBuild = true,
                failOn = ValidationSeverity.Warning,
            },
        };

        [SerializeField]
        internal List<RulePreference> rulePreferences = new List<RulePreference>();

        [SerializeField]
        internal List<RuleDefinition> projectRules = new List<RuleDefinition>();

        [NonSerialized]
        private bool _readFromFile;

        internal static string CategoryFor(string path)
        {
            string normalized = (path ?? string.Empty).SanitizePath();
            if (normalized.IndexOf("/BuildProfiles/", StringComparison.OrdinalIgnoreCase) != -1)
            {
                return "Build Profiles";
            }
            if (normalized.StartsWith("ProjectSettings/", StringComparison.OrdinalIgnoreCase))
            {
                return "Settings";
            }
            if (
                normalized.IndexOf("/AddressableAssetsData/", StringComparison.OrdinalIgnoreCase)
                != -1
            )
            {
                return "Addressables";
            }
            string extension = System.IO.Path.GetExtension(normalized);
            if (string.Equals(extension, ".prefab", StringComparison.OrdinalIgnoreCase))
                return "Prefabs";
            if (string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase))
                return "Scenes";
            if (string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase))
                return "Scripts";
            if (string.Equals(extension, ".asset", StringComparison.OrdinalIgnoreCase))
                return "ScriptableObjects";
            return "Materials";
        }

        internal void Normalize()
        {
            profiles ??= new List<Profile>();
            profiles.RemoveAll(profile => profile == null);
            if (profiles.Count == 0)
                profiles.Add(new Profile());
            foreach (Profile profile in profiles)
            {
                int[] normalized = new int[Categories.Length];
                int normalizedLength = normalized.Length;
                for (int index = 0; index < normalizedLength; ++index)
                    normalized[index] =
                        profile.triggers != null && index < profile.triggers.Length
                            ? Math.Max(0, Math.Min(2, profile.triggers[index]))
                            : 2;
                profile.triggers = normalized;
                if (
                    profile.failOn != ValidationSeverity.Warning
                    && profile.failOn != ValidationSeverity.Error
                )
                    profile.failOn = ValidationSeverity.Error;
            }
            rulePreferences ??= new List<RulePreference>();
            rulePreferences.RemoveAll(preference => preference == null);
            projectRules ??= new List<RuleDefinition>();
            projectRules.RemoveAll(rule => rule == null);
            frameBudget = Math.Max(1, Math.Min(100, frameBudget));
        }

        internal int TriggerFor(string path)
        {
            int index = Array.IndexOf(Categories, CategoryFor(path));
            int[] triggers = ActiveProfile.triggers;
            return index < 0 || triggers == null || triggers.Length <= index
                ? 2
                : Math.Max(0, Math.Min(2, triggers[index]));
        }

        internal RulePreference PreferenceFor(string ruleId)
        {
            foreach (RulePreference preference in rulePreferences)
            {
                if (string.Equals(preference.ruleId, ruleId, StringComparison.Ordinal))
                {
                    return preference;
                }
            }
            return null;
        }

        internal bool IsEnabled(string ruleId)
        {
            RulePreference preference = PreferenceFor(ruleId);
            return preference == null || preference.enabled;
        }

        internal ValidationSeverity SeverityFor(string ruleId, ValidationSeverity original)
        {
            RulePreference preference = PreferenceFor(ruleId);
            return preference != null && preference.overrideSeverity
                ? preference.severity
                : original;
        }

        internal void ApplyPreferences(List<ValidationFinding> findings)
        {
            if (findings == null)
                return;
            findings.RemoveAll(finding => !IsEnabled(finding.RuleId));
            for (int index = 0; index < findings.Count; ++index)
            {
                ValidationFinding finding = findings[index];
                ValidationSeverity severity = SeverityFor(finding.RuleId, finding.OriginalSeverity);
                if (severity == finding.Severity)
                    continue;
                UnityEngine.Object subject = finding.TryGetTarget(out UnityEngine.Object live)
                    ? live
                    : null;
                findings[index] = new ValidationFinding(
                    finding.RuleId,
                    severity,
                    subject,
                    finding.AssetGuid,
                    finding.AssetPath,
                    finding.Discriminator,
                    finding.Message,
                    finding.SourceFingerprint,
                    finding.OriginalSeverity
                );
            }
        }

        internal void SetRulePreference(
            string ruleId,
            bool enabled,
            bool overrideSeverity,
            ValidationSeverity severity
        )
        {
            TrySetRulePreference(ruleId, enabled, overrideSeverity, severity, out _);
        }

        internal void SaveAfterUndo()
        {
            Normalize();
            if (SettingsAssetPersistence.TryPersist(this, SettingsPath, out Exception error))
            {
                NotifyChanged();
                return;
            }

            SettingsAssetPersistence.LogFailure(this, SettingsPath, error);
        }

        private void OnEnable()
        {
            SettingsAssetPersistence.NoteLoaded(SettingsPath, _readFromFile);
            Normalize();
            ValidationPreferences.Changed += UpdateUndoSubscription;
            UpdateUndoSubscription();
        }

        private void OnDisable()
        {
            ValidationPreferences.Changed -= UpdateUndoSubscription;
            Undo.undoRedoPerformed -= SaveAfterUndo;
        }

        private void UpdateUndoSubscription()
        {
            Undo.undoRedoPerformed -= SaveAfterUndo;
            if (ValidationPreferences.Enabled || _persistUndoWhileDisabled)
                Undo.undoRedoPerformed += SaveAfterUndo;
        }

        void ISerializationCallbackReceiver.OnBeforeSerialize() { }

        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            _readFromFile = true;
        }

        /// <summary>A detached validation profile configuration.</summary>
        [Serializable]
        public sealed class Profile
        {
            /// <summary>The display name.</summary>
            public string name = "Default";

            /// <summary>Category triggers in category order: change (0), save (1), or manual (2).</summary>
            public int[] triggers = new int[8];

            /// <summary>Whether validation gates builds.</summary>
            public bool gateBuild;

            /// <summary>The minimum build failure severity.</summary>
            public ValidationSeverity failOn = ValidationSeverity.Error;
        }

        /// <summary>A detached rule enablement and severity preference.</summary>
        [Serializable]
        public sealed class RulePreference
        {
            /// <summary>The stable rule identifier.</summary>
            public string ruleId;

            /// <summary>Whether the rule runs.</summary>
            public bool enabled = true;

            /// <summary>Whether severity replaces the rule default.</summary>
            public bool overrideSeverity;

            /// <summary>The reported finding severity.</summary>
            public ValidationSeverity severity = ValidationSeverity.Warning;
        }

        /// <summary>An authored validation rule definition.</summary>
        [Serializable]
        public sealed class RuleDefinition
        {
            /// <summary>The stable identifier assigned on creation.</summary>
            public string id;

            /// <summary>The display name.</summary>
            public string name = "Mono audio for 3D sources";

            /// <summary>The supported target category.</summary>
            public string target = "Prefabs";

            /// <summary>An optional project-relative folder filter.</summary>
            public string pathFilter = "Assets/Prefabs";

            /// <summary>The conditions which must all match.</summary>
            public List<RuleCondition> checks = new List<RuleCondition>
            {
                new RuleCondition
                {
                    property = "AudioSource.spatialBlend",
                    comparison = ">",
                    value = "0.5",
                },
                new RuleCondition
                {
                    property = "AudioSource.clip.channels",
                    comparison = ">",
                    value = "1",
                },
            };

            /// <summary>The reported finding severity.</summary>
            public ValidationSeverity severity = ValidationSeverity.Warning;

            /// <summary>The finding message.</summary>
            public string message = "3D AudioSource plays a stereo clip";

            /// <summary>The supported fix choice.</summary>
            public string fix = "Force mono on import";

            /// <summary>The fix argument.</summary>
            public string fixValue = "1024";
        }

        /// <summary>A condition in an authored validation rule.</summary>
        [Serializable]
        public sealed class RuleCondition
        {
            /// <summary>The condition position in the graph.</summary>
            public Vector2 graphPosition;

            /// <summary>The supported property path.</summary>
            public string property = "Rigidbody.mass";

            /// <summary>The supported comparison.</summary>
            public string comparison = ">";

            /// <summary>The comparison argument.</summary>
            public string value = "100";
        }
    }
#endif
}
