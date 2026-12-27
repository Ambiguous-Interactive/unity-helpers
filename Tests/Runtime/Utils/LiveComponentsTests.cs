// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using UnityEngine.TestTools;
    using UnityEngine.TestTools.Constraints;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;
    using AllocationIs = UnityEngine.TestTools.Constraints.Is;
#if !SINGLE_THREADED && !UNITY_WEBGL
    using System.Threading;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
#endif

    [TestFixture]
    [Category("Fast")]
    public sealed class LiveComponentsTests : CommonTestBase
    {
        private readonly HashSet<GameObject> _searchTargets = new();

        private static bool TryFindAnchor(out GameObject anchor)
        {
            foreach (GameObject candidate in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (LiveComponentRegistry.IsAnchor(candidate))
                {
                    anchor = candidate;
                    return true;
                }
            }
            anchor = null;
            return false;
        }

        private static bool WalksScenes<T>()
            where T : class
        {
            if (TryFindAnchor(out GameObject anchor))
            {
                UnityEngine.Object.DestroyImmediate(anchor); // UNH-SUPPRESS: A walk recreates the internal anchor, a search does not.
            }
            List<T> found = new();
            LiveComponents<T>.CopyToAllocating(found);
            Assert.IsNotEmpty(found);
            return TryFindAnchor(out _);
        }

        [SetUp]
        public void ResetRegistrations()
        {
            _searchTargets.Clear();
            Assert.IsTrue(UnityMainThreadGuard.IsInitialized);
            CreateTempScene("LiveRegistryFixture");
            LiveComponentRegistry.OnSubsystemRegistration();
        }

        public override void TearDown()
        {
            try
            {
                base.TearDown();
            }
            finally
            {
#if UNITY_EDITOR
                CleanupTrackedFoldersAndAssets();
#endif
            }
        }

        [Test]
        public void EmptyQueriesClearOutputsAndCallerList()
        {
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.IsFalse(
                LiveComponents<LiveRegistryTestComponent>.TryGetFirst(
                    out LiveRegistryTestComponent first
                )
            );
            Assert.IsTrue(first == null);
            Assert.IsFalse(
                LiveComponents<LiveRegistryTestComponent>.TryGetIn(
                    default,
                    out LiveRegistryTestComponent inScene
                )
            );
            Assert.IsTrue(inScene == null);
            List<LiveRegistryTestComponent> destination = new() { null };
            LiveComponents<LiveRegistryTestComponent>.CopyTo(destination);
            Assert.IsEmpty(destination);
            Assert.DoesNotThrow(() => LiveComponents<LiveRegistryTestComponent>.CopyTo(null));
            List<Canvas> canvases = new() { null };
            LiveComponents<Canvas>.CopyToAllocating(canvases);
            Assert.IsFalse(canvases.Contains(null));
            Assert.DoesNotThrow(() => LiveComponents<Canvas>.CopyToAllocating(null));
        }

        [Test]
        public void NonComponentClassesAreEmptyWithoutCallingUnityDiscovery()
        {
            List<string> destination = new() { "existing" };
            Assert.AreEqual(0, LiveComponents<string>.Count);
            Assert.IsFalse(LiveComponents<string>.TryGetFirst(out string found));
            Assert.IsTrue(found == null);
            Assert.IsFalse(LiveComponents<string>.TryGetIn(SceneManager.GetActiveScene(), out _));
            LiveComponents<string>.CopyTo(destination);
            Assert.IsEmpty(destination);
            destination.Add("existing");
            LiveComponents<string>.CopyToAllocating(destination);
            Assert.IsEmpty(destination);
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(32)]
        public void QueriesDiscoverOnlyMatchingTypesWithoutObjectSetup(int count)
        {
            List<LiveRegistryTestComponent> expected = new(count);
            for (int index = 0; index < count; ++index)
            {
                expected.Add(
                    Track(new GameObject("Discovered")).AddComponent<LiveRegistryTestComponent>()
                );
            }
            Assert.AreEqual(count, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.AreEqual(0, LiveComponents<LiveRegistryDerivedComponent>.Count);
            List<LiveRegistryTestComponent> actual = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(actual);
            CollectionAssert.AreEquivalent(expected, actual);
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetFirst(
                    out LiveRegistryTestComponent first
                )
            );
            Assert.AreSame(actual[0], first);
        }

        [Test]
        public void BaseClassAndInterfaceQueriesIncludeDerivedComponents()
        {
            LiveRegistryTestComponent first = Track(new GameObject("Base"))
                .AddComponent<LiveRegistryTestComponent>();
            LiveRegistryDerivedComponent second = Track(new GameObject("Derived"))
                .AddComponent<LiveRegistryDerivedComponent>();
            List<LiveRegistryTestComponent> classes = new();
            List<ILiveRegistryTestComponent> interfaces = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(classes);
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(interfaces);
            CollectionAssert.AreEquivalent(
                new LiveRegistryTestComponent[] { first, second },
                classes
            );
            CollectionAssert.AreEquivalent(
                new ILiveRegistryTestComponent[] { first, second },
                interfaces
            );
            Assert.AreEqual(1, LiveComponents<LiveRegistryDerivedComponent>.Count);
            Assert.IsTrue(LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(out _));
            Assert.IsTrue(
                LiveComponents<ILiveRegistryTestComponent>.TryGetIn(second.gameObject.scene, out _)
            );
            second.enabled = false;
            Assert.AreEqual(1, LiveComponents<ILiveRegistryTestComponent>.Count);
            UnityEngine.Object.DestroyImmediate(first.gameObject); // UNH-SUPPRESS: Verify interface references obey Unity destruction.
            Assert.IsFalse(LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(out _));
            second.enabled = true;
            Assert.IsTrue(
                LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(
                    out ILiveRegistryTestComponent remaining
                )
            );
            Assert.AreSame(second, remaining);
        }

        [Test]
        public void ThirdPartyComponentsAreDiscoveredWithoutAdapters()
        {
            AudioListener listener = Track(new GameObject("ThirdParty"))
                .AddComponent<AudioListener>();
            Assert.IsTrue(LiveComponents<AudioListener>.TryGetFirst(out AudioListener found));
            Assert.AreSame(listener, found);
            listener.enabled = false;
            Assert.AreEqual(0, LiveComponents<AudioListener>.Count);
            listener.enabled = true;
            Assert.AreEqual(1, LiveComponents<AudioListener>.Count);
        }

        [Test]
        public void NonBehaviourQueriesFilterInactiveObjectsAndExcludeTheInternalAnchor()
        {
            GameObject owner = Track(new GameObject("PlainComponent"));
            List<Transform> actual = new();
            LiveComponents<Transform>.CopyTo(actual);
            Assert.IsTrue(actual.Contains(owner.transform));
            foreach (Transform component in actual)
            {
                Assert.IsFalse(LiveComponentRegistry.IsAnchor(component.gameObject));
            }
            owner.SetActive(false);
            LiveComponents<Transform>.CopyTo(actual);
            Assert.IsFalse(actual.Contains(owner.transform));
            owner.SetActive(true);
            LiveComponents<Transform>.CopyTo(actual);
            Assert.IsTrue(actual.Contains(owner.transform));
            Assert.AreEqual(actual.Count, LiveComponents<Transform>.Count);
            LiveComponentRegistry.OnSubsystemRegistration();
            LiveComponents<Transform>.CopyToAllocating(actual);
            Assert.IsTrue(actual.Contains(owner.transform));
            foreach (Transform component in actual)
            {
                Assert.IsFalse(LiveComponentRegistry.IsAnchor(component.gameObject));
            }
        }

        [Test]
        public void SearchMatchesTheWalkInEveryObjectState()
        {
            GameObject active = CreateSearchTarget("Active");
            GameObject inactive = CreateSearchTarget("Inactive");
            inactive.SetActive(false);
            GameObject child = CreateSearchTarget("ChildOfInactive");
            child.transform.SetParent(inactive.transform);
            GameObject disabled = CreateSearchTarget("Disabled");
            disabled.GetComponent<Canvas>().enabled = false;
            disabled.GetComponent<LiveRegistryTestComponent>().enabled = false;
            List<GameObject> enabled = new() { active };
            if (Application.isPlaying)
            {
                GameObject persistent = CreateSearchTarget("Persistent");
                UnityEngine.Object.DontDestroyOnLoad(persistent);
                GameObject additive = CreateSearchTarget("Additive");
                Scene second = CreateTempScene("LiveRegistryAdditive", setActive: false);
                SceneManager.MoveGameObjectToScene(additive, second);
                enabled.Add(persistent);
                enabled.Add(additive);
            }
            AssertSearchMatchesWalk<Canvas>(enabled);
            AssertSearchMatchesWalk<LiveRegistryTestComponent>(enabled);
            AssertSearchMatchesWalk<ILiveRegistryTestComponent>(enabled);
            enabled.Add(disabled);
            AssertSearchMatchesWalk<SpriteRenderer>(enabled);
            AssertSearchMatchesWalk<Renderer>(enabled);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MixedCallsShareOneDiscoveryOrder(bool search)
        {
            Canvas first = CreateSearchTarget("First").GetComponent<Canvas>();
            AssertCopies(search, first);
            GameObject dormant = CreateSearchTarget("Dormant");
            dormant.SetActive(false);
            AssertCopies(!search, first);
            Canvas last = CreateSearchTarget("Last").GetComponent<Canvas>();
            last.transform.SetSiblingIndex(0);
            AssertCopies(search, first, last);
            dormant.SetActive(true);
            Canvas second = dormant.GetComponent<Canvas>();
            AssertCopies(!search, first, second, last);
            AssertCopies(search, first, second, last);
            UnityEngine.Object.DestroyImmediate(first.gameObject); // UNH-SUPPRESS: Verify both calls forget a destroyed component.
            AssertCopies(search, second, last);
            AssertCopies(!search, second, last);
        }

        [Test]
        public void SearchKeepsKnownObjectsThatUnityLeavesOutOfItsSearch()
        {
            GameObject parent = Track(new GameObject("Parent"));
            Canvas unsaved = CreateSearchTarget("Unsaved").GetComponent<Canvas>();
            unsaved.transform.SetParent(parent.transform);
            AssertCopies(false, unsaved);
            Canvas saved = CreateSearchTarget("Saved").GetComponent<Canvas>();
            AssertCopies(false, unsaved, saved);
            unsaved.gameObject.hideFlags = HideFlags.DontSave;
            unsaved.hideFlags = HideFlags.DontSave;
            List<Canvas> searched = new(UnityObjectExtensions.FindObjectsOfTypeShim<Canvas>(true));
            Assert.IsTrue(searched.Contains(saved));
            Assert.IsFalse(searched.Contains(unsaved));
            AssertCopies(true, unsaved, saved);
            AssertCopies(false, unsaved, saved);
        }

        [Test]
        public void SearchWalksScenesOnlyForTypesUnityFindsSlowly()
        {
            if (!Application.isPlaying)
            {
                Assert.Ignore("Only play mode has the persistent scene that a walk marks.");
            }
            Canvas expected = CreateSearchTarget("Persistent").GetComponent<Canvas>();
            UnityEngine.Object.DontDestroyOnLoad(expected.gameObject);
            Assert.IsFalse(WalksScenes<Canvas>());
            Assert.IsFalse(WalksScenes<Renderer>());
            Assert.IsTrue(WalksScenes<LiveRegistryTestComponent>());
            Assert.IsTrue(WalksScenes<ILiveRegistryTestComponent>());
            Assert.IsTrue(WalksScenes<MonoBehaviour>());
            Assert.IsTrue(WalksScenes<Behaviour>());
            Assert.IsTrue(WalksScenes<Component>());
            LiveComponents<Canvas>.CopyTo(new List<Canvas>());
            Assert.IsTrue(TryFindAnchor(out GameObject anchor));
            Assert.IsFalse(
                LiveComponents<Transform>.TryGetInHierarchy(anchor.transform, out _, true, true)
            );
            List<Transform> matches = new() { expected.transform };
            LiveComponents<Transform>.CopyTo(anchor.transform, matches, true, true);
            Assert.IsEmpty(matches);
        }

        [Test]
        public void LaterSameFrameAdditionsAreVisibleAfterPositiveAndNegativeQueries()
        {
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetFirst(out _));
            GameObject owner = Track(new GameObject("LateComponents"));
            LiveRegistryTestComponent first = owner.AddComponent<LiveRegistryTestComponent>();
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetFirst(
                    out LiveRegistryTestComponent found
                )
            );
            Assert.AreSame(first, found);
            LiveRegistryTestComponent second = owner.AddComponent<LiveRegistryTestComponent>();
            Assert.AreEqual(2, LiveComponents<LiveRegistryTestComponent>.Count);
            List<LiveRegistryTestComponent> actual = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(actual);
            CollectionAssert.AreEqual(new[] { first, second }, actual);
            UnityEngine.Object.DestroyImmediate(first); // UNH-SUPPRESS: Verify a cache miss discovers the surviving component immediately.
            Assert.IsTrue(LiveComponents<LiveRegistryTestComponent>.TryGetFirst(out found));
            Assert.AreSame(second, found);
        }

        [Test]
        public void InstantiatedDescendantsAreDiscoveredInTheSameFrame()
        {
            GameObject parent = Track(new GameObject("Hierarchy"));
            GameObject child = Track(new GameObject("Child"));
            child.transform.SetParent(parent.transform);
            LiveRegistryTestComponent original = child.AddComponent<LiveRegistryTestComponent>();
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            GameObject clone = Track(UnityEngine.Object.Instantiate(parent));
            List<LiveRegistryTestComponent> actual = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(actual);
            CollectionAssert.AreEquivalent(
                new[] { original, clone.GetComponentInChildren<LiveRegistryTestComponent>() },
                actual
            );
        }

        [Test]
        public void AwakeCanQueryItsOwnTypeAfterAnEarlierMiss()
        {
            Assert.IsFalse(LiveComponents<LiveRegistryAwakeProbe>.TryGetFirst(out _));
            LiveRegistryAwakeProbe first = Track(new GameObject("EarlyAwake"))
                .AddComponent<LiveRegistryAwakeProbe>();
            Assert.IsTrue(first.foundSelf);
            Assert.AreEqual(1, first.observedCount);
            LiveRegistryAwakeProbe second = Track(new GameObject("LaterAwake"))
                .AddComponent<LiveRegistryAwakeProbe>();
            Assert.IsTrue(second.foundSelf);
            Assert.AreEqual(2, second.observedCount);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator SceneLoadAwakeDiscoversAllPeersBeforeTheirEnableCallbacks()
        {
            const string path =
                "Packages/com.wallstop-studios.unity-helpers/Tests/Runtime/Scenes/LiveRegistryAwake.unity";
            Assert.AreEqual(0, LiveComponents<LiveRegistryAwakeProbe>.Count);
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                path,
                new LoadSceneParameters(LoadSceneMode.Additive)
            );
            List<LiveRegistryAwakeProbe> actual = new();
            LiveComponents<LiveRegistryAwakeProbe>.CopyTo(actual);
            Assert.AreEqual(2, actual.Count);
            _trackedScenes.Add(actual[0].gameObject.scene);
            foreach (LiveRegistryAwakeProbe probe in actual)
            {
                Assert.IsTrue(probe.foundSelf);
                Assert.AreEqual(2, probe.observedCount);
                Assert.AreEqual(2, probe.searchedPeers);
            }
            yield return SceneManager.UnloadSceneAsync(actual[0].gameObject.scene);
        }
