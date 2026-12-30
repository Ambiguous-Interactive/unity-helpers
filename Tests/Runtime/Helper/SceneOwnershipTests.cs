// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System.Collections;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Scenes;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Object = UnityEngine.Object;
#if UNITY_EDITOR
    using UnityEditor;
    using UnityEditor.SceneManagement;
#endif

    [TestFixture]
    [Category("Fast")]
    public sealed class SceneOwnershipTests : CommonTestBase
    {
        private static bool[] ActiveStates { get; } = { false, true };

        private static IEnumerator Unload(Scene scene)
        {
            AsyncOperation unload = SceneManager.UnloadSceneAsync(scene);
            Assert.IsTrue(unload != null);
            float deadline = Time.realtimeSinceStartup + 15f;
            while (!unload.isDone && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
            Assert.IsTrue(unload.isDone);
            Assert.IsTrue(!scene.IsValid() || !scene.isLoaded);
        }

        [UnityTest]
        public IEnumerator OnlyAssignedRootsSurviveTheActiveSceneClosing()
        {
            Scene previous = SceneManager.GetActiveScene();
            Scene menu = CreateTempScene(nameof(menu), setActive: false);
            Scene level = CreateTempScene(nameof(level), setActive: false);
            Assert.IsTrue(SceneManager.SetActiveScene(menu));
            try
            {
                GameObject owner = NewGameObject(nameof(owner));
                SceneManager.MoveGameObjectToScene(owner, level);
                GameObject ordinary = NewGameObject(nameof(ordinary));
                SceneOwnershipProbe original = ordinary.AddComponent<SceneOwnershipProbe>();
                GameObject control = Track(Object.Instantiate(ordinary));
                Assert.AreEqual(menu, ordinary.scene);
                Assert.AreEqual(menu, control.GetComponent<SceneOwnershipProbe>().SceneInAwake);
                GameObject assigned = NewGameObject(nameof(assigned));
                int changes = 0;
                void CountChanges(Scene before, Scene after)
                {
                    ++changes;
                }

                SceneManager.activeSceneChanged += CountChanges;
                SceneOwnershipProbe copy;
                try
                {
                    Assert.IsTrue(assigned.KeepInSceneOf(owner));
                    Assert.IsTrue(assigned.KeepInSceneOf(owner));
                    copy = level.InstantiateIn(original);
                    Assert.IsTrue(copy != null);
                    Track(copy.gameObject);
                }
                finally
                {
                    SceneManager.activeSceneChanged -= CountChanges;
                }
                Assert.AreEqual(0, changes);
                Assert.AreEqual(level, assigned.scene);
                Assert.IsTrue(assigned.transform.parent == null);
                Assert.AreEqual(menu, copy.ActiveSceneInAwake);
                Assert.AreEqual(level, copy.SceneInAwake);
                Assert.AreEqual(level, copy.SceneWhenEnabled);
                Assert.IsTrue(copy.WasRootInAwake);

                Assert.IsTrue(SceneManager.SetActiveScene(previous));
                yield return Unload(menu);
                Assert.IsTrue(ordinary == null);
                Assert.IsTrue(control == null);
                Assert.IsTrue(copy != null);
                Assert.IsTrue(assigned != null);
                Assert.AreEqual(level, copy.gameObject.scene);
                Assert.AreEqual(level, assigned.scene);
                yield return Unload(level);
                Assert.IsTrue(owner == null);
                Assert.IsTrue(copy == null);
                Assert.IsTrue(assigned == null);
            }
            finally
            {
                if (SceneManager.GetActiveScene() != previous)
                {
                    SceneManager.SetActiveScene(previous);
                }
            }
        }

        [UnityTest]
        public IEnumerator CloningAChildPreservesLocalPoseAndActivation(
            [ValueSource(nameof(ActiveStates))] bool active
        )
        {
            Scene destination = CreateTempScene(nameof(destination), setActive: false);
            GameObject parent = NewGameObject(nameof(parent));
            parent.transform.position = new Vector3(100f, 200f, 300f);
            GameObject original = NewGameObject(nameof(original));
            original.transform.SetParent(parent.transform, false);
            original.transform.localPosition = new Vector3(2f, 3f, 4f);
            original.transform.localRotation = Quaternion.Euler(11f, 12f, 13f);
            original.transform.localScale = new Vector3(2f, 1f, 3f);
            original.SetActive(active);
            GameObject child = NewGameObject(nameof(child));
            child.transform.SetParent(original.transform, false);
            child.AddComponent<SceneOwnershipProbe>();

            GameObject clone = Track(destination.InstantiateIn(original));
            Assert.IsTrue(clone != null);
            Assert.IsTrue(clone.transform.parent == null);
            Assert.IsTrue(parent.transform == original.transform.parent);
            Assert.AreEqual(original.transform.localPosition, clone.transform.localPosition);
            Assert.AreEqual(original.transform.localScale, clone.transform.localScale);
            Assert.Less(
                Quaternion.Angle(original.transform.localRotation, clone.transform.localRotation),
                0.1f
            );
            Assert.AreEqual(active, original.activeSelf);
            Assert.AreEqual(active, clone.activeSelf);
            Assert.AreEqual(destination, clone.scene);
            SceneOwnershipProbe nested = clone
                .transform.GetChild(0)
                .GetComponent<SceneOwnershipProbe>();
            Assert.AreEqual(destination, nested.gameObject.scene);
            if (!active)
            {
                Assert.IsFalse(nested.SceneInAwake.IsValid());
                Assert.IsFalse(nested.SceneWhenEnabled.IsValid());
                clone.SetActive(true);
            }
            Assert.AreEqual(destination, nested.SceneInAwake);
            Assert.AreEqual(destination, nested.SceneWhenEnabled);
            Assert.IsFalse(nested.WasRootInAwake);
            yield return null;
            Assert.AreEqual(1, destination.rootCount);
        }

        [UnityTest]
        public IEnumerator MissingOwnersAndUnavailableDestinationsDoNotMoveOrCreateRoots()
        {
            Scene active = SceneManager.GetActiveScene();
            Scene unavailable = CreateTempScene(nameof(unavailable), setActive: false);
            GameObject destroyed = NewGameObject(nameof(destroyed));
            SceneManager.MoveGameObjectToScene(destroyed, unavailable);
            GameObject survivor = NewGameObject(nameof(survivor));
            yield return Unload(unavailable);
            Assert.IsTrue(destroyed == null);
            int roots = active.rootCount;
            GameObject missing = null;
            Assert.IsFalse(missing.KeepInSceneOf(survivor));
            Assert.IsFalse(destroyed.KeepInSceneOf(survivor));
            Assert.IsFalse(survivor.KeepInSceneOf(missing));
            Assert.IsFalse(survivor.KeepInSceneOf(destroyed));
            Assert.AreEqual(active, survivor.scene);
            Assert.IsTrue(active.InstantiateIn(missing) == null);
            Assert.IsTrue(active.InstantiateIn(destroyed) == null);
            Assert.IsTrue(unavailable.InstantiateIn(survivor) == null);
            Assert.IsTrue(default(Scene).InstantiateIn(survivor) == null);
            Assert.IsFalse(unavailable.TryInstantiateIn(survivor, out GameObject result));
            Assert.IsTrue(ReferenceEquals(result, null));
            Assert.IsFalse(active.TryInstantiateIn(destroyed, out result));
            Assert.IsTrue(ReferenceEquals(result, null));
            TextAsset text = Track(new TextAsset(nameof(text)));
            Assert.IsTrue(active.InstantiateIn(text) == null);
            Assert.IsFalse(active.TryInstantiateIn(text, out TextAsset unsupported));
            Assert.IsTrue(ReferenceEquals(unsupported, null));
            Assert.AreEqual(roots, active.rootCount);
            Assert.AreEqual(active, SceneManager.GetActiveScene());
        }

        [UnityTest]
        public IEnumerator DestroyingTheCloneInAwakeReturnsFailureAndClearsTheOutput()
        {
            Scene destination = CreateTempScene(nameof(destination), setActive: false);
            int roots = destination.rootCount;
            GameObject template = NewGameObject(nameof(template));
            GameObject signal = NewGameObject(nameof(signal));
            SceneOwnershipProbe original = template.AddComponent<SceneOwnershipProbe>();
            original.signalBeforeSelfDestruction = signal;

            GameObject result = template;
            Assert.IsFalse(destination.TryInstantiateIn(template, out result));
            Assert.IsTrue(ReferenceEquals(result, null));
            Assert.IsFalse(signal.activeSelf);

            signal.SetActive(true);
            Assert.IsTrue(ReferenceEquals(destination.InstantiateIn(original), null));
            Assert.IsFalse(signal.activeSelf);
            Assert.IsTrue(template != null);
            Assert.IsTrue(original != null);
            yield return null;
            Assert.AreEqual(roots, destination.rootCount);
        }

        [Test]
        public void TryInstantiateInReturnsTheComponentThatWokeInTheDestination()
        {
            Scene active = SceneManager.GetActiveScene();
            Scene destination = CreateTempScene(nameof(destination), setActive: false);
            GameObject template = NewGameObject(nameof(template));
            SceneOwnershipProbe original = template.AddComponent<SceneOwnershipProbe>();

            Assert.IsTrue(destination.TryInstantiateIn(original, out SceneOwnershipProbe copy));
            Assert.IsTrue(copy != null);
            Track(copy.gameObject);
            Assert.AreNotSame(original, copy);
            Assert.AreEqual(destination, copy.SceneInAwake);
            Assert.AreEqual(destination, copy.gameObject.scene);
            Assert.IsTrue(copy.WasRootInAwake);
            Assert.AreEqual(active, template.scene);
            Assert.AreEqual(active, SceneManager.GetActiveScene());
        }

        [Test]
        public void ExistingChildrenStayWithTheirParent()
        {
            Scene destination = CreateTempScene(nameof(destination), setActive: false);
            GameObject owner = NewGameObject(nameof(owner));
            SceneManager.MoveGameObjectToScene(owner, destination);
            GameObject parent = NewGameObject(nameof(parent));
            GameObject child = NewGameObject(nameof(child));
            child.transform.SetParent(parent.transform, false);
            Assert.IsFalse(child.KeepInSceneOf(owner));
            Assert.IsTrue(parent.transform == child.transform.parent);
            Assert.AreEqual(parent.scene, child.scene);
            Assert.IsTrue(parent.KeepInSceneOf(owner));
            Assert.AreEqual(destination, child.scene);
            Assert.IsFalse(child.KeepInSceneOf(owner));
            Assert.IsTrue(parent.transform == child.transform.parent);
        }

        [UnityTest]
        public IEnumerator PersistentOwnerKeepsNewAndExistingRoots()
        {
            GameObject owner = NewGameObject(nameof(owner));
            Object.DontDestroyOnLoad(owner);
            Scene persistent = owner.scene;
            Assert.IsTrue(owner.IsDontDestroyOnLoad());
            GameObject assigned = NewGameObject(nameof(assigned));
            Assert.IsTrue(assigned.KeepInSceneOf(owner));
            Assert.AreEqual(persistent, assigned.scene);
            Assert.IsTrue(assigned.IsDontDestroyOnLoad());
            GameObject original = NewGameObject(nameof(original));
            original.AddComponent<SceneOwnershipProbe>();
            GameObject copy = Track(persistent.InstantiateIn(original));
            Assert.IsTrue(copy != null);
            SceneOwnershipProbe probe = copy.GetComponent<SceneOwnershipProbe>();
            Assert.IsFalse(probe.WasActiveDuringParentChange);
            Assert.AreEqual(persistent, probe.SceneInAwake);
            Assert.AreEqual(persistent, probe.SceneWhenEnabled);
            Assert.IsTrue(probe.WasRootInAwake);
            yield return null;
            Assert.AreEqual(persistent, copy.scene);
            Assert.IsTrue(copy.IsDontDestroyOnLoad());
            Assert.IsTrue(copy.transform.parent == null);
        }

        /// <summary>
        /// Checks that neither the clone nor its children activate during detachment.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void PersistentClonesStayInactiveDuringTheParentChange(bool active)
        {
            Scene current = SceneManager.GetActiveScene();
            GameObject owner = NewGameObject(nameof(owner));
            Object.DontDestroyOnLoad(owner);
            Scene persistent = owner.scene;
            GameObject parent = NewGameObject(nameof(parent));
            parent.SetActive(false);
            GameObject template = NewGameObject(nameof(template));
            template.transform.SetParent(parent.transform, false);
            template.transform.localPosition = new Vector3(2f, 3f, 4f);
            template.SetActive(active);
            SceneOwnershipProbe original = template.AddComponent<SceneOwnershipProbe>();
            GameObject child = NewGameObject(nameof(child));
            child.transform.SetParent(template.transform, false);
            child.AddComponent<SceneOwnershipProbe>();

            SceneOwnershipProbe copy = persistent.InstantiateIn(original);
            Assert.IsTrue(copy != null);
            GameObject root = Track(copy.gameObject);
            SceneOwnershipProbe nested = root
                .transform.GetChild(0)
                .GetComponent<SceneOwnershipProbe>();
            Assert.IsFalse(copy.WasActiveDuringParentChange);
            Assert.IsFalse(nested.WasActiveDuringParentChange);
            Assert.AreEqual(active, root.activeSelf);
            Assert.IsTrue(root.transform.parent == null);
            Assert.AreEqual(template.transform.localPosition, root.transform.localPosition);
            if (!active)
            {
                Assert.IsFalse(copy.SceneInAwake.IsValid());
                Assert.IsFalse(nested.SceneInAwake.IsValid());
                root.SetActive(true);
            }
            Assert.IsTrue(copy.WasRootInAwake);
            Assert.IsFalse(nested.WasRootInAwake);
            Assert.AreEqual(persistent, copy.SceneInAwake);
            Assert.AreEqual(persistent, copy.SceneWhenEnabled);
            Assert.AreEqual(persistent, nested.SceneInAwake);
            Assert.AreEqual(persistent, nested.SceneWhenEnabled);
            Assert.AreEqual(current, copy.ActiveSceneInAwake);
            Assert.AreEqual(current, SceneManager.GetActiveScene());
            Assert.AreEqual(current, template.scene);
            Assert.IsTrue(template.transform.parent == parent.transform);
            Assert.AreEqual(active, template.activeSelf);
            Assert.IsFalse(original.SceneInAwake.IsValid());
        }

        /// <summary>
        /// Checks that losing a clone in Awake leaves no persistent staging object.
        /// </summary>
        [UnityTest]
        public IEnumerator DestroyingTheCloneInAwakeLeavesNoPersistentRoots()
        {
            GameObject owner = NewGameObject(nameof(owner));
            Object.DontDestroyOnLoad(owner);
            Scene persistent = owner.scene;
            int roots = persistent.rootCount;
            GameObject template = NewGameObject(nameof(template));
            SceneOwnershipProbe original = template.AddComponent<SceneOwnershipProbe>();
            original.signalBeforeSelfDestruction = owner;

            bool created = persistent.TryInstantiateIn(template, out GameObject copy);
            Track(copy);
            Assert.IsFalse(created);
            Assert.IsTrue(ReferenceEquals(copy, null));
            Assert.IsFalse(owner.activeSelf);
            owner.SetActive(true);
            SceneOwnershipProbe component = persistent.InstantiateIn(original);
            if (component != null)
            {
                Track(component.gameObject);
            }
            Assert.IsTrue(ReferenceEquals(component, null));
            Assert.IsFalse(owner.activeSelf);
            Assert.IsTrue(original != null);
            yield return null;
            Assert.AreEqual(roots, persistent.rootCount);
        }

        [UnityTest]
        public IEnumerator ARegularSceneNamedDontDestroyOnLoadStillOwnsItsRootsOnReload()
        {
            GameObject persistent = NewGameObject(nameof(persistent));
            Object.DontDestroyOnLoad(persistent);
            for (int pass = 0; pass < 2; ++pass)
            {
                Scene regular = CreateTempScene(nameof(Object.DontDestroyOnLoad), setActive: false);
                GameObject owner = NewGameObject(nameof(owner));
                SceneManager.MoveGameObjectToScene(owner, regular);
                if (pass == 0)
                {
                    UnityExtensions.ResetSceneResidencyCache();
                }
                Assert.IsFalse(owner.IsDontDestroyOnLoad());
                // Repeat before learning the persistent scene so the ordinary scene cache answers.
                Assert.IsFalse(regular.IsPersistentScene());
                Assert.IsTrue(persistent.IsDontDestroyOnLoad());
                Assert.IsFalse(owner.IsDontDestroyOnLoad());
                GameObject assigned = NewGameObject(nameof(assigned));
                Assert.IsTrue(assigned.KeepInSceneOf(owner));
                Assert.AreEqual(regular, assigned.scene);
                GameObject copy = Track(regular.InstantiateIn(assigned));
                Assert.IsTrue(copy != null);
                Assert.AreEqual(regular, copy.scene);
                yield return Unload(regular);
                Assert.IsTrue(assigned == null);
                Assert.IsTrue(copy == null);
            }
        }

        [Test]
        public void AnActiveChildOfAnInactiveParentWakesOnlyOnTheClone()
        {
            Scene destination = CreateTempScene(nameof(destination), setActive: false);
            GameObject parent = NewGameObject(nameof(parent));
            parent.SetActive(false);
            GameObject child = NewGameObject(nameof(child));
            child.transform.SetParent(parent.transform, false);
            SceneOwnershipProbe original = child.AddComponent<SceneOwnershipProbe>();

            SceneOwnershipProbe copy = destination.InstantiateIn(original);
            Assert.IsTrue(copy != null);
            Track(copy.gameObject);
            Assert.IsTrue(copy.gameObject.activeInHierarchy);
            Assert.IsTrue(copy.WasRootInAwake);
            Assert.AreEqual(destination, copy.SceneInAwake);
            Assert.IsTrue(child.activeSelf);
            Assert.IsFalse(child.activeInHierarchy);
            Assert.IsFalse(original.SceneInAwake.IsValid());
            Assert.IsTrue(parent.transform == child.transform.parent);
        }

#if UNITY_EDITOR
        [TestCase(false)]
        [TestCase(true)]
        public void PreviewScenesCannotSupplyOrOwnRuntimeRoots(bool persistentName)
        {
            GameObject persistent = NewGameObject(nameof(persistent));
            Object.DontDestroyOnLoad(persistent);
            GameObject root = NewGameObject(nameof(root));
            GameObject owner = NewGameObject(nameof(owner));
            Scene source = root.scene;
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                if (persistentName)
                {
                    preview.name = nameof(Object.DontDestroyOnLoad);
                    Assert.AreEqual(nameof(Object.DontDestroyOnLoad), preview.name);
                }
                Assert.IsTrue(preview.isLoaded);
                Assert.IsTrue(EditorSceneManager.IsPreviewScene(preview));
                SceneManager.MoveGameObjectToScene(owner, preview);
                Assert.AreEqual(preview, owner.scene);
                int sourceCount = source.rootCount;
                int previewCount = preview.rootCount;

                UnityExtensions.ResetSceneResidencyCache();
                for (int pass = 0; pass < 2; ++pass)
                {
                    Assert.IsFalse(owner.IsDontDestroyOnLoad());
                    Assert.IsFalse(root.KeepInSceneOf(owner));
                    Assert.AreEqual(source, root.scene);
                    Assert.IsFalse(owner.KeepInSceneOf(root));
                    Assert.IsFalse(owner.KeepInSceneOf(owner));
                    Assert.AreEqual(preview, owner.scene);
                    Assert.IsTrue(preview.InstantiateIn(root) == null);
                    Assert.IsTrue(source.InstantiateIn(owner) == null);
                    Assert.IsTrue(source.InstantiateIn(owner.transform) == null);
                    Assert.AreEqual(sourceCount, source.rootCount);
                    Assert.AreEqual(previewCount, preview.rootCount);
                    Assert.IsTrue(persistent.IsDontDestroyOnLoad());
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Assert.IsTrue(root != null);
            Assert.AreEqual(source, root.scene);
        }

        [Test]
        public void APrefabAssetCanSupplyBothGameObjectAndComponentClones()
        {
            const string prefabPath =
                "Packages/com.wallstop-studios.unity-helpers/Tests/Editor/TestAssets/Prefabs/test_prefab_handler.prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            Assert.IsTrue(prefab != null);
            Assert.IsTrue(EditorUtility.IsPersistent(prefab));
            Transform template = prefab.transform;
            bool dirty = EditorUtility.IsDirty(prefab);
            Scene destination = CreateTempScene(nameof(destination), setActive: false);

            GameObject first = destination.InstantiateIn(prefab);
            Assert.IsTrue(first != null);
            Assert.AreEqual(destination, first.scene);
            Assert.IsFalse(EditorUtility.IsPersistent(first));
            Track(first);
            Assert.IsTrue(first.transform.parent == null);
            Transform second = destination.InstantiateIn(template);
            Assert.IsTrue(second != null);
            Assert.AreEqual(destination, second.gameObject.scene);
            Assert.IsFalse(EditorUtility.IsPersistent(second.gameObject));
            Track(second.gameObject);
            Assert.IsTrue(second.parent == null);
            // NUnit compares Transform children as collections. Check the cloned objects directly.
            Assert.IsTrue(first.transform != second);
            Assert.IsTrue(first != second.gameObject);

            Assert.AreEqual(prefabPath, AssetDatabase.GetAssetPath(prefab));
            Assert.IsTrue(template == prefab.transform);
            Assert.IsTrue(template.parent == null);
            Assert.AreEqual(dirty, EditorUtility.IsDirty(prefab));
        }
#endif
    }
}
