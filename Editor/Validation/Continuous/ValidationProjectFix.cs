// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation.Continuous
{
#if UNITY_EDITOR
    using System;
    using System.Globalization;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using UnityEditor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    internal static class ValidationProjectFix
    {
        private static readonly Func<Object, ulong> ReadPrefabFileId = CreatePrefabFileIdReader();
        private static readonly Dictionary<Type, RequireComponent[]> RequirementsByType = new();

        internal static bool CanFix(ValidationWorkspaceSettings.RuleDefinition rule)
        {
            return rule != null
                && !string.Equals(rule.fix, "None (report only)", System.StringComparison.Ordinal);
        }

        internal static List<Action> ApplyMany(
            IReadOnlyList<Request> requests,
            List<string> failures
        )
        {
            List<Request> prepared = new List<Request>();
            for (int index = 0; index < requests.Count; ++index)
            {
                Request request = requests[index];
                try
                {
                    VerifySource(request.Rule, request.Finding);
                    prepared.Add(request);
                }
                catch (Exception thrown)
                {
                    failures.Add(thrown.Message);
                }
            }
            List<Action> undo = new List<Action>();
            foreach (Request request in prepared)
            {
                try
                {
                    undo.Add(Apply(request.Rule, request.Finding, true));
                }
                catch (Exception thrown)
                {
                    failures.Add(thrown.Message);
                }
            }
            return undo;
        }

        internal static Action Apply(
            ValidationWorkspaceSettings.RuleDefinition rule,
            ValidationFinding finding,
            bool allowDependencyChanges = false
        )
        {
            if (!CanFix(rule))
                throw new InvalidOperationException("This rule only reports findings.");
            Object original = VerifySource(rule, finding, allowDependencyChanges);
            if (
                string.Equals(
                    rule.fix,
                    ValidationWorkspaceSettings.RenameToPatternFix,
                    System.StringComparison.Ordinal
                )
            )
                return Rename(rule, finding);
            if (
                string.Equals(
                    rule.fix,
                    ValidationWorkspaceSettings.SetImportMaxSizeFix,
                    System.StringComparison.Ordinal
                )
            )
            {
                if (
                    !int.TryParse(
                        rule.fixValue,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int size
                    )
                    || size < 32
                    || 16384 < size
                    || (size & (size - 1)) != 0
                )
                    throw new InvalidOperationException(
                        "Texture size must be a power of two from 32 to 16384."
                    );
                if (!(AssetImporter.GetAtPath(finding.AssetPath) is TextureImporter importer))
                    throw new InvalidOperationException("The finding has no texture importer.");
                string importerGuid = AssetDatabase.AssetPathToGUID(importer.assetPath);
                int previous = importer.maxTextureSize;
                Undo.RecordObject(importer, "Set validation texture import size");
                importer.maxTextureSize = size;
                importer.SaveAndReimport();
                return () =>
                {
                    if (
                        !string.Equals(
                            AssetDatabase.AssetPathToGUID(finding.AssetPath),
                            importerGuid,
                            System.StringComparison.Ordinal
                        )
                    )
                        throw new InvalidOperationException(
                            "The texture asset moved or was replaced since this fix."
                        );
                    TextureImporter current =
                        AssetImporter.GetAtPath(finding.AssetPath) as TextureImporter;
                    if (current == null || current.maxTextureSize != size)
                        throw new InvalidOperationException("The importer changed since this fix.");
                    Undo.RecordObject(current, "Undo validation texture fix");
                    current.maxTextureSize = previous;
                    current.SaveAndReimport();
                };
            }
            GameObject prefabRoot = null;
            try
            {
                Object resolved = Resolve(finding, original, out prefabRoot);
                GameObject subject = resolved is Component selectedComponent
                    ? selectedComponent.gameObject
                    : resolved as GameObject;
                if (subject == null)
                    throw new InvalidOperationException(
                        "The affected object no longer exists. Validate again."
                    );
                if (
                    string.Equals(rule.fix, "Force mono on import", System.StringComparison.Ordinal)
                )
                {
                    AudioSource audio = resolved as AudioSource;
                    if (
                        (audio == null && !subject.TryGetComponent(out audio))
                        || audio.clip == null
                        || !(
                            AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(audio.clip))
                            is AudioImporter importer
                        )
                    )
                        throw new InvalidOperationException(
                            "The affected source has no imported audio clip."
                        );
                    string clipPath = importer.assetPath;
                    string clipGuid = AssetDatabase.AssetPathToGUID(clipPath);
                    bool previous = importer.forceToMono;
                    Undo.RecordObject(importer, "Force validation audio to mono");
                    importer.forceToMono = true;
                    importer.SaveAndReimport();
                    return () =>
                    {
                        if (
                            !string.Equals(
                                AssetDatabase.AssetPathToGUID(clipPath),
                                clipGuid,
                                System.StringComparison.Ordinal
                            )
                        )
                            throw new InvalidOperationException(
                                "The audio asset moved or was replaced since this fix."
                            );
                        AudioImporter current = AssetImporter.GetAtPath(clipPath) as AudioImporter;
                        if (current == null || !current.forceToMono)
                            throw new InvalidOperationException(
                                "The audio importer changed since this fix."
                            );
                        Undo.RecordObject(current, "Undo validation audio fix");
                        current.forceToMono = previous;
                        current.SaveAndReimport();
                    };
                }
                if (!string.Equals(rule.fix, "Remove component", System.StringComparison.Ordinal))
                    throw new InvalidOperationException("Unknown fix: " + rule.fix);
                Type componentType = ValidationProjectRule.PrimaryComponentType(rule);
                Component component =
                    resolved is Component exact
                    && componentType != null
                    && componentType.IsInstanceOfType(exact)
                        ? exact
                    : componentType == null ? null
                    : subject.GetComponent(componentType);
                if (component == null)
                    throw new InvalidOperationException(
                        "No removable component matches this rule's properties."
                    );
                // Check the editable object on each request. A previous fix may have removed another provider.
                VerifyComponentRemoval(component, finding.AssetPath);
                byte[] previousBytes =
                    prefabRoot == null ? null : File.ReadAllBytes(finding.AssetPath);
                Undo.IncrementCurrentGroup();
                int group = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName("Remove validation component");
                Undo.DestroyObjectImmediate(component);
                // Unity can also refuse a removal for reasons outside RequireComponent.
                if (component != null)
                    throw new InvalidOperationException(
                        $"Unity did not remove {component.GetType().Name} from '{subject.name}' in '{finding.AssetPath}'. Another component may require it; see the Console."
                    );
                Undo.CollapseUndoOperations(group);
                Undo.IncrementCurrentGroup();
                if (prefabRoot == null)
                {
                    EditorSceneManager.MarkSceneDirty(subject.scene);
                    return null;
                }
                if (PrefabUtility.SaveAsPrefabAsset(prefabRoot, finding.AssetPath) == null)
                    throw new IOException("Unity could not save the fixed prefab.");
                byte[] written = File.ReadAllBytes(finding.AssetPath);
                return () =>
                {
                    if (
                        !DurableFile.TryCompareThenReplaceBytes(
                            finding.AssetPath,
                            written,
                            previousBytes,
                            out Exception writeError
                        )
                    )
                        throw new InvalidOperationException(
                            "Could not restore the previous prefab; it may have changed since this fix.",
                            writeError
                        );
                    AssetDatabase.ImportAsset(finding.AssetPath);
                };
            }
            finally
            {
                if (prefabRoot != null)
                    PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }

        internal static Object VerifySource(
            ValidationWorkspaceSettings.RuleDefinition rule,
            ValidationFinding finding,
            bool allowDependencyChanges = false
        )
        {
            if (
                !string.Equals(
                    AssetDatabase.GUIDToAssetPath(finding.AssetGuid),
                    finding.AssetPath,
                    System.StringComparison.Ordinal
                )
            )
                throw new InvalidOperationException(
                    "The asset moved or was replaced since scanning. Validate again before fixing."
                );
            if (!GlobalObjectId.TryParse(finding.Discriminator, out GlobalObjectId id))
                throw new InvalidOperationException(
                    "This finding has no saved object identity. Save and validate before fixing."
                );
            if (finding.AssetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
            {
                Scene scene = SceneManager.GetSceneByPath(finding.AssetPath);
                if (!scene.IsValid() || !scene.isLoaded)
                    EditorSceneManager.OpenScene(finding.AssetPath, OpenSceneMode.Additive);
            }
            Object source = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
            string currentFingerprint =
                source == null
                    ? string.Empty
                    : ValidationProjectRule.Fingerprint(source, finding.AssetPath);
            if (
                source == null
                || string.IsNullOrWhiteSpace(finding.SourceFingerprint)
                || !SameFingerprint(
                    currentFingerprint,
                    finding.SourceFingerprint,
                    allowDependencyChanges
                )
            )
            {
                Debug.LogWarning(
                    $"ValidationProjectFix: source fingerprint mismatch for '{finding.AssetPath}'. Original: '{finding.SourceFingerprint}'. Current: '{currentFingerprint}'."
                );
                throw new InvalidOperationException(
                    "The scanned object or its dependencies changed. Validate again before fixing."
                );
            }
            if (!new ValidationProjectRule(rule).MatchesSubject(source, finding.AssetPath))
                throw new InvalidOperationException(
                    "The object no longer matches this rule. Validate again."
                );
            return source;
        }

        internal static Type MissingRequirementAfterRemoval(
            Component selected,
            IReadOnlyList<Component> siblings,
            RequireComponent[] requirements
        )
        {
            foreach (RequireComponent requirement in requirements)
            {
                Type missing = LastProviderOf(requirement.m_Type0)
                    ?? LastProviderOf(requirement.m_Type1)
                    ?? LastProviderOf(requirement.m_Type2);
                if (missing != null)
                {
                    return missing;
                }
            }

            return null;

            Type LastProviderOf(Type required)
            {
                if (required == null || !required.IsInstanceOfType(selected))
                {
                    return null;
                }

                for (int i = 0; i < siblings.Count; ++i)
                {
                    Component other = siblings[i];
                    if (other != null && other != selected && required.IsInstanceOfType(other))
                    {
                        return null;
                    }
                }

                return required;
            }
        }

        private static void VerifyComponentRemoval(Component selected, string assetPath)
        {
            using PooledResource<List<Component>> lease = Buffers<Component>.List.Get(
                out List<Component> siblings
            );
            selected.GetComponents(siblings);
            foreach (Component dependent in siblings)
            {
                if (dependent == null || dependent == selected)
                {
                    continue;
                }

                Type dependentType = dependent.GetType();
                RequireComponent[] requirements = RequirementsByType.GetOrAdd(
                    dependentType,
                    static type => type.GetAllAttributesSafe<RequireComponent>(inherit: true)
                );
                Type missing = MissingRequirementAfterRemoval(selected, siblings, requirements);
                if (missing != null)
                {
                    throw new InvalidOperationException(
                        $"Cannot remove {selected.GetType().Name} from '{selected.gameObject.name}' in '{assetPath}' because {dependentType.Name} requires {missing.Name}."
                    );
                }
            }
        }

        private static Action Rename(
            ValidationWorkspaceSettings.RuleDefinition rule,
            ValidationFinding finding
        )
        {
            string oldName = Path.GetFileNameWithoutExtension(finding.AssetPath);
            string name = (rule.fixValue ?? string.Empty).Replace("{name}", oldName);
            if (
                string.IsNullOrWhiteSpace(name)
                || name.IndexOfAny(Path.GetInvalidFileNameChars()) != -1
                || name.Contains("/")
                || name.Contains("\\")
            )
                throw new InvalidOperationException(
                    "Enter a valid asset name pattern; {name} expands to its current name."
                );
            string error = AssetDatabase.RenameAsset(finding.AssetPath, name);
            if (!string.IsNullOrWhiteSpace(error))
                throw new IOException(error);
            string renamed = AssetDatabase.GUIDToAssetPath(finding.AssetGuid);
            return () =>
            {
                if (
                    !string.Equals(
                        AssetDatabase.GUIDToAssetPath(finding.AssetGuid),
                        renamed,
                        System.StringComparison.Ordinal
                    )
                )
                    throw new InvalidOperationException("The asset moved since this fix.");
                string failure = AssetDatabase.RenameAsset(renamed, oldName);
                if (!string.IsNullOrWhiteSpace(failure))
                    throw new IOException(failure);
            };
        }

        private static bool SameFingerprint(
            string current,
            string original,
            bool allowDependencyChanges
        )
        {
            if (!allowDependencyChanges)
                return string.Equals(current, original, System.StringComparison.Ordinal);
            return string.Equals(
                current.Split(':')[0],
                original.Split(':')[0],
                System.StringComparison.Ordinal
            );
        }

        private static Object Resolve(
            ValidationFinding finding,
            Object original,
            out GameObject prefabRoot
        )
        {
            if (!finding.AssetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                prefabRoot = null;
                return original;
            }
            if (ReadPrefabFileId == null)
                throw new InvalidOperationException(
                    "This Unity editor does not expose the prefab file-ID mapping required for a safe fix."
                );
            ulong originalFileId = Unsupported.GetLocalIdentifierInFileForPersistentObject(
                original
            );
            if (originalFileId == 0)
                throw new InvalidOperationException(
                    "The saved prefab object has no stable file ID."
                );
            GameObject loadedRoot = PrefabUtility.LoadPrefabContents(finding.AssetPath);
            try
            {
                Object resolved = null;
                foreach (Transform transform in loadedRoot.GetComponentsInChildren<Transform>(true))
                {
                    GameObject gameObject = transform.gameObject;
                    if (ReadPrefabFileId(gameObject) == originalFileId)
                    {
                        if (resolved != null)
                            throw new InvalidOperationException(
                                "The saved prefab object has an ambiguous file ID."
                            );
                        resolved = gameObject;
                    }
                    foreach (Component component in transform.GetComponents<Component>())
                    {
                        if (component == null || ReadPrefabFileId(component) != originalFileId)
                            continue;
                        if (resolved != null)
                            throw new InvalidOperationException(
                                "The saved prefab object has an ambiguous file ID."
                            );
                        resolved = component;
                    }
                }
                if (resolved == null || resolved.GetType() != original.GetType())
                    throw new InvalidOperationException(
                        "The saved object could not be identified in editable prefab contents."
                    );
                prefabRoot = loadedRoot;
                return resolved;
            }
            catch
            {
                if (loadedRoot != null)
                    PrefabUtility.UnloadPrefabContents(loadedRoot);
                throw;
            }
        }

        private static Func<Object, ulong> CreatePrefabFileIdReader()
        {
            // Unity's prefab editor maps content file-ID hints because editable contents have no source-instance connection.
            MethodInfo method = typeof(Unsupported).GetMethod(
                "GetOrGenerateFileIDHint",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(Object) },
                null
            );
            if (method == null || method.ReturnType != typeof(ulong))
                return null;
            try
            {
                return (Func<Object, ulong>)method.CreateDelegate(typeof(Func<Object, ulong>));
            }
            catch (ArgumentException)
            {
                return null;
            }
            catch (MemberAccessException)
            {
                return null;
            }
        }

        internal readonly struct Request
        {
            internal readonly ValidationWorkspaceSettings.RuleDefinition Rule;
            internal readonly ValidationFinding Finding;

            internal Request(
                ValidationWorkspaceSettings.RuleDefinition rule,
                ValidationFinding finding
            )
            {
                Rule = rule;
                Finding = finding;
            }
        }
    }
#endif
}