#endif

        [Test]
        public void QueriesTrackEnableDisableAndDestroyWithoutChangingCallbacks()
        {
            GameObject owner = Track(new GameObject("Lifecycle"));
            LiveRegistryTestComponent component = owner.AddComponent<LiveRegistryTestComponent>();
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.AreEqual(1, component.enableCalls);
            component.enabled = false;
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            component.enabled = true;
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            owner.SetActive(false);
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            owner.SetActive(true);
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            UnityEngine.Object.DestroyImmediate(owner); // UNH-SUPPRESS: Exercise native disable and destroy callbacks.
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetFirst(out _));
            Assert.AreEqual(3, component.enableCalls);
            Assert.AreEqual(3, component.disableCalls);
            Assert.AreEqual(1, component.destroyCalls);
        }

        [Test]
        public void InitiallyInactiveComponentsBecomeVisibleWithoutRefresh()
        {
            GameObject owner = Track(new GameObject("InitiallyInactive"));
            owner.SetActive(false);
            LiveRegistryTestComponent component = owner.AddComponent<LiveRegistryTestComponent>();
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetFirst(out _));
            owner.SetActive(true);
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetFirst(
                    out LiveRegistryTestComponent found
                )
            );
            Assert.AreSame(component, found);
        }

        [Test]
        public void FirstDiscoveryOrderSurvivesHierarchyChangesAndDestruction()
        {
            LiveRegistryTestComponent first = Track(new GameObject("First"))
                .AddComponent<LiveRegistryTestComponent>();
            LiveRegistryTestComponent removed = Track(new GameObject("Removed"))
                .AddComponent<LiveRegistryTestComponent>();
            LiveRegistryTestComponent last = Track(new GameObject("Last"))
                .AddComponent<LiveRegistryTestComponent>();
            List<LiveRegistryTestComponent> expected = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(expected);
            last.transform.SetSiblingIndex(0);
            UnityEngine.Object.DestroyImmediate(removed.gameObject); // UNH-SUPPRESS: Verify surviving discovery order after native destruction.
            expected.Remove(removed);
            List<LiveRegistryTestComponent> actual = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(actual);
            CollectionAssert.AreEqual(expected, actual);
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetFirst(
                    out LiveRegistryTestComponent found
                )
            );
            Assert.AreSame(expected[0], found);
            Assert.IsTrue(actual.Contains(first));
        }

        [Test]
        public void SceneQueriesDiscoverAdditionsAndFollowMovedObjects()
        {
            Scene firstScene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                string path = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(
                    "Assets/LiveRegistryScene.unity"
                );
                TrackAssetPath(path);
                Assert.IsTrue(
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(firstScene, path)
                );
            }
