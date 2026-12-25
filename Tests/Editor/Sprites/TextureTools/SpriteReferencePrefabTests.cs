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
        private const string HostPath = Root + "/Host.prefab";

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

        private static GameObject InstantiateBase()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BasePath);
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

        [Test]
        public void PlainPrefabWithMissingScriptIsReplaced()
        {
            const string MissingGuid = "ffffffffffffffffffffffffffffffff";
            CreateBase(component =>
            {
                component.gameObject.AddComponent<AssignmentComponent>();
                component.list.Add(_first);
            });
            MonoScript script = MonoScript.FromMonoBehaviour(
                Load(BasePath).GetComponent<AssignmentComponent>()
            );
            string scriptGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(script));
            Assert.IsNotEmpty(scriptGuid);
            File.WriteAllText(
                BasePath,
                File.ReadAllText(BasePath).Replace(scriptGuid, MissingGuid)
            );
            AssetDatabase.ImportAsset(BasePath, ImportAssetOptions.ForceSynchronousImport);
            Component[] components = Load(BasePath).GetComponents<Component>();
            Assert.IsTrue(Array.Exists(components, static component => component == null));

            Replace(1, 1, BasePath);

            AssertSaved(BasePath, first: false, second: true);
            StringAssert.Contains(MissingGuid, File.ReadAllText(BasePath));
        }

        [Test]
        public void VariantInheritingTheSpriteIsNotChanged()
        {
            CreateBase(component => component.list.Add(_first));
            CreateVariant(static _ => { });
            byte[] variant = File.ReadAllBytes(VariantPath);

            Replace(0, 0, VariantPath);
            Replace(1, 1, VariantPath, BasePath);

            AssertSaved(BasePath, first: false, second: true);
            CollectionAssert.AreEqual(variant, File.ReadAllBytes(VariantPath));
            Assert.IsTrue(Load(VariantPath).list[0] == _second);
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
                component.gameObject.AddComponent<SpriteRenderer>().sprite = _first;
            });

            Replace(1, 2, VariantPath);

            AssertSaved(VariantPath, first: false, second: true);
            SpriteReferenceTestComponent saved = Load(VariantPath);
            Assert.IsTrue(saved.list[1] == _second);
            Assert.IsTrue(saved.GetComponent<SpriteRenderer>().sprite == _second);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void VariantAndBaseBothKeepTheirEdits(bool baseFirst)
        {
            CreateBase(component => component.direct = _first);
            CreateVariant(component => component.list.Add(_first));

            string[] paths = baseFirst
                ? new[] { BasePath, VariantPath }
                : new[] { VariantPath, BasePath };
            Replace(2, 2, paths);

            AssertSaved(BasePath, first: false, second: true);
            AssertSaved(VariantPath, first: false, second: true);
            SpriteReferenceTestComponent saved = Load(VariantPath);
            Assert.IsTrue(saved.direct == _second && saved.list[0] == _second);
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

        [TestCase(false)]
        [TestCase(true)]
        public void VariantNestedInAnotherPrefabFollowsTheSameRules(bool overridden)
        {
            CreateBase(component => component.direct = _first);
            GameObject host = NewGameObject("Host");
            host.AddComponent<SpriteRenderer>().sprite = _first;
            GameObject nested = Track(InstantiateBase());
            nested.transform.SetParent(host.transform);
            if (overridden)
            {
                SpriteReferenceTestComponent component =
                    nested.GetComponentInChildren<SpriteReferenceTestComponent>(true);
                component.list.Add(_first);
                PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            }
            PrefabUtility.SaveAsPrefabAsset(host, HostPath);
            TrackAssetPath(HostPath);

            Replace(2, overridden ? 3 : 2, BasePath, HostPath);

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

        private void CreateBase(Action<SpriteReferenceTestComponent> configure)
        {
            GameObject root = NewGameObject("Root");
            GameObject child = NewGameObject("Child");
            child.transform.SetParent(root.transform);
            configure(child.AddComponent<SpriteReferenceTestComponent>());
            PrefabUtility.SaveAsPrefabAsset(root, BasePath);
            TrackAssetPath(BasePath);
        }

        private void CreateVariant(Action<SpriteReferenceTestComponent> configure)
        {
            GameObject instance = Track(InstantiateBase());
            SpriteReferenceTestComponent component =
                instance.GetComponentInChildren<SpriteReferenceTestComponent>(true);
            configure(component);
            PrefabUtility.RecordPrefabInstancePropertyModifications(component);
            GameObject variant = PrefabUtility.SaveAsPrefabAsset(instance, VariantPath);
            TrackAssetPath(VariantPath);
            Assert.AreEqual(PrefabAssetType.Variant, PrefabUtility.GetPrefabAssetType(variant));
        }
    }
#endif
}
