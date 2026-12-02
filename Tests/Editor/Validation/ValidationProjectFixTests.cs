// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Validation.Continuous;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    public sealed class ValidationProjectFixTests : CommonTestBase
    {
        private string _folder;
        private bool _sentinelEnabled;
        private bool _auto;
        private Scene _scene;
        private Scene _previous;
        private string _scenePath;

        private static ValidationWorkspaceSettings.RuleDefinition Rule()
        {
            return new ValidationWorkspaceSettings.RuleDefinition
            {
                id = "project.fix",
                name = "Heavy bodies",
                pathFilter = string.Empty,
                fix = "Remove component",
                checks = new List<ValidationWorkspaceSettings.RuleCondition>
                {
                    new ValidationWorkspaceSettings.RuleCondition
                    {
                        property = "Rigidbody.mass",
                        comparison = ">",
                        value = "10",
                    },
                },
            };
        }

        private static List<ValidationFinding> Scan(
            string path,
            ValidationWorkspaceSettings.RuleDefinition rule
        )
        {
            ValidationTarget target = new ValidationTarget(
                AssetDatabase.AssetPathToGUID(path),
                path,
                AssetDatabase.GetMainAssetTypeAtPath(path)
            );
            List<ValidationFinding> findings = new List<ValidationFinding>();
            new ValidationProjectRule(rule).Validate(
                in target,
                AssetDatabase.LoadMainAssetAtPath(path),
                findings
            );
            Assert.IsNotEmpty(findings);
            return findings;
        }

        private static Rigidbody FindHeavyBody(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true))
                {
                    if (10f < body.mass)
                    {
                        return body;
                    }
                }
            }
            return null;
        }

        private static string DumpSerializedProperties(UnityEngine.Object subject)
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            using SerializedObject serialized = new SerializedObject(subject);
            serialized.Update();
            SerializedProperty property = serialized.GetIterator();
            bool enterChildren = true;
            while (property.Next(enterChildren))
            {
                enterChildren = true;
                if (
                    property.propertyType == SerializedPropertyType.ObjectReference
                    || property.propertyType == SerializedPropertyType.ExposedReference
                )
                {
                    enterChildren = false;
                }
                builder.Append(property.propertyPath).Append('=');
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Integer:
                    case SerializedPropertyType.Enum:
                    case SerializedPropertyType.ArraySize:
                    case SerializedPropertyType.LayerMask:
                    case SerializedPropertyType.FixedBufferSize:
                        builder.Append(property.longValue);
                        break;
                    case SerializedPropertyType.Boolean:
                        builder.Append(property.boolValue);
                        break;
                    case SerializedPropertyType.Float:
                        builder.Append(property.doubleValue.ToString("R"));
                        break;
                    case SerializedPropertyType.String:
                        builder.Append(property.stringValue);
                        break;
                    case SerializedPropertyType.Vector3:
                        builder.Append(property.vector3Value.ToString("R"));
                        break;
                    case SerializedPropertyType.Quaternion:
                        builder.Append(property.quaternionValue.ToString("R"));
                        break;
                    case SerializedPropertyType.ObjectReference:
                        builder.Append(
                            property.objectReferenceValue == null
                                ? "null"
                                : GlobalObjectId
                                    .GetGlobalObjectIdSlow(property.objectReferenceValue)
                                    .ToString()
                        );
                        break;
                    default:
                        builder.Append(property.propertyType);
                        break;
                }
                builder.AppendLine();
            }
            return builder.ToString();
        }

        [SetUp]
        public void SetUp()
        {
            _sentinelEnabled = ValidationPreferences.Enabled;
            ValidationPreferences.Enabled = true;
            _auto = ValidationAutoRun.Enabled;
            ValidationAutoRun.Enabled = false;
            _folder = "Assets/SentinelFix" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", _folder.Substring("Assets/".Length));
            TrackFolder(_folder);
            _previous = SceneManager.GetActiveScene();
            _scene = default;
            _scenePath = string.Empty;
        }

        [TearDown]
        public void RestoreState()
        {
            if (!string.IsNullOrEmpty(_scenePath))
            {
                Scene reopened = SceneManager.GetSceneByPath(_scenePath);
                if (reopened.IsValid() && reopened.isLoaded)
                    EditorSceneManager.CloseScene(reopened, true);
            }
            if (_scene.IsValid() && _scene.isLoaded)
                EditorSceneManager.CloseScene(_scene, true);
            if (_previous.IsValid() && _previous.isLoaded)
                SceneManager.SetActiveScene(_previous);
            ValidationAutoRun.Enabled = _auto;
            ValidationPreferences.Enabled = _sentinelEnabled;
        }

        [OneTimeTearDown]
        public override void OneTimeTearDown()
        {
            try
            {
                CleanupTrackedFoldersAndAssets();
            }
            finally
            {
                base.OneTimeTearDown();
            }
        }

        [Test]
        public void ReorderedPrefabRefusesStaleFix()
        {
            string path = Prefab();
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            List<ValidationFinding> findings = Scan(path, rule);
            GameObject edited = PrefabUtility.LoadPrefabContents(path);
            try
            {
                edited.transform.GetChild(0).SetSiblingIndex(1);
                PrefabUtility.SaveAsPrefabAsset(edited, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(edited);
            }
            Assert.Throws<InvalidOperationException>(() =>
                ValidationProjectFix.Apply(rule, findings[0])
            );
            Assert.AreEqual(
                2,
                AssetDatabase
                    .LoadAssetAtPath<GameObject>(path)
                    .GetComponentsInChildren<Rigidbody>()
                    .Length
            );
        }

        [Test]
        public void AssetReplacingOldPathCannotReceiveOldFindingFix()
        {
            string path = Prefab();
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            ValidationFinding finding = Scan(path, rule)[0];
            Assert.IsEmpty(AssetDatabase.MoveAsset(path, _folder + "/Moved.prefab"));
            Prefab();
            Assert.Throws<InvalidOperationException>(() =>
                ValidationProjectFix.Apply(rule, finding)
            );
            Assert.AreEqual(
                2,
                AssetDatabase
                    .LoadAssetAtPath<GameObject>(path)
                    .GetComponentsInChildren<Rigidbody>()
                    .Length
            );
        }

        [Test]
        public void BulkFixCanRemoveTwoComponentsFromOnePrefab()
        {
            string path = Prefab();
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            List<ValidationProjectFix.Request> requests = new List<ValidationProjectFix.Request>();
            foreach (ValidationFinding finding in Scan(path, rule))
                requests.Add(new ValidationProjectFix.Request(rule, finding));
            List<string> failures = new List<string>();
            List<Action> undo = ValidationProjectFix.ApplyMany(requests, failures);
            Assert.IsEmpty(failures);
            Assert.AreEqual(2, undo.Count);
            Assert.AreEqual(
                0,
                AssetDatabase
                    .LoadAssetAtPath<GameObject>(path)
                    .GetComponentsInChildren<Rigidbody>()
                    .Length
            );
            for (int index = undo.Count - 1; 0 <= index; index--)
                undo[index]();
            Assert.AreEqual(
                2,
                AssetDatabase
                    .LoadAssetAtPath<GameObject>(path)
                    .GetComponentsInChildren<Rigidbody>()
                    .Length
            );
        }

        [Test]
        public void PrefabUndoRefusesEditsMadeAfterTheFix()
        {
            string path = Prefab();
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            Action undo = ValidationProjectFix.Apply(rule, Scan(path, rule)[0]);
            File.AppendAllText(path, "\n# later edit\n");
            byte[] editedBytes = File.ReadAllBytes(path);

            Assert.Throws<InvalidOperationException>(() => undo());
            CollectionAssert.AreEqual(editedBytes, File.ReadAllBytes(path));
        }

        [Test]
        public void PrefabUndoCanBeRetriedAfterAWriterReleasesOwnership()
        {
            string path = Prefab();
            byte[] original = File.ReadAllBytes(path);
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            Action undo = ValidationProjectFix.Apply(rule, Scan(path, rule)[0]);
            byte[] fixedContents = File.ReadAllBytes(path);
            string temporaryPath = path + DurableFile.TemporarySuffix;
            Assert.IsTrue(
                DurableFile.TryOpenStagingOwnership(
                    temporaryPath,
                    out FileStream owner,
                    out Exception error
                ),
                error?.ToString()
            );
            using (owner)
            {
                InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() =>
                    undo()
                );
                Assert.That(refused.InnerException, Is.InstanceOf<IOException>());
                CollectionAssert.AreEqual(fixedContents, File.ReadAllBytes(path));
            }

            undo();
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        }

        [Test]
        public void BulkFixCanRemoveTwoAudioSourcesOnTheSameObject()
        {
            GameObject root = Track(new GameObject("Audio"));
            root.AddComponent<AudioSource>().spatialBlend = 1;
            root.AddComponent<AudioSource>().spatialBlend = 1;
            string path = _folder + "/Audio.prefab";
            Assert.IsTrue(PrefabUtility.SaveAsPrefabAsset(root, path) != null);
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            rule.checks[0] = new ValidationWorkspaceSettings.RuleCondition
            {
                property = "AudioSource.spatialBlend",
                comparison = ">",
                value = "0.5",
            };
            List<ValidationProjectFix.Request> requests = new List<ValidationProjectFix.Request>();
            foreach (ValidationFinding finding in Scan(path, rule))
                requests.Add(new ValidationProjectFix.Request(rule, finding));
            Assert.AreEqual(2, requests.Count);
            List<string> failures = new List<string>();
            List<Action> undo = ValidationProjectFix.ApplyMany(requests, failures);
            Assert.IsEmpty(failures);
            Assert.AreEqual(2, undo.Count);
            Assert.AreEqual(
                0,
                AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponents<AudioSource>().Length
            );
            for (int index = undo.Count - 1; 0 <= index; index--)
                undo[index]();
            Assert.AreEqual(
                2,
                AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponents<AudioSource>().Length
            );
        }

        [Test]
        public void FixRemovesOnlyTheMatchingAudioSource()
        {
            GameObject root = Track(new GameObject("Audio"));
            root.AddComponent<AudioSource>().spatialBlend = 0;
            root.AddComponent<AudioSource>().spatialBlend = 1;
            string path = _folder + "/Audio.prefab";
            Assert.IsTrue(PrefabUtility.SaveAsPrefabAsset(root, path) != null);
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            rule.checks[0] = new ValidationWorkspaceSettings.RuleCondition
            {
                property = "AudioSource.spatialBlend",
                comparison = ">",
                value = "0.5",
            };
            List<ValidationFinding> findings = Scan(path, rule);
            Assert.AreEqual(1, findings.Count);
            Action undo = ValidationProjectFix.Apply(rule, findings[0]);
            AudioSource[] remaining = AssetDatabase
                .LoadAssetAtPath<GameObject>(path)
                .GetComponents<AudioSource>();
            Assert.AreEqual(1, remaining.Length);
            Assert.AreEqual(0, remaining[0].spatialBlend);
            undo();
            Assert.AreEqual(
                2,
                AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponents<AudioSource>().Length
            );
        }

        [Test]
        public void FixOneNestedPrefabInstancePreservesTheOther()
        {
            GameObject template = Track(new GameObject("Nested"));
            template.AddComponent<Rigidbody>().mass = 20;
            string nestedPath = _folder + "/Nested.prefab";
            GameObject asset = PrefabUtility.SaveAsPrefabAsset(template, nestedPath);
            Assert.IsTrue(asset != null);
            GameObject root = Track(new GameObject("Outer"));
            GameObject first = Track(PrefabUtility.InstantiatePrefab(asset) as GameObject);
            GameObject second = Track(PrefabUtility.InstantiatePrefab(asset) as GameObject);
            Assert.IsTrue(first != null);
            Assert.IsTrue(second != null);
            first.transform.SetParent(root.transform);
            second.transform.SetParent(root.transform);
            Rigidbody lighter = second.GetComponent<Rigidbody>();
            lighter.mass = 5;
            PrefabUtility.RecordPrefabInstancePropertyModifications(lighter);
            string path = _folder + "/Outer.prefab";
            Assert.IsTrue(PrefabUtility.SaveAsPrefabAsset(root, path) != null);
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            List<ValidationFinding> findings = Scan(path, rule);
            Assert.AreEqual(1, findings.Count);
            Action undo = ValidationProjectFix.Apply(rule, findings[0]);
            Rigidbody[] remaining = AssetDatabase
                .LoadAssetAtPath<GameObject>(path)
                .GetComponentsInChildren<Rigidbody>(true);
            Assert.AreEqual(1, remaining.Length);
            Assert.AreEqual(5, remaining[0].mass);
            undo();
            Assert.AreEqual(
                2,
                AssetDatabase
                    .LoadAssetAtPath<GameObject>(path)
                    .GetComponentsInChildren<Rigidbody>(true)
                    .Length
            );
        }

        [Test]
        public void ClosedUnchangedSceneCanBeFixedAfterReopening()
        {
            string path = SavedScene();
            EditorSceneManager.CloseScene(_scene, true);
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            rule.target = "Scenes";
            ValidationFinding finding = Scan(path, rule)[0];
            Action undo = ValidationProjectFix.Apply(rule, finding);
            _scene = SceneManager.GetSceneByPath(path);
            Assert.AreEqual(0, CountSceneBodies());
            Assert.IsTrue(
                undo == null,
                "Scene component identity is restored through Unity's native Edit > Undo history."
            );
            Undo.PerformUndo();
            Assert.AreEqual(1, CountSceneBodies());
        }

        [Test]
        public void SceneRigidbodyPropertiesAreStableAcrossReopen()
        {
            string path = SavedScene();
            Rigidbody before = FindHeavyBody(_scene);
            string first = DumpSerializedProperties(before);
            EditorSceneManager.CloseScene(_scene, true);
            _scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            _trackedScenes.Add(_scene);
            Rigidbody after = FindHeavyBody(_scene);
            string second = DumpSerializedProperties(after);
            Assert.AreEqual(first, second, $"BEFORE\n{first}\nAFTER\n{second}");
        }

        [Test]
        public void SceneFixDoesNotExposeAnAmbiguousToastUndo()
        {
            string path = SavedScene();
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            rule.target = "Scenes";
            Action undo = ValidationProjectFix.Apply(rule, Scan(path, rule)[0]);
            GameObject unrelated = Track(new GameObject("Original"));
            Undo.RecordObject(unrelated, "Unrelated rename");
            unrelated.name = "Changed";
            Assert.IsTrue(undo == null);
            Assert.AreEqual("Changed", unrelated.name);
            Assert.AreEqual(0, CountSceneBodies());
            Undo.ClearUndo(unrelated);
        }

        [Test]
        public void ImporterUndoRefusesReplacementAtTheOriginalPath()
        {
            string path = _folder + "/Texture.png";
            Texture2D texture = Track(new Texture2D(2, 2));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.maxTextureSize = 1024;
            importer.SaveAndReimport();
            ValidationWorkspaceSettings.RuleDefinition rule = Rule();
            rule.target = "Materials";
            rule.fix = "Set import max size";
            rule.fixValue = "128";
            rule.checks[0] = new ValidationWorkspaceSettings.RuleCondition
            {
                property = "Texture.maxSize",
                comparison = ">",
                value = "256",
            };
            Action undo = ValidationProjectFix.Apply(rule, Scan(path, rule)[0]);
            Assert.IsEmpty(AssetDatabase.MoveAsset(path, _folder + "/Moved.png"));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            TextureImporter replacement = AssetImporter.GetAtPath(path) as TextureImporter;
            replacement.maxTextureSize = 128;
            replacement.SaveAndReimport();
            Assert.Throws<InvalidOperationException>(() => undo());
            Assert.AreEqual(128, ((TextureImporter)AssetImporter.GetAtPath(path)).maxTextureSize);
        }

        private string Prefab()
        {
            GameObject root = Track(new GameObject("Root"));
            foreach (string name in new[] { "First", "Second" })
            {
                GameObject child = Track(new GameObject(name));
                child.transform.SetParent(root.transform);
                child.AddComponent<Rigidbody>().mass = 20;
            }
            string path = _folder + "/Subject.prefab";
            Assert.IsTrue(PrefabUtility.SaveAsPrefabAsset(root, path) != null);
            return path;
        }

        private string SavedScene()
        {
            string sourcePath = DirectoryHelper.FindAbsolutePathToDirectory(
                "Tests/Runtime/Scenes/Test1.unity"
            );
            Assert.IsTrue(File.Exists(sourcePath), "The committed scene fixture must exist.");
            _scenePath = _folder + "/Subject.unity";
            TrackAssetPath(_scenePath);
            File.Copy(sourcePath, _scenePath);
            AssetDatabase.ImportAsset(_scenePath);
            _scene = EditorSceneManager.OpenScene(_scenePath, OpenSceneMode.Additive);
            _trackedScenes.Add(_scene);
            Assert.IsTrue(SceneManager.SetActiveScene(_scene));
            GameObject subject = Track(new GameObject("Subject"));
            SceneManager.MoveGameObjectToScene(subject, _scene);
            subject.AddComponent<Rigidbody>().mass = 20;
            Assert.IsTrue(EditorSceneManager.SaveScene(_scene, _scenePath));
            return _scenePath;
        }

        private int CountSceneBodies()
        {
            int count = 0;
            foreach (GameObject root in _scene.GetRootGameObjects())
                count += root.GetComponentsInChildren<Rigidbody>(true).Length;
            return count;
        }
    }
}