#endif
            Scene secondScene = CreateTempScene(
                "LiveRegistrySecond",
                setActive: false,
                additive: true
            );
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetIn(secondScene, out _));
            GameObject owner = Track(new GameObject("Moved"));
            LiveRegistryTestComponent component = owner.AddComponent<LiveRegistryTestComponent>();
            SceneManager.MoveGameObjectToScene(owner, firstScene);
            Assert.IsTrue(LiveComponents<LiveRegistryTestComponent>.TryGetIn(firstScene, out _));
            SceneManager.MoveGameObjectToScene(owner, secondScene);
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetIn(firstScene, out _));
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetIn(
                    secondScene,
                    out LiveRegistryTestComponent moved
                )
            );
            Assert.AreSame(component, moved);
        }

        [UnityTest]
        public IEnumerator UnloadedScenesLoseTheirComponents()
        {
            Scene scene = SceneManager.CreateScene("LiveRegistryUnload");
            GameObject owner = new("UnloadedEntry");
            owner.AddComponent<LiveRegistryTestComponent>();
            SceneManager.MoveGameObjectToScene(owner, scene);
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetIn(scene, out _));
        }

        [UnityTest]
        public IEnumerator PersistentObjectsAddedAfterWarmupRemainVisibleAcrossSceneUnload()
        {
            Assert.AreEqual(0, LiveComponents<LiveRegistryTestComponent>.Count);
            GameObject owner = Track(new GameObject("PersistentEntry"));
            LiveRegistryTestComponent component = owner.AddComponent<LiveRegistryTestComponent>();
            UnityEngine.Object.DontDestroyOnLoad(owner);
            Scene persistent = owner.scene;
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetFirst(
                    out LiveRegistryTestComponent found
                )
            );
            Assert.AreSame(component, found);
            Assert.IsTrue(LiveComponents<LiveRegistryTestComponent>.TryGetIn(persistent, out _));
            Scene temporary = SceneManager.CreateScene("LiveRegistryTemporary");
            yield return SceneManager.UnloadSceneAsync(temporary);
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            LiveComponentRegistry.OnSubsystemRegistration();
            Assert.IsTrue(LiveComponents<LiveRegistryTestComponent>.TryGetFirst(out found));
            Assert.AreSame(component, found);
        }

        [Test]
        public void SubsystemResetRediscoversExistingObjectsAcrossAllQueriedTypes()
        {
            LiveRegistryDerivedComponent component = Track(new GameObject("SurvivingSession"))
                .AddComponent<LiveRegistryDerivedComponent>();
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.AreEqual(1, LiveComponents<ILiveRegistryTestComponent>.Count);
            LiveComponentRegistry.OnSubsystemRegistration();
            Assert.AreEqual(1, LiveComponents<LiveRegistryTestComponent>.Count);
            Assert.IsTrue(
                LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(
                    out ILiveRegistryTestComponent found
                )
            );
            Assert.AreSame(component, found);
        }

        [Test]
        public void HierarchyQueriesFollowTheCurrentOwnerAndSiblingOrder()
        {
            Transform owner = Track(new GameObject("Owner")).transform;
            Transform other = Track(new GameObject("Other")).transform;
            Transform group = Track(new GameObject("Group")).transform;
            group.SetParent(owner);
            LiveRegistryTestComponent outside =
                other.gameObject.AddComponent<LiveRegistryTestComponent>();
            Assert.IsTrue(LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(out _));
            Assert.IsFalse(
                LiveComponents<ILiveRegistryTestComponent>.TryGetInHierarchy(owner, out _)
            );
            Assert.IsFalse(LiveComponents<LiveRegistryTestComponent>.TryGetIn(default, out _));

            LiveRegistryDerivedComponent nested = Track(new GameObject("Nested"))
                .AddComponent<LiveRegistryDerivedComponent>();
            nested.transform.SetParent(group);
            LiveRegistryTestComponent sibling = Track(new GameObject("Sibling"))
                .AddComponent<LiveRegistryTestComponent>();
            sibling.transform.SetParent(owner);
            List<ILiveRegistryTestComponent> actual = new() { outside };
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, actual);
            CollectionAssert.AreEqual(new ILiveRegistryTestComponent[] { nested, sibling }, actual);
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetInHierarchy(
                    owner,
                    out LiveRegistryTestComponent first
                )
            );
            Assert.AreSame(nested, first);

            sibling.transform.SetAsFirstSibling();
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetInHierarchy(owner, out first)
            );
            Assert.AreSame(sibling, first);
            LiveRegistryTestComponent root =
                owner.gameObject.AddComponent<LiveRegistryTestComponent>();
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(root, actual);
            CollectionAssert.AreEqual(
                new ILiveRegistryTestComponent[] { root, sibling, nested },
                actual
            );

            group.SetParent(other);
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, actual);
            CollectionAssert.AreEqual(new ILiveRegistryTestComponent[] { root, sibling }, actual);
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(other, actual);
            CollectionAssert.AreEqual(new ILiveRegistryTestComponent[] { outside, nested }, actual);
            LiveComponentRegistry.OnSubsystemRegistration();
            Assert.IsTrue(
                LiveComponents<LiveRegistryDerivedComponent>.TryGetInHierarchy(
                    other,
                    out LiveRegistryDerivedComponent survivor
                )
            );
            Assert.AreSame(nested, survivor);
            Assert.IsFalse(
                LiveComponents<LiveRegistryDerivedComponent>.TryGetInHierarchy(owner, out _)
            );
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void HierarchyFiltersDisabledComponentsAndInactiveObjectsIndependently(
            bool includeDisabled,
            bool includeInactive
        )
        {
            GameObject root = Track(new GameObject("Root"));
            LiveRegistryTestComponent disabled = root.AddComponent<LiveRegistryTestComponent>();
            disabled.enabled = false;
            LiveRegistryTestComponent enabled = root.AddComponent<LiveRegistryTestComponent>();
            GameObject child = Track(new GameObject("Child"));
            child.transform.SetParent(root.transform);
            LiveRegistryTestComponent inactive = child.AddComponent<LiveRegistryTestComponent>();
            LiveRegistryTestComponent both = child.AddComponent<LiveRegistryTestComponent>();
            both.enabled = false;
            child.SetActive(false);
            List<LiveRegistryTestComponent> expected = new();
            if (includeDisabled)
            {
                expected.Add(disabled);
            }
            expected.Add(enabled);
            if (includeInactive)
            {
                expected.Add(inactive);
                if (includeDisabled)
                {
                    expected.Add(both);
                }
            }
            List<LiveRegistryTestComponent> actual = new();
            LiveComponents<LiveRegistryTestComponent>.CopyTo(
                disabled,
                actual,
                includeDisabled,
                includeInactive
            );
            CollectionAssert.AreEqual(expected, actual);
            Assert.IsTrue(
                LiveComponents<LiveRegistryTestComponent>.TryGetInHierarchy(
                    disabled,
                    out LiveRegistryTestComponent first,
                    includeDisabled,
                    includeInactive
                )
            );
            Assert.AreSame(expected[0], first);
            root.SetActive(false);
            if (!includeInactive)
            {
                expected.Clear();
            }
            LiveComponents<LiveRegistryTestComponent>.CopyTo(
                disabled,
                actual,
                includeDisabled,
                includeInactive
            );
            CollectionAssert.AreEqual(expected, actual);
            Assert.AreEqual(
                includeInactive,
                LiveComponents<LiveRegistryTestComponent>.TryGetInHierarchy(
                    disabled,
                    out first,
                    includeDisabled,
                    includeInactive
                )
            );
            if (includeInactive)
            {
                Assert.AreSame(expected[0], first);
            }
            else
            {
                Assert.IsTrue(first == null);
            }
            List<Transform> transforms = new();
            LiveComponents<Transform>.CopyTo(
                disabled,
                transforms,
                includeDisabled,
                includeInactive
            );
            Assert.AreEqual(includeInactive ? 2 : 0, transforms.Count);
            if (includeInactive)
            {
                Assert.AreSame(root.transform, transforms[0]);
                Assert.AreSame(child.transform, transforms[1]);
            }
        }

        [Test]
        public void HierarchyForgetsRemovedComponentsAndDestroyedOwnersWithoutWaitingAFrame()
        {
            GameObject parent = Track(new GameObject("Parent"));
            Transform owner = parent.transform;
            GameObject child = Track(new GameObject("Child"));
            child.transform.SetParent(owner);
            LiveRegistryTestComponent item = child.AddComponent<LiveRegistryTestComponent>();
            List<ILiveRegistryTestComponent> actual = new();
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, actual);
            Assert.AreSame(item, actual[0]);
            item.enabled = false;
            Assert.IsFalse(
                LiveComponents<ILiveRegistryTestComponent>.TryGetInHierarchy(owner, out _)
            );
            item.enabled = true;
            Assert.IsTrue(
                LiveComponents<ILiveRegistryTestComponent>.TryGetInHierarchy(owner, out _)
            );
            UnityEngine.Object.DestroyImmediate(item); // UNH-SUPPRESS: Check the same-frame query after native removal.
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, actual, true, true);
            Assert.IsEmpty(actual);
            LiveRegistryDerivedComponent next = child.AddComponent<LiveRegistryDerivedComponent>();
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, actual);
            Assert.AreSame(next, actual[0]);
            UnityEngine.Object.DestroyImmediate(parent); // UNH-SUPPRESS: Retain the destroyed owner reference for the query.
            Assert.IsFalse(
                LiveComponents<ILiveRegistryTestComponent>.TryGetInHierarchy(
                    owner,
                    out ILiveRegistryTestComponent missing,
                    true,
                    true
                )
            );
            Assert.IsTrue(missing == null);
            LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, actual, true, true);
            Assert.IsEmpty(actual);
        }

        [Test]
        public void HierarchyRejectsMissingOwnersAndUnsupportedTypes()
        {
            Transform owner = Track(new GameObject("Owner")).transform;
            List<Transform> actual = new() { owner };
            LiveComponents<Transform>.CopyTo(null, actual);
            Assert.IsEmpty(actual);
            Assert.IsFalse(
                LiveComponents<Transform>.TryGetInHierarchy(null, out Transform missing)
            );
            Assert.IsTrue(missing == null);
            LiveComponents<Transform>.CopyTo(owner, null);
            List<string> unsupported = new() { "stale" };
            LiveComponents<string>.CopyTo(owner, unsupported);
            Assert.IsEmpty(unsupported);
            Assert.IsFalse(LiveComponents<string>.TryGetInHierarchy(owner, out string text));
            Assert.IsTrue(text == null);
        }

        [TestCase(1)]
        [TestCase(16)]
        public void WarmHierarchyQueriesReuseStorageAcrossOwners(int count)
        {
            AllocationProbe.IgnoreWhenUnmeasurable();
            Transform owner = Track(new GameObject("Owner")).transform;
            Transform other = Track(new GameObject("Other")).transform;
            for (int index = 0; index < count; ++index)
            {
                GameObject child = Track(new GameObject("Match"));
                child.transform.SetParent(owner);
                child.AddComponent<LiveRegistryDerivedComponent>();
            }
            List<ILiveRegistryTestComponent> results = new(count);
            ILiveRegistryTestComponent[] allocated = null;
            TestDelegate baseline = () =>
                allocated = owner.GetComponentsInChildren<ILiveRegistryTestComponent>();
            TestDelegate query = () =>
            {
                _ = LiveComponents<ILiveRegistryTestComponent>.TryGetInHierarchy(owner, out _);
                LiveComponents<ILiveRegistryTestComponent>.CopyTo(other, results);
                LiveComponents<ILiveRegistryTestComponent>.CopyTo(owner, results);
            };
            baseline();
            query();
            Assert.That(baseline, AllocationIs.AllocatingGCMemory());
            Assert.That(query, AllocationIs.Not.AllocatingGCMemory());
            Assert.AreEqual(count, results.Count);
            CollectionAssert.AreEqual(allocated, results);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(16)]
        public void WarmQueriesAndCompleteCopiesDoNotAllocate(int count)
        {
            AllocationProbe.IgnoreWhenUnmeasurable();
            List<ILiveRegistryTestComponent> destination = new(count);
            for (int index = 0; index < count; ++index)
            {
                Track(new GameObject("AllocationEntry")).AddComponent<LiveRegistryTestComponent>();
            }
            Scene scene = SceneManager.GetActiveScene();
            TestDelegate query = () =>
            {
                LiveComponents<ILiveRegistryTestComponent>.CopyTo(destination);
                LiveComponents<ILiveRegistryTestComponent>.CopyToAllocating(destination);
                _ = LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(out _);
                _ = LiveComponents<ILiveRegistryTestComponent>.TryGetIn(scene, out _);
                _ = LiveComponents<ILiveRegistryTestComponent>.Count;
            };
            query();
            Assert.That(query, AllocationIs.Not.AllocatingGCMemory());
            Assert.AreEqual(count, destination.Count);
        }

