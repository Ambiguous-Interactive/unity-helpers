// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class SpriteReferencePrefabTests : SpriteAssetTestBase
    {
        private const string Root = "Assets/Temp/SpriteReferencePrefabTests";
        private const string FirstPath = Root + "/First.png";
        private const string SecondPath = Root + "/Second.png";
        private const string BasePath = Root + "/Base.prefab";
        private const string VariantPath = Root + "/Variant.prefab";
        private const string SecondVariantPath = Root + "/SecondVariant.prefab";
        private const string HostPath = Root + "/Host.prefab";
        private const string DatabasePath = Root + "/Database.asset";

        private Sprite _first;
        private Sprite _second;

        private static SpriteReferenceTestComponent Load(string path)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.IsTrue(prefab != null, path);
            return prefab.GetComponentInChildren<SpriteReferenceTestComponent>(true);
        }

        private static void AssertSaved(string path, bool first, bool second)
        {
            string saved = File.ReadAllText(path);
            Assert.AreEqual(first, saved.Contains(AssetDatabase.AssetPathToGUID(FirstPath)), path);
            Assert.AreEqual(
                second,
                saved.Contains(AssetDatabase.AssetPathToGUID(SecondPath)),
                path
            );
        }

        private static void AssertNotOverridden(string path, string propertyPath)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            PropertyModification[] modifications = PrefabUtility.GetPropertyModifications(prefab);
            Assert.IsTrue(modifications != null, path);
            Assert.IsFalse(
                Array.Exists(modifications, change =>
                    string.Equals(change.propertyPath, propertyPath, StringComparison.Ordinal)
                ),
                $"'{path}' overrides '{propertyPath}'."
            );
        }

        private static void RemoveScriptFromBase(MonoBehaviour component)
        {
            MonoScript script = MonoScript.FromMonoBehaviour(component);
            string scriptGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(script));
            Assert.IsNotEmpty(scriptGuid);
            string[] variants = File.Exists(VariantPath)
                ? new[] { VariantPath }
                : Array.Empty<string>();
            ReplaceInFile(BasePath, scriptGuid, "ffffffffffffffffffffffffffffffff", variants);
        }

        private static GameObject Instantiate(string path)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            EnsureFolder(Root);
            _first = CreateSprite(FirstPath);
            _second = CreateSprite(SecondPath);
        }

        [TearDown]
        public override void TearDown()
        {
            base.TearDown();
            CleanupTrackedFoldersAndAssets();
        }

        [Test]
        public void PlainPrefabNestedChildIsReplacedAndUndone()
        {
            CreateBase(component =>
            {
                component.direct = _first;
                component.list.AddRange(new[] { _first, null, _second });
                component.nested.Add(new SpriteReferenceTestNode { sprites = new[] { _first } });
            });
            Undo.IncrementCurrentGroup();

            Replace(1, 3, BasePath);

            AssertSaved(BasePath, first: false, second: true);
            SpriteReferenceTestComponent saved = Load(BasePath);
            Assert.IsTrue(saved.direct == _second && saved.list[0] == _second);
            Assert.IsTrue(saved.nested[0].sprites[0] == _second);
            Undo.PerformUndo();
            Assert.IsTrue(Load(BasePath).list[0] == _first);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PrefabWithMissingScriptIsReportedAndNotChanged(bool variant)
        {
            CreateBase(component =>
            {
                component.gameObject.AddComponent<AssignmentComponent>();
                component.direct = variant ? null : _first;
            });
            CreateVariant(component => component.direct = _first);
            RemoveScriptFromBase(Load(BasePath).GetComponent<AssignmentComponent>());
            string path = variant ? VariantPath : BasePath;
            Component[] components = Load(path).GetComponents<Component>();
            Assert.IsTrue(Array.Exists(components, static component => component == null));

            AssertReportedAndNotChanged(path, "missing script");
        }

        [Test]
        public void SpriteInsideMissingScriptIsReported()
        {
            CreateBase(component => component.direct = _first);
            RemoveScriptFromBase(Load(BasePath));

            AssertReportedAndNotChanged(BasePath, "still refers to");
        }

        [Test]
        public void PrefabWithMissingManagedTypeIsReportedAndNotChanged()
        {
            CreateBase(component =>
            {
                component.direct = _first;
                SpriteReferenceTestNode next = new() { sprites = new[] { _second } };
                component.nested.Add(new SpriteReferenceTestNode { next = next });
            });

            RunWithRemovedType(() =>
            {
                ReplaceInFile(
                    BasePath,
                    "class: " + nameof(SpriteReferenceTestNode),
                    "class: " + RemovedTypeName
                );
                AssertReportedAndNotChanged(BasePath, "missing [SerializeReference] types");
            });
        }

        [Test]
        public void VariantInheritingTheSpriteIsNotChanged()
        {
            CreateBase(component => component.direct = _first);
            CreateVariant(static _ => { });
            byte[] variant = File.ReadAllBytes(VariantPath);

            Replace(1, 1, VariantPath, BasePath);

            AssertSaved(BasePath, first: false, second: true);
            CollectionAssert.AreEqual(variant, File.ReadAllBytes(VariantPath));
            Assert.IsTrue(Load(VariantPath).direct == _second);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InheritedSpriteOutsideTheRunIsReported(bool setInVariant)
        {
            CreateBase(component => component.direct = setInVariant ? null : _first);
            CreateVariant(component => component.direct = _first);
            CreateVariant(static _ => { }, VariantPath, SecondVariantPath);

            string setter = setInVariant ? VariantPath : BasePath;
            AssertReportedAndNotChanged(SecondVariantPath, $"from '{setter}'");
        }

        [Test]
        public void AssetEmbeddedInVariantIsReplaced()
        {
            CreateBase(static _ => { });
            CreateVariant(static _ => { });
            SpriteReferenceTestAsset asset = CreateScriptableObject<SpriteReferenceTestAsset>();
            asset.direct = _first;
            AssetDatabase.AddObjectToAsset(asset, VariantPath);
            PrefabUtility.SavePrefabAsset(AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath));
            AssertSaved(VariantPath, first: true, second: false);

            Replace(1, 1, VariantPath);

            AssertSaved(VariantPath, first: false, second: true);
        }

        [Test]
        public void VariantOwnOverrideIsReplaced()
        {
            CreateBase(component => component.list.Add(null));
            CreateVariant(component =>
            {
                component.direct = _first;
                component.list[0] = _first;
            });
            AssertSaved(VariantPath, first: true, second: false);
            byte[] original = File.ReadAllBytes(BasePath);

            Replace(1, 2, VariantPath, BasePath);

            AssertSaved(VariantPath, first: false, second: true);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(BasePath));
            SpriteReferenceTestComponent saved = Load(VariantPath);
            Assert.IsTrue(saved.direct == _second && saved.list[0] == _second);
        }

        [Test]
        public void VariantAddedListElementAndComponentAreReplaced()
        {
            CreateBase(component => component.list.Add(_second));
            CreateVariant(component =>
            {
                component.list.Add(_first);
                component.nested.Add(new SpriteReferenceTestNode { sprites = new[] { _first } });
                component.gameObject.AddComponent<SpriteRenderer>().sprite = _first;
            });

            Replace(1, 3, VariantPath);

            AssertSaved(VariantPath, first: false, second: true);
            SpriteReferenceTestComponent saved = Load(VariantPath);
            Assert.IsTrue(saved.list[1] == _second);
            Assert.IsTrue(saved.nested[0].sprites[0] == _second);
            Assert.IsTrue(saved.GetComponent<SpriteRenderer>().sprite == _second);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void VariantAndBaseBothKeepTheirEdits(bool baseFirst, bool listedInDatabase)
        {
            SpriteReferenceTestAsset database = CreateScriptableObject<SpriteReferenceTestAsset>();
            AssetDatabase.CreateAsset(database, DatabasePath);
            TrackAssetPath(DatabasePath);
            CreateBase(component =>
            {
                component.direct = _first;
                component.related = listedInDatabase ? database : null;
            });
            CreateVariant(component => component.list.Add(_first));
            if (listedInDatabase)
            {
                // Both prefabs now have the same recursive dependencies.
                database.prefabs.Add(AssetDatabase.LoadAssetAtPath<GameObject>(BasePath));
                database.prefabs.Add(AssetDatabase.LoadAssetAtPath<GameObject>(VariantPath));
                EditorUtility.SetDirty(database);
                Assert.IsTrue(ScopedAssetSave.TrySave(database, out string error), error);
            }

            string[] paths = baseFirst
                ? new[] { BasePath, VariantPath }
                : new[] { VariantPath, BasePath };
            Replace(2, 2, paths);

            AssertSaved(BasePath, first: false, second: true);
            AssertSaved(VariantPath, first: false, second: true);
            SpriteReferenceTestComponent saved = Load(VariantPath);
            Assert.IsTrue(saved.direct == _second && saved.list[0] == _second);
            AssertNotOverridden(VariantPath, nameof(SpriteReferenceTestComponent.direct));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void VariantOfVariantOverridesOnlyItsOwnSprites(bool baseFirst)
        {
            CreateBase(component => component.direct = _first);
            CreateVariant(component => component.list.Add(_first));
            CreateVariant(component => component.list.Add(_first), VariantPath, SecondVariantPath);
            string[] paths = { BasePath, VariantPath, SecondVariantPath };
            if (!baseFirst)
            {
                Array.Reverse(paths);
            }

            Replace(3, 3, paths);

            foreach (string path in paths)
            {
                AssertSaved(path, first: false, second: true);
            }
            SpriteReferenceTestComponent saved = Load(SecondVariantPath);
            Assert.IsTrue(saved.direct == _second);
            CollectionAssert.AreEqual(new[] { _second, _second }, saved.list);
            AssertNotOverridden(VariantPath, nameof(SpriteReferenceTestComponent.direct));
            AssertNotOverridden(SecondVariantPath, nameof(SpriteReferenceTestComponent.direct));
            AssertNotOverridden(SecondVariantPath, "list.Array.data[0]");
        }

        [Test]
        public void VariantManagedReferenceOverrideIsReplaced()
        {
            CreateBase(component =>
            {
                SpriteReferenceTestNode next = new() { sprites = new Sprite[1] };
                component.nested.Add(new SpriteReferenceTestNode { next = next });
            });
            CreateVariant(component => component.nested[0].next.sprites[0] = _first);
            byte[] original = File.ReadAllBytes(BasePath);

            Replace(1, 1, BasePath, VariantPath);

            AssertSaved(VariantPath, first: false, second: true);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(BasePath));
            Assert.IsTrue(Load(VariantPath).nested[0].next.sprites[0] == _second);
        }

        [Test]
        public void PrefabNestedInAnotherPrefabFollowsTheSameRules(
            [Values] bool overridden,
            [Values] bool nestVariant
        )
        {
            CreateBase(component => component.direct = _first);
            CreateVariant(static _ => { });
            byte[] variant = File.ReadAllBytes(VariantPath);
            CreateHost(
                nested =>
                {
                    nested.transform.parent.gameObject.AddComponent<SpriteRenderer>().sprite =
                        _first;
                    if (overridden)
                    {
                        SpriteReferenceTestComponent component =
                            nested.GetComponentInChildren<SpriteReferenceTestComponent>(true);
                        component.list.Add(_first);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                    }
                },
                nestVariant ? VariantPath : BasePath
            );

            Replace(2, overridden ? 3 : 2, BasePath, VariantPath, HostPath);

            CollectionAssert.AreEqual(variant, File.ReadAllBytes(VariantPath));
            AssertSaved(BasePath, first: false, second: true);
            AssertSaved(HostPath, first: false, second: true);
            GameObject saved = AssetDatabase.LoadAssetAtPath<GameObject>(HostPath);
            Assert.IsTrue(saved.GetComponent<SpriteRenderer>().sprite == _second);
            SpriteReferenceTestComponent savedNested = Load(HostPath);
            Assert.IsTrue(savedNested.direct == _second);
            Assert.AreEqual(overridden ? 1 : 0, savedNested.list.Count);
            Assert.IsTrue(!overridden || savedNested.list[0] == _second);
            using SerializedObject serialized = new(savedNested);
            using SerializedProperty inherited = serialized.FindProperty(
                nameof(SpriteReferenceTestComponent.direct)
            );
            Assert.IsFalse(inherited.prefabOverride);
        }

        [Test]
        public void ComponentAddedToNestedPrefabIsReplaced()
        {
            CreateBase(static _ => { });
            CreateHost(nested => nested.AddComponent<SpriteRenderer>().sprite = _first);
            byte[] original = File.ReadAllBytes(BasePath);

            Replace(1, 1, BasePath, HostPath);

            AssertSaved(HostPath, first: false, second: true);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(BasePath));
        }

        private void Replace(int expectedAssets, int expectedMatches, params string[] paths)
        {
            Dictionary<Sprite, Sprite> replacements = new() { { _first, _second } };
            foreach (bool applyChanges in new[] { false, true })
            {
                SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                    replacements,
                    paths,
                    applyChanges
                );
                CollectionAssert.IsEmpty(result.Errors);
                Assert.AreEqual(expectedAssets, result.ModifiedAssets, $"apply: {applyChanges}");
                Assert.AreEqual(
                    expectedMatches,
                    result.MatchedReferences,
                    $"apply: {applyChanges}"
                );
            }
        }

        private void AssertReportedAndNotChanged(string path, string expectedError)
        {
            byte[] original = File.ReadAllBytes(path);
            foreach (bool applyChanges in new[] { false, true })
            {
                SpriteReferenceReplacementResult result = SpriteSheetReferenceReplacementAPI.Run(
                    new Dictionary<Sprite, Sprite> { { _first, _second } },
                    new[] { path },
                    applyChanges
                );
                Assert.AreEqual(1, result.Errors.Count, string.Join("\n", result.Errors));
                StringAssert.Contains(expectedError, result.Errors[0]);
                Assert.AreEqual(0, result.ModifiedAssets);
                Assert.AreEqual(0, result.MatchedReferences);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            }
        }

        private void CreateBase(Action<SpriteReferenceTestComponent> configure)
        {
            GameObject root = NewGameObject("Root");
            GameObject child = NewGameObject("Child");
            child.transform.SetParent(root.transform);
            configure(child.AddComponent<SpriteReferenceTestComponent>());
            PrefabUtility.SaveAsPrefabAsset(root, BasePath);
            TrackAssetPath(BasePath);
        }

        private void CreateHost(Action<GameObject> configureNested, string nestedPath = BasePath)
        {
            GameObject host = NewGameObject("Host");
            GameObject nested = Track(Instantiate(nestedPath));
            nested.transform.SetParent(host.transform);
            configureNested(nested);
            PrefabUtility.SaveAsPrefabAsset(host, HostPath);
            TrackAssetPath(HostPath);
        }

        private void CreateVariant(
            Action<SpriteReferenceTestComponent> configure,
            string basePath = BasePath,
            string variantPath = VariantPath
        )
        {
            GameObject instance = Track(Instantiate(basePath));
            SpriteReferenceTestComponent component =
                instance.GetComponentInChildren<SpriteReferenceTestComponent>(true);
            configure(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            GameObject variant = PrefabUtility.SaveAsPrefabAsset(instance, variantPath);
            TrackAssetPath(variantPath);
            Assert.AreEqual(PrefabAssetType.Variant, PrefabUtility.GetPrefabAssetType(variant));
            UnityEngine.Object.DestroyImmediate(instance); // UNH-SUPPRESS: A later base import must not update it.
        }
    }
#endif
}