#if !SINGLE_THREADED && !UNITY_WEBGL
        [Test]
        public void WorkerAccessDoesNotQueryUnityOrChangeBuffers()
        {
            LiveRegistryTestComponent item = Track(new GameObject("MainThreadEntry"))
                .AddComponent<LiveRegistryTestComponent>();
            List<ILiveRegistryTestComponent> destination = new() { item };
            List<Canvas> canvases = new() { null };
            Exception failure = null;
            bool found = true;
            bool inScene = true;
            bool inHierarchy = true;
            int count = -1;
            Scene scene = item.gameObject.scene;
            Thread worker = ProgressJoin.CreateWorker(() =>
            {
                try
                {
                    found = LiveComponents<ILiveRegistryTestComponent>.TryGetFirst(out _);
                    inScene = LiveComponents<ILiveRegistryTestComponent>.TryGetIn(scene, out _);
                    inHierarchy = LiveComponents<ILiveRegistryTestComponent>.TryGetInHierarchy(
                        item,
                        out _
                    );
                    LiveComponents<Canvas>.CopyTo(item, canvases);
                    count = LiveComponents<ILiveRegistryTestComponent>.Count;
                    LiveComponents<ILiveRegistryTestComponent>.CopyTo(destination);
                    LiveComponents<Canvas>.CopyToAllocating(canvases);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            worker.Start();
            Assert.IsTrue(
                ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(5), out string leak),
                leak
            );
            Assert.IsTrue(failure == null, failure?.ToString());
            Assert.IsFalse(found);
            Assert.IsFalse(inScene);
            Assert.IsFalse(inHierarchy);
            Assert.AreEqual(0, count);
            Assert.AreEqual(1, LiveComponents<ILiveRegistryTestComponent>.Count);
            CollectionAssert.AreEqual(new ILiveRegistryTestComponent[] { item }, destination);
            Assert.AreEqual(1, canvases.Count);
        }
#endif

        private GameObject CreateSearchTarget(string name)
        {
            GameObject owner = Track(new GameObject(name));
            owner.AddComponent<Canvas>();
            owner.AddComponent<SpriteRenderer>();
            owner.AddComponent<LiveRegistryTestComponent>();
            _searchTargets.Add(owner);
            return owner;
        }

        private List<T> CopyTargets<T>(bool search)
            where T : class
        {
            List<T> copied = new();
            if (search)
            {
                LiveComponents<T>.CopyToAllocating(copied);
            }
            else
            {
                LiveComponents<T>.CopyTo(copied);
            }
            // Other fixtures can leave objects of the same type behind.
            copied.RemoveAll(item =>
                !_searchTargets.Contains(((Component)(object)item).gameObject)
            );
            return copied;
        }

        private void AssertCopies(bool search, params Canvas[] expected)
        {
            CollectionAssert.AreEqual(expected, CopyTargets<Canvas>(search));
            Scene scene = expected[0].gameObject.scene;
            Assert.IsTrue(LiveComponents<Canvas>.TryGetIn(scene, out Canvas first));
            Assert.AreSame(expected[0], first);
        }

        private void AssertSearchMatchesWalk<T>(List<GameObject> owners)
            where T : class
        {
            List<T> expected = owners.ConvertAll(owner => owner.GetComponent<T>());
            foreach (bool search in new[] { true, false })
            {
                LiveComponentRegistry.OnSubsystemRegistration();
                List<T> initial = CopyTargets<T>(search);
                CollectionAssert.AreEquivalent(expected, initial);
                CollectionAssert.AreEqual(initial, CopyTargets<T>(!search));
                CollectionAssert.AreEqual(initial, CopyTargets<T>(search));
                int count = LiveComponents<T>.Count;
                List<T> everything = new();
                LiveComponents<T>.CopyTo(everything);
                Assert.AreEqual(everything.Count, count);
            }
        }
    }
}
