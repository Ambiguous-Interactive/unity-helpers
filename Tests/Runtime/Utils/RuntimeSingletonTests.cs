// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// Development-build branches are deliberate contract fixtures.
#pragma warning disable UAC0009

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using System.Collections;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;
#if !UNITY_WEBGL || UNITY_EDITOR
    using System.Threading;
    using System.Threading.Tasks;
#endif

#if WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR && !WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES
    using Sirenix.OdinInspector;
#endif

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class RuntimeSingletonTests : CommonTestBase
    {
        private static readonly Regex RefusalPattern = new(
            $".*{nameof(NeverCreatedSingleton)}.*{nameof(SingletonCreationPolicy.NeverCreate)}.*"
        );

#if !UNITY_WEBGL || UNITY_EDITOR
        private static void AssertCacheMissOnWorker()
        {
            Task.Run(() =>
                {
                    Assert.IsFalse(TestRuntimeSingleton.HasInstance);
                    Assert.IsFalse(
                        TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton instance)
                    );
                    Assert.IsTrue(ReferenceEquals(instance, null));
                    InvalidOperationException failure = Assert.Throws<InvalidOperationException>(
                        () =>
                            _ = TestRuntimeSingleton.Instance
                    );
                    StringAssert.Contains("main thread", failure.Message);
                })
                .GetAwaiter()
                .GetResult();
        }

        private static void CheckConcurrentLookup(TestRuntimeSingleton expected)
        {
            bool hadInstance = TestRuntimeSingleton.HasInstance;
            bool found = TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton snapshot);
            if (!ReferenceEquals(snapshot, found ? expected : null))
            {
                Assert.Fail("TryGetInstance returned an inconsistent snapshot.");
            }

            if (!hadInstance)
            {
                return;
            }

            try
            {
                if (!ReferenceEquals(TestRuntimeSingleton.Instance, expected))
                {
                    Assert.Fail("Instance returned an unchecked cache value.");
                }
            }
            catch (InvalidOperationException ex)
                when (ex.Message.Contains("must be accessed on Unity's main thread"))
            {
                // A clear between HasInstance and Instance is a legitimate cache miss.
            }
        }
#endif

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            RuntimeStateTestUtilities.PrepareForSceneLoad();
            DestroyAll<TestRuntimeSingleton>();
            DestroyAll<PreservableSingleton>();
            DestroyAll<NonPreservableSingleton>();
            DestroyAll<CustomAwakeSingleton>();
            DestroyAll<CustomStartSingleton>();
            DestroyAll<CustomDestroyableSingleton>();
            DestroyAll<ApplicationQuitSingleton>();
            DestroyAll<NeverCreatedSingleton>();
            DestroyAll<UnrecognizedPolicySingleton>();
            DestroyAll<CanonicalRuntimeSingleton>();
            foreach (
                WrongRuntimeSingleton wrong in UnityObjectExtensions.FindObjectsOfTypeShim<WrongRuntimeSingleton>(
                    true
                )
            )
            {
                if (wrong != null)
                {
                    Object.DestroyImmediate(wrong.gameObject); // UNH-SUPPRESS: Test cleanup for singleton instances
                }
            }

            /*
                ClearInstance rearms the once-only warning so LogAssert expectations cannot leak into another
                fixture.
            */
            NeverCreatedSingleton.ClearInstance();

            CustomDestroyableSingleton.destroyWasCalled = false;
            ApplicationQuitSingleton.quitWasCalled = false;
            return;

            void DestroyAll<T>()
                where T : RuntimeSingleton<T>
            {
                foreach (T inst in UnityObjectExtensions.FindObjectsOfTypeShim<T>(true))
                {
                    if (inst != null)
                    {
                        Object.DestroyImmediate(inst.gameObject); // UNH-SUPPRESS: Test cleanup for singleton instances
                    }
                }
            }
        }

        // Refusal warnings are development diagnostics and absent from Release players.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private const int ExpectedRefusalLogCount = 1;
#else
        private const int ExpectedRefusalLogCount = 0;
#endif

        [Test]
        public void HasInstanceReturnsFalseBeforeAccess()
        {
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryGetInstanceDoesNotCreateAnAbsentInstance(bool quitting)
        {
            if (quitting)
            {
                RuntimeStateTestUtilities.SimulateApplicationQuitting();
            }
            try
            {
                Assert.IsFalse(
                    TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton instance)
                );
                Assert.IsTrue(ReferenceEquals(instance, null));
                Assert.IsFalse(TestRuntimeSingleton.HasInstance);
                Assert.AreEqual(0, TestRuntimeSingleton.InitializeCount);
                Assert.AreEqual(
                    0,
                    UnityObjectExtensions.FindObjectsOfTypeShim<TestRuntimeSingleton>(true).Length
                );
            }
            finally
            {
                RuntimeStateTestUtilities.PrepareForSceneLoad();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryGetInstanceReturnsTheAssignedInstanceDuringShutdown(bool quitting)
        {
            TestRuntimeSingleton expected = TestRuntimeSingleton.Instance;
            Track(expected.gameObject);
            if (quitting)
            {
                RuntimeStateTestUtilities.SimulateApplicationQuitting();
            }
            try
            {
                Assert.IsTrue(
                    TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton instance)
                );
                Assert.AreSame(expected, instance);
                Assert.AreEqual(1, TestRuntimeSingleton.InitializeCount);
            }
            finally
            {
                RuntimeStateTestUtilities.PrepareForSceneLoad();
            }
        }

        [Test]
        public void TryGetInstanceDoesNotSearchForAnUncachedSceneInstance()
        {
            TestRuntimeSingleton expected = TestRuntimeSingleton.Instance;
            Track(expected.gameObject);
            TestRuntimeSingleton._instance = null;

            Assert.IsFalse(TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton instance));
            Assert.IsTrue(ReferenceEquals(instance, null));
            Assert.IsTrue(expected != null);
            Assert.IsTrue(ReferenceEquals(TestRuntimeSingleton._instance, null));
        }

        [Test]
        public void TryGetInstanceRejectsAnInstancePendingDestruction()
        {
            TestRuntimeSingleton expected = TestRuntimeSingleton.Instance;
            Track(expected.gameObject);
            ((IRuntimeSingletonLifecycle)expected).MarkPendingDestruction();

#if !UNITY_WEBGL || UNITY_EDITOR
            AssertCacheMissOnWorker();
#endif
            Assert.IsFalse(TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton instance));
            Assert.IsTrue(ReferenceEquals(instance, null));
            Assert.AreSame(expected, TestRuntimeSingleton._instance);
            Assert.IsTrue(expected != null);
        }

        [Test]
        public void TryGetInstanceRejectsADestroyedCachedWrapper()
        {
            TestRuntimeSingleton expected = TestRuntimeSingleton.Instance;
            Track(expected.gameObject);
            Object.DestroyImmediate(expected.gameObject); // UNH-SUPPRESS: destroyed cache is the test subject
            TestRuntimeSingleton._instance = expected;

#if !UNITY_WEBGL || UNITY_EDITOR
            AssertCacheMissOnWorker();
#endif
            Assert.IsFalse(TestRuntimeSingleton.TryGetInstance(out TestRuntimeSingleton instance));
            Assert.IsTrue(ReferenceEquals(instance, null));
            Assert.AreSame(expected, TestRuntimeSingleton._instance);
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        [TestCase(false)]
        [TestCase(true)]
        public void TryGetInstanceCanReadAssignedOrAbsentCacheOnAWorker(bool assigned)
        {
            TestRuntimeSingleton expected = null;
            if (assigned)
            {
                expected = TestRuntimeSingleton.Instance;
                Track(expected.gameObject);
            }

            TestRuntimeSingleton result = Task.Run(() =>
                {
                    bool found = TestRuntimeSingleton.TryGetInstance(
                        out TestRuntimeSingleton instance
                    );
                    Assert.AreEqual(assigned, found);
                    return instance;
                })
                .GetAwaiter()
                .GetResult();

            Assert.AreSame(expected, result);
            Assert.AreEqual(assigned, TestRuntimeSingleton.HasInstance);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WorkerReadsStayConsistentDuringCacheChanges(bool firstSceneLoading)
        {
            TestRuntimeSingleton expected = TestRuntimeSingleton.Instance;
            Track(expected.gameObject);
            long initializeCount = TestRuntimeSingleton.InitializeCount;
            if (firstSceneLoading)
            {
                RuntimeSingletonRegistry.BeginFirstSceneLoad();
            }

            try
            {
                const int phaseCount = 8;
                const int iterationsPerPhase = 512;
                TimeSpan watchdog = TimeSpan.FromSeconds(10);
                using Barrier ready = new(2);
                Task worker = Task.Run(() =>
                {
                    try
                    {
                        for (int phase = 0; phase < phaseCount; ++phase)
                        {
                            Assert.IsTrue(ready.SignalAndWait(watchdog));
                            bool assigned = phase % 2 == 0;
                            Assert.AreEqual(assigned, TestRuntimeSingleton.HasInstance);
                            Assert.AreEqual(
                                assigned,
                                TestRuntimeSingleton.TryGetInstance(
                                    out TestRuntimeSingleton initial
                                )
                            );
                            Assert.IsTrue(ReferenceEquals(initial, assigned ? expected : null));
                            if (assigned)
                            {
                                Assert.IsTrue(
                                    ReferenceEquals(TestRuntimeSingleton.Instance, expected)
                                );
                            }
                            Assert.IsTrue(ready.SignalAndWait(watchdog));

                            for (int i = 0; i < iterationsPerPhase; ++i)
                            {
                                CheckConcurrentLookup(expected);
                            }
                        }
                    }
                    finally
                    {
                        // Release a waiting writer if a worker assertion fails.
                        ready.RemoveParticipant();
                    }
                });

                int completed = 0;
                for (int phase = 0; phase < phaseCount; ++phase)
                {
                    // Hold each alternating state until the worker observes it, then race freely.
                    Volatile.Write(
                        ref TestRuntimeSingleton._instance,
                        phase % 2 == 0 ? expected : null
                    );
                    if (!ready.SignalAndWait(watchdog) || !ready.SignalAndWait(watchdog))
                    {
                        break;
                    }

                    for (int i = 0; i < iterationsPerPhase; ++i)
                    {
                        Volatile.Write(ref TestRuntimeSingleton._instance, null);
                        Volatile.Write(ref TestRuntimeSingleton._instance, expected);
                        Thread.SpinWait(4);
                    }
                    ++completed;
                }
                worker.GetAwaiter().GetResult();
                Assert.AreEqual(phaseCount, completed);
                Assert.AreSame(expected, TestRuntimeSingleton.Instance);
                Assert.AreEqual(initializeCount, TestRuntimeSingleton.InitializeCount);
            }
            finally
            {
                Volatile.Write(ref TestRuntimeSingleton._instance, expected);
                if (firstSceneLoading)
                {
                    RuntimeSingletonRegistry.EndFirstSceneLoad();
                }
            }
        }
#endif

        [Test]
        public void TryGetInstanceDoesNotCreateForNeverCreatePolicy()
        {
            Assert.IsFalse(
                NeverCreatedSingleton.TryGetInstance(out NeverCreatedSingleton instance)
            );
            Assert.IsTrue(ReferenceEquals(instance, null));
            Assert.AreEqual(0, NeverCreatedSingleton.InitializeCount);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void HasInstanceReturnsTrueAfterAccess()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            Assert.IsTrue(TestRuntimeSingleton.HasInstance);
            Assert.IsTrue(instance != null);
        }

        [Test]
        public void InstanceReturnsNonNull()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);
            Assert.IsTrue(instance != null);
        }

        [Test]
        public void ApplicationShutdownRefusesCreationButKeepsAnExistingInstanceAvailable()
        {
            RuntimeStateTestUtilities.SimulateApplicationQuitting();
            try
            {
                Assert.IsTrue(TestRuntimeSingleton.Instance == null);
                Assert.AreEqual(
                    0,
                    UnityObjectExtensions.FindObjectsOfTypeShim<TestRuntimeSingleton>(true).Length
                );

                RuntimeStateTestUtilities.PrepareForSceneLoad();
                TestRuntimeSingleton created = TestRuntimeSingleton.Instance;
                Track(created.gameObject);

                RuntimeStateTestUtilities.SimulateApplicationQuitting();
                Assert.AreSame(created, TestRuntimeSingleton.Instance);
            }
            finally
            {
                RuntimeStateTestUtilities.PrepareForSceneLoad();
            }
        }

        [Test]
        public void ASubclassUsingAnotherSingletonsGenericBaseCannotEnterItsCache()
        {
            LogAssert.Expect(LogType.Error, new Regex(".*WrongRuntimeSingleton.*not assignable.*"));
            GameObject wrongObject = Track(new GameObject(nameof(WrongRuntimeSingleton)));
            wrongObject.SetActive(false);
            WrongRuntimeSingleton wrong = wrongObject.AddComponent<WrongRuntimeSingleton>();
            wrong.InvokeAwakeForTesting();

            Assert.IsTrue(wrong != null);
            Assert.IsFalse(CanonicalRuntimeSingleton.HasInstance);

            CanonicalRuntimeSingleton canonical = CanonicalRuntimeSingleton.Instance;
            Track(canonical.gameObject);

            Assert.AreEqual(typeof(CanonicalRuntimeSingleton), canonical.GetType());
            Assert.AreNotSame(wrong, canonical);
        }

        [Test]
        public void ReturningToEditModeClearsTheShutdownGuardWithoutADomainReload()
        {
            RuntimeStateTestUtilities.SimulateApplicationQuitting();
            Assert.IsTrue(TestRuntimeSingleton.Instance == null);

            RuntimeStateTestUtilities.ReturnToEditMode();
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            Assert.IsTrue(instance != null);
        }

        [Test]
        public void RegistryDescribesLiveSingletonInstancesBeforeClear()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            string description = RuntimeStateTestUtilities.DescribeLiveSingletons();

            StringAssert.Contains(nameof(TestRuntimeSingleton), description);
            StringAssert.Contains(instance.name, description);
            StringAssert.Contains($"#{instance.GetUnityObjectId()}", description);
        }

        [Test]
        public void InstanceReturnsSameObjectOnMultipleAccesses()
        {
            TestRuntimeSingleton instance1 = TestRuntimeSingleton.Instance;
            Track(instance1.gameObject);
            TestRuntimeSingleton instance2 = TestRuntimeSingleton.Instance;

            Assert.AreSame(instance1, instance2);
        }

        [Test]
        public void InstanceIsMonoBehaviour()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            Assert.IsInstanceOf<MonoBehaviour>(instance);
#if WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR && !WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES
            Assert.IsInstanceOf<SerializedMonoBehaviour>(instance);
#elif WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
            Assert.That(instance, Is.Not.InstanceOf<Sirenix.OdinInspector.SerializedMonoBehaviour>());
#endif
        }

        [Test]
        public void InstancePreservesData()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            Assert.AreEqual(42, instance.testValue);
        }

        [Test]
        public void InstanceCreatesGameObjectWithCorrectName()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            Assert.IsTrue(instance != null);
            Assert.AreEqual("TestRuntimeSingleton-Singleton", instance.gameObject.name);
        }

        [Test]
        public void InstanceHasCorrectComponent()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.IsTrue(instance.gameObject.TryGetComponent(out TestRuntimeSingleton component));
            Assert.AreSame(instance, component);
        }

        [UnityTest]
        public IEnumerator InstanceFindsExistingInstanceInScene()
        {
            GameObject existingObject = Track(new GameObject("ExistingTestRuntimeSingleton"));
            TestRuntimeSingleton existing = existingObject.AddComponent<TestRuntimeSingleton>();

            yield return null;

            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.AreSame(existing, instance);
        }

        [UnityTest]
        public IEnumerator PreservableSingletonSurvivesSceneLoad()
        {
            PreservableSingleton instance = PreservableSingleton.Instance;
            Track(instance.gameObject);

            yield return null;

            Assert.IsTrue(instance != null);
            Assert.IsTrue(instance.awakeWasCalled);
            Assert.IsTrue(instance.transform.parent == null);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void PreservableSingletonKeepsAuthoredWorldTransformWhenDetaching(
            int parentTransform
        )
        {
            GameObject parent = Track(new GameObject("Authored singleton parent"));
            parent.SetActive(false);
            parent.transform.position = new Vector3(12f, -7f, 4f);
            if (1 <= parentTransform)
            {
                parent.transform.rotation = Quaternion.Euler(20f, 35f, -15f);
            }
            if (parentTransform == 2)
            {
                parent.transform.localScale = new Vector3(2f, 3f, 4f);
            }
            GameObject authored = Track(new GameObject("Authored persistent singleton"));
            authored.transform.SetParent(parent.transform, worldPositionStays: false);
            authored.transform.localPosition = new Vector3(3f, -2f, 5f);
            authored.transform.localScale = new Vector3(0.5f, 1.5f, 2f);
            PreservableSingleton singleton = authored.AddComponent<PreservableSingleton>();
            Vector3 expectedPosition = authored.transform.position;
            Quaternion expectedRotation = authored.transform.rotation;
            Vector3 expectedScale = authored.transform.lossyScale;

            parent.SetActive(true);

            Assert.IsTrue(singleton.awakeWasCalled);
            Assert.IsTrue(authored.transform.parent == null);
            Assert.That(
                Vector3.Distance(expectedPosition, authored.transform.position),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Quaternion.Angle(expectedRotation, authored.transform.rotation),
                Is.LessThan(0.01f)
            );
            Assert.That(
                Vector3.Distance(expectedScale, authored.transform.lossyScale),
                Is.LessThan(0.0001f)
            );
            Assert.AreEqual("DontDestroyOnLoad", authored.scene.name);
            Assert.AreSame(singleton, PreservableSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator NonPreservableSingletonIsNotDontDestroyOnLoad()
        {
            NonPreservableSingleton instance = NonPreservableSingleton.Instance;
            Track(instance.gameObject);

            yield return null;
            Assert.IsTrue(instance != null);
        }

        [UnityTest]
        public IEnumerator AwakeIsCalledOnceForSingleInstance()
        {
            CustomAwakeSingleton instance = CustomAwakeSingleton.Instance;
            Track(instance.gameObject);

            yield return null;

            Assert.AreEqual(1, instance.awakeCallCount);
        }

        [UnityTest]
        public IEnumerator SecondInstanceIsDestroyedInStart()
        {
            GameObject firstObject = Track(new GameObject("FirstCustomStartSingleton"));
            CustomStartSingleton first = firstObject.AddComponent<CustomStartSingleton>();

            yield return null;

            GameObject secondObject = Track(new GameObject("SecondCustomStartSingleton"));
            CustomStartSingleton second = secondObject.AddComponent<CustomStartSingleton>();

            ExpectError(
                LogType.Error,
                new System.Text.RegularExpressions.Regex(".*Double singleton detected.*")
            );

            yield return null;
            yield return null;

            Assert.IsTrue(first != null);
            Assert.IsTrue(second == null);
        }

        [UnityTest]
        public IEnumerator DuplicateStartRetiresOtherSingletonsBeforeDeferredDestruction(
            [Values(0, 1, 2)] int hierarchy
        )
        {
            CustomStartSingleton first = CustomStartSingleton.Instance;
            Track(first.gameObject);
            yield return null;
            GameObject duplicateObject = Track(new GameObject("Duplicate singleton hierarchy"));
            CustomStartSingleton duplicate = duplicateObject.AddComponent<CustomStartSingleton>();
            GameObject partnerObject =
                hierarchy == 0 ? duplicateObject : Track(new GameObject("Duplicate child"));
            if (hierarchy != 0)
            {
                partnerObject.transform.SetParent(duplicate.transform);
            }
            RuntimeCleanupPartnerSingleton partner =
                partnerObject.AddComponent<RuntimeCleanupPartnerSingleton>();
            Assert.AreSame(partner, RuntimeCleanupPartnerSingleton.Instance);
            if (hierarchy == 2)
            {
                partnerObject.SetActive(false);
            }
            RuntimeCleanupPartnerSingleton replacement = null;
            bool hadPendingInstance = true;
            duplicate.started = () =>
            {
                hadPendingInstance = RuntimeCleanupPartnerSingleton.HasInstance;
                replacement = RuntimeCleanupPartnerSingleton.Instance;
                Track(replacement.gameObject);
            };
            ExpectError(LogType.Error, new Regex(".*Double singleton detected.*"));

            yield return WaitUntilDestroyed(duplicateObject);

            Assert.IsFalse(hadPendingInstance);
            Assert.IsTrue(replacement != null);
            Assert.AreNotSame(partner, replacement);
            Assert.AreSame(replacement, RuntimeCleanupPartnerSingleton.Instance);
            Assert.AreSame(first, CustomStartSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator OnDestroyResetsInstanceReference()
        {
            CustomDestroyableSingleton instance = CustomDestroyableSingleton.Instance;
            Track(instance.gameObject);

            Assert.IsTrue(CustomDestroyableSingleton.HasInstance);

            GameObject gameObject = instance.gameObject;
            Object.Destroy(gameObject); // UNH-SUPPRESS: Test verifies singleton destruction callback

            yield return WaitUntilDestroyed(gameObject);

            Assert.IsTrue(CustomDestroyableSingleton.destroyWasCalled);
            Assert.IsFalse(CustomDestroyableSingleton.HasInstance);
        }

        [UnityTest]
        public IEnumerator InstanceCanBeAccessedAfterDestruction()
        {
            TestRuntimeSingleton instance1 = TestRuntimeSingleton.Instance;
            long instanceId1 = instance1.GetUnityObjectId();
            GameObject gameObject = instance1.gameObject;

            Object.Destroy(gameObject); // UNH-SUPPRESS: Test verifies singleton recreation after destruction

            yield return WaitUntilDestroyed(gameObject);

            TestRuntimeSingleton instance2 = TestRuntimeSingleton.Instance;

            Assert.IsTrue(instance2 != null);
            Assert.AreNotEqual(instanceId1, instance2.GetUnityObjectId());
        }

        [Test]
        public void MultipleTypesHaveIndependentInstances()
        {
            TestRuntimeSingleton instance1 = TestRuntimeSingleton.Instance;
            PreservableSingleton instance2 = PreservableSingleton.Instance;

            Assert.IsTrue(instance1 != null);
            Assert.IsTrue(instance2 != null);
            Assert.AreNotSame(instance1, instance2);
        }

        [Test]
        public void InstancePersistsAcrossAccesses()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            instance.testValue = 123;

            TestRuntimeSingleton sameInstance = TestRuntimeSingleton.Instance;

            Assert.AreEqual(123, sameInstance.testValue);
        }

        [Test]
        public void HasInstanceDoesNotTriggerCreation()
        {
            bool hasInstance = TestRuntimeSingleton.HasInstance;

            Assert.IsFalse(hasInstance);

            TestRuntimeSingleton[] allInstances =
                UnityObjectExtensions.FindObjectsOfTypeShim<TestRuntimeSingleton>(true);
            Assert.AreEqual(0, allInstances.Length);
        }

        [Test]
        public void InstanceWorksWithInheritance()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.IsInstanceOf<RuntimeSingleton<TestRuntimeSingleton>>(instance);
            Assert.IsInstanceOf<MonoBehaviour>(instance);
        }

        [Test]
        public void InstanceCanBeCompared()
        {
            TestRuntimeSingleton instance1 = TestRuntimeSingleton.Instance;
            TestRuntimeSingleton instance2 = TestRuntimeSingleton.Instance;

            Assert.IsTrue(instance1 == instance2);
            Assert.IsFalse(instance1 != instance2);
        }

        [Test]
        public void InstanceHasConsistentHashCode()
        {
            TestRuntimeSingleton instance1 = TestRuntimeSingleton.Instance;
            int hash1 = instance1.GetHashCode();

            TestRuntimeSingleton instance2 = TestRuntimeSingleton.Instance;
            int hash2 = instance2.GetHashCode();

            Assert.AreEqual(hash1, hash2);
        }

        [Test]
        public void InstanceToStringReturnsTypeName()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            string result = instance.ToString();

            Assert.IsTrue(result != null);
            Assert.IsTrue(result.Contains("TestRuntimeSingleton") || 0 < result.Length);
        }

        [Test]
        public void InstanceCanAccessPublicFields()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            instance.testValue = 99;

            Assert.AreEqual(99, instance.testValue);
        }

        [Test]
        public void MultipleAccessesDoNotCreateMultipleInstances()
        {
            TestRuntimeSingleton instance1 = TestRuntimeSingleton.Instance;
            TestRuntimeSingleton instance2 = TestRuntimeSingleton.Instance;
            TestRuntimeSingleton instance3 = TestRuntimeSingleton.Instance;

            Assert.AreSame(instance1, instance2);
            Assert.AreSame(instance2, instance3);

            TestRuntimeSingleton[] allInstances =
                UnityObjectExtensions.FindObjectsOfTypeShim<TestRuntimeSingleton>(true);
            Assert.AreEqual(1, allInstances.Length);
        }

        [Test]
        public void CanAccessInstanceAfterHasInstanceCheck()
        {
            bool hasInstance = TestRuntimeSingleton.HasInstance;
            Assert.IsFalse(hasInstance);

            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Assert.IsTrue(instance != null);

            hasInstance = TestRuntimeSingleton.HasInstance;
            Assert.IsTrue(hasInstance);
        }

        [Test]
        public void InstanceHasCorrectTypeName()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.AreEqual(typeof(TestRuntimeSingleton), instance.GetType());
        }

        [Test]
        public void InstanceCanBeUsedInCollections()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            System.Collections.Generic.List<TestRuntimeSingleton> list = new() { instance };

            Assert.AreEqual(1, list.Count);
            Assert.Contains(instance, list);
        }

        [UnityTest]
        public IEnumerator InstanceGameObjectIsActive()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            yield return null;

            Assert.IsTrue(instance.gameObject.activeSelf);
            Assert.IsTrue(instance.gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator InstanceComponentIsEnabled()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            yield return null;

            Assert.IsTrue(instance.enabled);
        }

        [UnityTest]
        public IEnumerator DisabledInstanceCanBeAccessed()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            instance.enabled = false;

            yield return null;

            TestRuntimeSingleton sameInstance = TestRuntimeSingleton.Instance;

            Assert.AreSame(instance, sameInstance);
            Assert.IsFalse(sameInstance.enabled);
        }

        [UnityTest]
        public IEnumerator InactiveGameObjectInstanceCanBeAccessed()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            instance.gameObject.SetActive(false);

            yield return null;

            TestRuntimeSingleton sameInstance = TestRuntimeSingleton.Instance;

            Assert.AreSame(instance, sameInstance);
            Assert.IsFalse(sameInstance.gameObject.activeSelf);
        }

        [UnityTest]
        public IEnumerator InstanceWithParentCanBeFound()
        {
            GameObject parent = Track(new GameObject("Parent"));
            GameObject childObject = Track(new GameObject("ChildTestRuntimeSingleton"));
            childObject.transform.SetParent(parent.transform);
            TestRuntimeSingleton child = childObject.AddComponent<TestRuntimeSingleton>();

            yield return null;

            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.AreSame(child, instance);
        }

        [UnityTest]
        public IEnumerator SecondInstanceLogsError()
        {
            GameObject firstObject = Track(new GameObject("FirstTestRuntimeSingleton"));
            TestRuntimeSingleton first = firstObject.AddComponent<TestRuntimeSingleton>();

            yield return null;

            GameObject secondObject = Track(new GameObject("SecondTestRuntimeSingleton"));
            TestRuntimeSingleton second = secondObject.AddComponent<TestRuntimeSingleton>();

            ExpectError(
                LogType.Error,
                new System.Text.RegularExpressions.Regex(".*Double singleton detected.*")
            );

            yield return null;
            yield return null;

            Assert.IsTrue(first != null);
            Assert.IsTrue(second == null);
        }

        [UnityTest]
        public IEnumerator OnlyFirstInstanceSurvives()
        {
            GameObject firstObject = Track(new GameObject("First"));
            TestRuntimeSingleton first = firstObject.AddComponent<TestRuntimeSingleton>();
            first.testValue = 100;

            yield return null;

            GameObject secondObject = Track(new GameObject("Second"));
            TestRuntimeSingleton second = secondObject.AddComponent<TestRuntimeSingleton>();
            second.testValue = 200;

            ExpectError(
                LogType.Error,
                new System.Text.RegularExpressions.Regex(".*Double singleton detected.*")
            );

            yield return null;
            yield return null;

            TestRuntimeSingleton survivor = TestRuntimeSingleton.Instance;

            Assert.AreSame(first, survivor);
            Assert.AreEqual(100, survivor.testValue);
        }

        [Test]
        public void StaticInstanceFieldIsAccessible()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.IsTrue(TestRuntimeSingleton._instance != null);
            Assert.AreSame(instance, TestRuntimeSingleton._instance);
        }

        [UnityTest]
        public IEnumerator InstanceSurvivesMultipleFrames()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            long instanceId = instance.GetUnityObjectId();

            for (int i = 0; i < 10; ++i)
            {
                yield return null;
            }

            TestRuntimeSingleton sameInstance = TestRuntimeSingleton.Instance;

            Assert.AreEqual(instanceId, sameInstance.GetUnityObjectId());
        }

        [Test]
        public void InstanceDoesNotHaveDisallowMultipleComponentViolation()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            TestRuntimeSingleton[] components = instance.GetComponents<TestRuntimeSingleton>();

            Assert.AreEqual(1, components.Length);
        }

        [UnityTest]
        public IEnumerator DestroyingNonInstanceDoesNotAffectInstance()
        {
            GameObject realObject = Track(new GameObject("Real"));
            TestRuntimeSingleton real = realObject.AddComponent<TestRuntimeSingleton>();

            yield return null;

            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Assert.AreSame(real, instance);

            GameObject fakeObject = Track(new GameObject("Fake"));
            TestRuntimeSingleton fake = fakeObject.AddComponent<TestRuntimeSingleton>();

            ExpectError(
                LogType.Error,
                new System.Text.RegularExpressions.Regex(".*Double singleton detected.*")
            );

            yield return null;
            yield return null;

            Assert.IsTrue(real != null);
            Assert.IsTrue(TestRuntimeSingleton.HasInstance);
            Assert.AreSame(real, TestRuntimeSingleton.Instance);
        }

        [Test]
        public void NullCheckOnInstanceWorks()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.IsFalse(instance == null);
            Assert.IsTrue(instance != null);
        }

        [UnityTest]
        public IEnumerator InstanceReferenceMatchesStaticField()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            yield return null;

            Assert.AreSame(instance, TestRuntimeSingleton._instance);
        }

        [Test]
        public void HasInstanceImmediatelyTrueAfterInstanceAccess()
        {
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);

            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.IsTrue(TestRuntimeSingleton.HasInstance);
        }

        [UnityTest]
        public IEnumerator ApplicationQuitCallbackWorks()
        {
            ApplicationQuitSingleton instance = ApplicationQuitSingleton.Instance;

            yield return null;

            instance.SendMessage("OnApplicationQuit");

            Assert.IsTrue(ApplicationQuitSingleton.quitWasCalled);
        }

        [UnityTest]
        public IEnumerator PreservableSingletonHasNullParent()
        {
            PreservableSingleton instance = PreservableSingleton.Instance;

            yield return null;

            Assert.IsTrue(instance.transform.parent == null);
        }

        [UnityTest]
        public IEnumerator PreservableSingletonLivesInDontDestroyScene()
        {
            PreservableSingleton instance = PreservableSingleton.Instance;
            Track(instance.gameObject);

            yield return null;

            Assert.AreEqual("DontDestroyOnLoad", instance.gameObject.scene.name);
        }

        [UnityTest]
        public IEnumerator NonPreservableSingletonRemainsInActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            NonPreservableSingleton instance = NonPreservableSingleton.Instance;
            Track(instance.gameObject);

            yield return null;

            Assert.AreEqual(activeScene, instance.gameObject.scene);
        }

        [Test]
        public void InstanceCreationDoesNotThrow()
        {
            Assert.DoesNotThrow(() =>
            {
                TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            });
        }

        [UnityTest]
        public IEnumerator StartIsCalledAfterAwake()
        {
            CustomStartSingleton instance = CustomStartSingleton.Instance;

            Assert.AreEqual(0, instance.startCallCount);

            yield return null;

            Assert.AreEqual(1, instance.startCallCount);
        }

        [UnityTest]
        public IEnumerator ExistingInactiveInstanceIsNotFound()
        {
            GameObject inactiveObject = Track(new GameObject("InactiveTestRuntimeSingleton"));
            inactiveObject.SetActive(false);
            TestRuntimeSingleton inactive = inactiveObject.AddComponent<TestRuntimeSingleton>();

            yield return null;

            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.AreNotSame(inactive, instance);
            Assert.IsTrue(instance.gameObject.activeSelf);

            Object.Destroy(inactiveObject); // UNH-SUPPRESS: Test cleanup for inactive object
            yield return WaitUntilDestroyed(inactiveObject);
        }

        [Test]
        public void GetComponentReturnsCorrectInstance()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            TestRuntimeSingleton component = instance.GetComponent<TestRuntimeSingleton>();

            Assert.AreSame(instance, component);
        }

        [Test]
        public void TryGetComponentReturnsTrue()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            bool found = instance.TryGetComponent(out TestRuntimeSingleton component);

            Assert.IsTrue(found);
            Assert.AreSame(instance, component);
        }

        [UnityTest]
        public IEnumerator InstanceTransformIsAccessible()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            yield return null;

            Assert.IsTrue(instance != null);
            Assert.AreSame(instance.gameObject.transform, instance.transform);
        }

        [Test]
        public void GameObjectTagCanBeModified()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            instance.gameObject.tag = "Untagged";

            Assert.AreEqual("Untagged", instance.gameObject.tag);
        }

        [Test]
        public void GameObjectLayerCanBeModified()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            instance.gameObject.layer = 0;

            Assert.AreEqual(0, instance.gameObject.layer);
        }

        [UnityTest]
        public IEnumerator ComponentCanBeAddedToSingletonGameObject()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Rigidbody rb = instance.gameObject.AddComponent<Rigidbody>();

            yield return null;

            Assert.IsTrue(rb != null);
            Assert.IsTrue(instance.gameObject.TryGetComponent(out Rigidbody foundRb));
            Assert.AreSame(rb, foundRb);

            Object.Destroy(rb); // UNH-SUPPRESS: Test cleanup for added component
            yield return WaitUntilDestroyed(rb);
        }

        [Test]
        public void GameObjectNameMatchesExpectedPattern()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;

            Assert.IsTrue(instance.gameObject.name.Contains("TestRuntimeSingleton"));
            Assert.IsTrue(instance.gameObject.name.Contains("Singleton"));
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        [Test]
        public void InstanceThrowsWhenCreatedFromBackgroundThread()
        {
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            {
                Task.Run(() =>
                    {
                        TestRuntimeSingleton singleton = TestRuntimeSingleton.Instance;
                    })
                    .GetAwaiter()
                    .GetResult();
            });

            Assert.IsTrue(
                exception != null,
                "InvalidOperationException should be thrown for background thread access"
            );
            StringAssert.Contains("main thread", exception.Message);
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
        }

        [Test]
        public void BackgroundThreadCanAccessInstanceAfterMainThreadCreation()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            TestRuntimeSingleton backgroundInstance = null;

            Task.Run(() =>
                {
                    backgroundInstance = TestRuntimeSingleton.Instance;
                })
                .GetAwaiter()
                .GetResult();

            Assert.AreSame(instance, backgroundInstance);
        }
#endif

        [Test]
        public void BackgroundAccessAfterCacheResetDoesNotCreateADuplicate()
        {
            TestRuntimeSingleton authored = TestRuntimeSingleton.Instance;
            Track(authored.gameObject);

            RuntimeSingletonRegistry.ResetAllRegisteredCaches();

#if !UNITY_WEBGL || UNITY_EDITOR
            InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            {
                Task.Run(() =>
                    {
                        _ = TestRuntimeSingleton.Instance;
                    })
                    .GetAwaiter()
                    .GetResult();
            });

            Assert.IsTrue(exception != null);
            StringAssert.Contains("main thread", exception.Message);
#endif
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
            Assert.AreEqual(
                1,
                UnityObjectExtensions.FindObjectsOfTypeShim<TestRuntimeSingleton>(true).Length
            );

            TestRuntimeSingleton recovered = TestRuntimeSingleton.Instance;

            Assert.AreSame(authored, recovered);
            Assert.IsTrue(TestRuntimeSingleton.HasInstance);
        }

        [Test]
        public void ClearInstanceWhenNeverAccessedDoesNotThrow()
        {
            Assert.DoesNotThrow(() => TestRuntimeSingleton.ClearInstance());
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
        }

        [Test]
        public void ClearInstanceWhenCalledTwiceDoesNotThrow()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            Assert.DoesNotThrow(() =>
            {
                TestRuntimeSingleton.ClearInstance();
                TestRuntimeSingleton.ClearInstance();
            });
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
        }

        [UnityTest]
        public IEnumerator ClearInstanceDestroysGameObjectAndClearsReference()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            GameObject gameObject = instance.gameObject;

            TestRuntimeSingleton.ClearInstance();
            /*
                ClearInstance destroys via Object.Destroy (deferred in PlayMode); poll until the wrapper is
                nulled rather than assuming one frame settles it (flaky under CI load).
            */
            yield return WaitUntilDestroyed(gameObject);

            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
            Assert.IsTrue(gameObject == null);
        }

        [UnityTest]
        public IEnumerator ClearInstanceResetsInitializeCount()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            Track(instance.gameObject);

            yield return null;

            Assert.Greater(TestRuntimeSingleton.InitializeCount, 0);

            TestRuntimeSingleton.ClearInstance();
            yield return null;

            Assert.AreEqual(0, TestRuntimeSingleton.InitializeCount);
        }

        [UnityTest]
        public IEnumerator ClearInstanceAllowsFreshInstanceAfterClear()
        {
            TestRuntimeSingleton first = TestRuntimeSingleton.Instance;
            GameObject firstObject = first.gameObject;
            Track(first.gameObject);
            first.testValue = 99;

            TestRuntimeSingleton.ClearInstance();
            // Deferred destroy in PlayMode; poll until the old instance is actually gone.
            yield return WaitUntilDestroyed(firstObject);

            TestRuntimeSingleton second = TestRuntimeSingleton.Instance;
            Track(second.gameObject);

            Assert.IsTrue(first == null);
            Assert.AreNotSame(first, second);
            Assert.AreEqual(42, second.testValue);
        }

        [UnityTest]
        public IEnumerator ClearInstanceAllowsFreshInstanceBeforeDeferredDestruction(
            [Values(false, true)] bool resetCaches,
            [Values(0, 2)] int duplicateCount
        )
        {
            TestRuntimeSingleton first = TestRuntimeSingleton.Instance;
            GameObject firstObject = Track(first.gameObject);
            first.testValue = 99;
            for (int index = 0; index < duplicateCount; ++index)
            {
                GameObject duplicate = Track(new GameObject("Pending duplicate"));
                duplicate.AddComponent<TestRuntimeSingleton>();
            }

            TestRuntimeSingleton.ClearInstance();
            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
            if (resetCaches)
            {
                RuntimeSingletonRegistry.ResetAllRegisteredCaches();
            }
            TestRuntimeSingleton replacement = TestRuntimeSingleton.Instance;
            Track(replacement.gameObject);

            Assert.AreNotSame(first, replacement);
            Assert.AreEqual(42, replacement.testValue);
            if (resetCaches)
            {
                RuntimeSingletonRegistry.ResetAllRegisteredCaches();
                Assert.AreSame(replacement, TestRuntimeSingleton.Instance);
            }
            yield return WaitUntilDestroyed(firstObject);
            Assert.AreSame(replacement, TestRuntimeSingleton.Instance);
            Assert.IsTrue(replacement != null);
        }

        [UnityTest]
        public IEnumerator RepeatedClearsInOneFrameRetireEveryPreviousInstance()
        {
            TestRuntimeSingleton[] cleared = new TestRuntimeSingleton[3];
            GameObject[] clearedObjects = new GameObject[cleared.Length];
            for (int index = 0; index < cleared.Length; ++index)
            {
                TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
                Track(instance.gameObject);
                foreach (TestRuntimeSingleton previous in cleared)
                {
                    Assert.AreNotSame(previous, instance);
                }
                cleared[index] = instance;
                clearedObjects[index] = instance.gameObject;
                TestRuntimeSingleton.ClearInstance();
                Assert.IsFalse(TestRuntimeSingleton.HasInstance);
            }
            TestRuntimeSingleton replacement = TestRuntimeSingleton.Instance;
            Track(replacement.gameObject);
            foreach (GameObject clearedObject in clearedObjects)
            {
                yield return WaitUntilDestroyed(clearedObject);
            }
            Assert.AreSame(replacement, TestRuntimeSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator NeverCreateDoesNotRediscoverAnInstancePendingDestruction(
            [Values(false, true)] bool resetCaches
        )
        {
            GameObject authoredObject = Track(new GameObject("Authored pending singleton"));
            NeverCreatedSingleton authored = authoredObject.AddComponent<NeverCreatedSingleton>();
            Assert.AreSame(authored, NeverCreatedSingleton.Instance);
            NeverCreatedSingleton.ClearInstance();
            Assert.IsFalse(NeverCreatedSingleton.HasInstance);
            if (resetCaches)
            {
                RuntimeSingletonRegistry.ResetAllRegisteredCaches();
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LogAssert.Expect(LogType.Warning, RefusalPattern);
#endif
            Assert.IsTrue(NeverCreatedSingleton.Instance == null);
            Assert.IsFalse(NeverCreatedSingleton.HasInstance);

            GameObject replacementObject = Track(new GameObject("New authored singleton"));
            NeverCreatedSingleton replacement =
                replacementObject.AddComponent<NeverCreatedSingleton>();
            Assert.AreSame(replacement, NeverCreatedSingleton.Instance);
            yield return WaitUntilDestroyed(authoredObject);
            Assert.AreSame(replacement, NeverCreatedSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator ClearingGameObjectRetiresOtherSingletonsInItsHierarchy(
            [Values(0, 1, 2)] int hierarchy,
            [Values(false, true)] bool authoredReplacement
        )
        {
            RuntimeCleanupSingleton first = RuntimeCleanupSingleton.Instance;
            GameObject firstObject = Track(first.gameObject);
            GameObject partnerObject =
                hierarchy == 0 ? firstObject : Track(new GameObject("Child singleton"));
            if (hierarchy != 0)
            {
                partnerObject.transform.SetParent(first.transform);
            }
            RuntimeCleanupPartnerSingleton partner =
                partnerObject.AddComponent<RuntimeCleanupPartnerSingleton>();
            Assert.AreSame(partner, RuntimeCleanupPartnerSingleton.Instance);
            if (hierarchy == 2)
            {
                partnerObject.SetActive(false);
            }

            RuntimeCleanupSingleton.ClearInstance();

            Assert.IsFalse(RuntimeCleanupSingleton.HasInstance);
            Assert.IsFalse(RuntimeCleanupPartnerSingleton.HasInstance);
#if !UNITY_WEBGL || UNITY_EDITOR
            InvalidOperationException workerFailure = Assert.Throws<InvalidOperationException>(() =>
            {
                Task.Run(() => RuntimeCleanupPartnerSingleton.Instance).GetAwaiter().GetResult();
            });
            StringAssert.Contains("main thread", workerFailure.Message);
#endif
            RuntimeCleanupPartnerSingleton replacement;
            if (authoredReplacement)
            {
                GameObject replacementObject = Track(new GameObject("Authored replacement"));
                replacement = replacementObject.AddComponent<RuntimeCleanupPartnerSingleton>();
                Assert.IsTrue(RuntimeCleanupPartnerSingleton.HasInstance);
            }
            else
            {
                replacement = RuntimeCleanupPartnerSingleton.Instance;
                Track(replacement.gameObject);
            }
            Assert.AreNotSame(partner, replacement);
            yield return WaitUntilDestroyed(firstObject);
            Assert.IsTrue(partner == null);
            Assert.AreSame(replacement, RuntimeCleanupPartnerSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator ClearingOwnerDuringAwakeKeepsChildInRetiringHierarchy(
            [Values(false, true)] bool duringPreserve
        )
        {
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject root = Track(owner.gameObject);
            GameObject child = Track(new GameObject(nameof(CallbackRuntimeSingleton)));
            child.SetActive(false);
            child.transform.SetParent(owner.transform);
            CallbackRuntimeSingleton current = child.AddComponent<CallbackRuntimeSingleton>();
            current.clearOwnerOnPreserve = duringPreserve;
            int reports = 0;
            Regex missing = new($"for field '{nameof(current.requiredRenderer)}'");
            if (duringPreserve)
            {
                child.AddComponent<SpriteRenderer>();
            }
            else
            {
                ExpectWallstopLog(LogType.Error, missing);
            }

            bool previousLogging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
            Application.logMessageReceived += ClearOwner;
            try
            {
                child.SetActive(true);
            }
            finally
            {
                Application.logMessageReceived -= ClearOwner;
                WallstopStudiosLogger.SetGlobalLoggingEnabled(previousLogging);
            }

            if (!duringPreserve && !IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.AreEqual(0, reports);
                Assert.AreSame(current, CallbackRuntimeSingleton.Instance);
                Assert.AreSame(owner, RuntimeCleanupSingleton.Instance);
                yield break;
            }
            Assert.AreEqual(duringPreserve ? 0 : 1, reports);
            Assert.IsFalse(RuntimeCleanupSingleton.HasInstance);
            Assert.IsFalse(CallbackRuntimeSingleton.HasInstance);
            bool remainedWithOwner = child.transform.parent == owner.transform;
            yield return WaitUntilDestroyed(root);
            Assert.IsTrue(child == null, "The retired child survived its original owner.");
            Assert.IsTrue(remainedWithOwner);
            Assert.IsTrue(current == null);

            void ClearOwner(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error && missing.IsMatch(message))
                {
                    ++reports;
                    RuntimeCleanupSingleton.ClearInstance();
                }
            }
        }

        [Test]
        public void DestroyingTheSingletonDuringAssignmentLeavesNoCache()
        {
            GameObject child = Track(new GameObject(nameof(CallbackRuntimeSingleton)));
            int reports = 0;
            Regex missing = new($"for field '{nameof(CallbackRuntimeSingleton.requiredRenderer)}'");
            ExpectWallstopLog(LogType.Error, missing);
            bool previousLogging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
            Application.logMessageReceived += RemoveRecipient;
            try
            {
                child.AddComponent<CallbackRuntimeSingleton>();
            }
            finally
            {
                Application.logMessageReceived -= RemoveRecipient;
                WallstopStudiosLogger.SetGlobalLoggingEnabled(previousLogging);
            }

            if (!IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.AreEqual(0, reports);
                Assert.IsTrue(CallbackRuntimeSingleton.HasInstance);
                return;
            }
            Assert.AreEqual(1, reports);
            Assert.IsTrue(child != null);
            Assert.IsFalse(child.TryGetComponent<CallbackRuntimeSingleton>(out _));
            Assert.IsFalse(CallbackRuntimeSingleton.HasInstance);
            Assert.IsTrue(ReferenceEquals(CallbackRuntimeSingleton._instance, null));

            void RemoveRecipient(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error && missing.IsMatch(message))
                {
                    ++reports;
                    CallbackRuntimeSingleton recipient =
                        child.GetComponent<CallbackRuntimeSingleton>();
                    Object.DestroyImmediate(recipient); // UNH-SUPPRESS: The callback must remove the component before Awake resumes.
                }
            }
        }

        [UnityTest]
        public IEnumerator ClearingPrimaryDuringDuplicateReportKeepsSurvivor(
            [Values(false, true)] bool readDuringCallback
        )
        {
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject root = Track(owner.gameObject);
            CustomStartSingleton primary = root.AddComponent<CustomStartSingleton>();
            GameObject other = Track(new GameObject("Surviving singleton"));
            CustomStartSingleton survivor = other.AddComponent<CustomStartSingleton>();
            Assert.AreSame(primary, CustomStartSingleton.Instance);
            Regex duplicate = new("Double singleton detected");
            int reports = 0;
            CustomStartSingleton selected = null;
            LogAssert.Expect(LogType.Error, duplicate);
            Application.logMessageReceived += ClearPrimary;
            try
            {
                survivor.RunStartForTesting();
            }
            finally
            {
                Application.logMessageReceived -= ClearPrimary;
            }

            Assert.AreEqual(1, reports);
            Assert.IsFalse(RuntimeCleanupSingleton.HasInstance);
            if (readDuringCallback)
            {
                Assert.AreSame(survivor, selected);
            }
            yield return WaitUntilDestroyed(root);
            Assert.IsTrue(other != null, "The only remaining singleton was destroyed.");
            Assert.IsTrue(survivor != null);
            Assert.AreSame(survivor, CustomStartSingleton.Instance);

            void ClearPrimary(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error && duplicate.IsMatch(message))
                {
                    ++reports;
                    RuntimeCleanupSingleton.ClearInstance();
                    if (readDuringCallback)
                    {
                        selected = CustomStartSingleton.Instance;
                        if (selected != null)
                        {
                            Track(selected.gameObject);
                        }
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator StartingCopiesKeepOneOwnerAfterThePrimaryIsCleared(
            [Values(false, true)] bool clearDuringReport,
            [Values(0, 1, 2)] int nesting
        )
        {
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject root = Track(owner.gameObject);
            CustomStartSingleton primary = root.AddComponent<CustomStartSingleton>();
            GameObject firstObject = Track(new GameObject("First copy"));
            CustomStartSingleton first = firstObject.AddComponent<CustomStartSingleton>();
            GameObject secondObject = Track(new GameObject("Second copy"));
            CustomStartSingleton second = secondObject.AddComponent<CustomStartSingleton>();
            GameObject branch = NewGameObject("Child of reporting copy");
            branch.transform.SetParent(second.transform);
            branch.transform.position = new Vector3(2f, -4f, 3f);
            branch.transform.rotation = Quaternion.Euler(0f, 15f, 0f);
            RuntimeCleanupPartnerSingleton partner =
                branch.AddComponent<RuntimeCleanupPartnerSingleton>();
            Vector3 position = new Vector3(-2f, 8f, 6f);
            Quaternion rotation = Quaternion.Euler(15f, 35f, 60f);
            first.transform.SetPositionAndRotation(position, rotation);
            if (nesting == 1)
            {
                first.transform.SetParent(branch.transform);
            }
            Assert.AreSame(primary, CustomStartSingleton.Instance);
            Assert.AreSame(partner, RuntimeCleanupPartnerSingleton.Instance);
            Regex duplicate = new("Double singleton detected");
            int reports = 0;
            if (clearDuringReport)
            {
                LogAssert.Expect(LogType.Error, duplicate);
            }
            else
            {
                RuntimeCleanupSingleton.ClearInstance();
            }

            LogAssert.Expect(LogType.Error, duplicate);
            Application.logMessageReceived += ClearPrimary;
            try
            {
                first.RunStartForTesting();
                second.RunStartForTesting();
            }
            finally
            {
                Application.logMessageReceived -= ClearPrimary;
            }

            Assert.AreEqual(clearDuringReport ? 2 : 1, reports);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out CustomStartSingleton survivor));
            Assert.AreSame(first, survivor);
            Assert.IsFalse(RuntimeCleanupPartnerSingleton.HasInstance);
            Assert.IsTrue(first.transform.parent == null);
            Assert.Less(Vector3.Distance(position, first.transform.position), 0.0001f);
            Assert.Less(Quaternion.Angle(rotation, first.transform.rotation), 0.1f);
            yield return WaitUntilDestroyed(root);
            yield return WaitUntilDestroyed(secondObject);
            Assert.IsTrue(root == null);
            Assert.IsTrue(secondObject == null);
            Assert.IsTrue(branch == null);
            Assert.IsTrue(first != null);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out survivor));
            Assert.AreSame(first, survivor);

            void ClearPrimary(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error && duplicate.IsMatch(message))
                {
                    ++reports;
                    if (clearDuringReport && reports == 1)
                    {
                        RuntimeCleanupSingleton.ClearInstance();
                    }
                    else if (nesting == 2)
                    {
                        first.transform.SetParent(branch.transform);
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator InactiveReporterCannotReturnAlongsideAReplacement(
            [Values(false, true)] bool disableParent,
            [Values(false, true)] bool duringDetach
        )
        {
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject original = Track(owner.gameObject);
            CustomStartSingleton primary = original.AddComponent<CustomStartSingleton>();
            yield return null;
            GameObject holder = NewGameObject("Reporter holder");
            GameObject copy = NewGameObject("Reporting copy");
            copy.SetActive(false);
            copy.transform.SetParent(holder.transform);
            CustomStartSingleton reporter = copy.AddComponent<CustomStartSingleton>();
            reporter.stayInScene = true;
            int starts = 0;
            reporter.started = () => ++starts;
            GameObject disabled = disableParent ? holder : copy;
            if (duringDetach)
            {
                original.transform.SetParent(copy.transform);
                primary.detached = RetirePrimary;
            }
            Regex duplicate = new("Double singleton detected");
            LogAssert.Expect(LogType.Error, duplicate);
            Application.logMessageReceived += OnReport;
            try
            {
                // Let Unity consume Start. A manual call would give this copy another chance on enable.
                copy.SetActive(true);
                yield return null;
            }
            finally
            {
                Application.logMessageReceived -= OnReport;
            }

            Assert.AreEqual(1, starts);
            Assert.IsFalse(copy.activeInHierarchy);
            Assert.IsFalse(CustomStartSingleton.HasInstance);
            CustomStartSingleton replacement = NewGameObject("Replacement")
                .AddComponent<CustomStartSingleton>();
            yield return null;
            Assert.AreEqual(1, replacement.startCallCount);
            disabled.SetActive(true);
            yield return null;
            Assert.IsTrue(copy.activeInHierarchy);
            Assert.AreEqual(1, starts);
            Assert.IsTrue(reporter == null);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out CustomStartSingleton kept));
            Assert.AreSame(replacement, kept);

            void OnReport(string message, string stackTrace, LogType type)
            {
                if (!duringDetach && type == LogType.Error && duplicate.IsMatch(message))
                {
                    RetirePrimary();
                }
            }

            void RetirePrimary()
            {
                RuntimeCleanupSingleton.ClearInstance();
                disabled.SetActive(false);
            }
        }

        [UnityTest]
        public IEnumerator ClearingParentDuringAwakeDetachRetiresChild(
            [Values(false, true)] bool replaceStartup
        )
        {
            GameObject parent = NewGameObject("Owner");
            parent.AddComponent<RuntimeCleanupSingleton>();
            GameObject child = NewGameObject("Scene copy");
            child.SetActive(false);
            child.transform.SetParent(parent.transform);
            CustomStartSingleton copy = child.AddComponent<CustomStartSingleton>();
            int calls = 0;
            copy.beforeParentChange = ClearParent;

            if (replaceStartup)
            {
                RuntimeSingletonRegistry.StartPlaySession();
                try
                {
                    parent.AddComponent<CustomStartSingleton>();
                    RuntimeSingletonRegistry.BeginFirstSceneLoad();
                    child.SetActive(true);
                }
                finally
                {
                    RuntimeSingletonRegistry.BeginFirstSceneLoad();
                    RuntimeSingletonRegistry.EndFirstSceneLoad();
                }
            }
            else
            {
                child.SetActive(true);
            }

            Assert.AreEqual(1, calls);
            Assert.IsFalse(CustomStartSingleton.HasInstance);
            yield return WaitUntilDestroyed(parent);
            Assert.IsTrue(parent == null);
            Assert.IsTrue(child == null);

            void ClearParent()
            {
                ++calls;
                RuntimeCleanupSingleton.ClearInstance();
            }
        }

        [UnityTest]
        public IEnumerator ClearingDuplicateDuringDetachRetiresSelectedChild()
        {
            GameObject parent = NewGameObject("Reporting copy");
            parent.AddComponent<RuntimeCleanupSingleton>();
            GameObject child = NewGameObject("Selected copy");
            CustomStartSingleton selected = child.AddComponent<CustomStartSingleton>();
            child.transform.SetParent(parent.transform);
            selected.beforeParentChange = RuntimeCleanupSingleton.ClearInstance;
            CustomStartSingleton duplicate = parent.AddComponent<CustomStartSingleton>();
            LogAssert.Expect(LogType.Error, new Regex("Double singleton detected"));

            duplicate.RunStartForTesting();

            Assert.IsFalse(CustomStartSingleton.HasInstance);
            yield return WaitUntilDestroyed(parent);
            Assert.IsTrue(parent == null);
            Assert.IsTrue(child == null);
        }

        [UnityTest]
        public IEnumerator LookupDuringSceneCopyAssignmentCountsOneInitialization(
            [Values(false, true)] bool useTryGet
        )
        {
            GameObject startup = NewGameObject("Startup");
            startup.AddComponent<SpriteRenderer>();
            GameObject scene = NewGameObject("First scene");
            Regex missing = new($"for field '{nameof(CallbackRuntimeSingleton.requiredRenderer)}'");
            CallbackRuntimeSingleton observed = null;
            CallbackRuntimeSingleton copy;
            int reports = 0;
            bool previousLogging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            RuntimeSingletonRegistry.StartPlaySession();
            try
            {
                startup.AddComponent<CallbackRuntimeSingleton>();
                RuntimeSingletonRegistry.BeginFirstSceneLoad();
                WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
                ExpectWallstopLog(LogType.Error, missing);
                Application.logMessageReceived += ReadDuringAssignment;
                copy = scene.AddComponent<CallbackRuntimeSingleton>();
            }
            finally
            {
                Application.logMessageReceived -= ReadDuringAssignment;
                WallstopStudiosLogger.SetGlobalLoggingEnabled(previousLogging);
                RuntimeSingletonRegistry.BeginFirstSceneLoad();
                RuntimeSingletonRegistry.EndFirstSceneLoad();
            }

            if (IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.AreEqual(1, reports);
                Assert.AreSame(copy, observed);
            }
            else
            {
                Assert.AreEqual(0, reports);
            }
            yield return WaitUntilDestroyed(startup);
            Assert.IsTrue(startup == null);
            Assert.AreSame(copy, CallbackRuntimeSingleton.Instance);
            Assert.AreEqual(1, CallbackRuntimeSingleton.InitializeCount);

            void ReadDuringAssignment(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Error && missing.IsMatch(message))
                {
                    ++reports;
                    if (useTryGet)
                    {
                        CallbackRuntimeSingleton.TryGetInstance(out observed);
                    }
                    else
                    {
                        observed = CallbackRuntimeSingleton.Instance;
                    }
                }
            }
        }

        [UnityTest]
        public IEnumerator StartupSurvivesWhenTheSceneCopyLosesItsOwnerDuringDetachment(
            [Values(false, true)] bool readDuringCallback
        )
        {
            GameObject parent = NewGameObject("Startup");
            GameObject child = NewGameObject("First scene");
            child.SetActive(false);
            child.transform.SetParent(parent.transform);
            child.AddComponent<RuntimeCleanupSingleton>();
            CustomStartSingleton copy = child.AddComponent<CustomStartSingleton>();
            CustomStartSingleton observed = null;
            int detachments = 0;
            copy.detached = RetireSceneCopy;
            CustomStartSingleton startup;
            RuntimeSingletonRegistry.StartPlaySession();
            try
            {
                startup = parent.AddComponent<CustomStartSingleton>();
                RuntimeSingletonRegistry.BeginFirstSceneLoad();
                child.SetActive(true);
            }
            finally
            {
                RuntimeSingletonRegistry.BeginFirstSceneLoad();
                RuntimeSingletonRegistry.EndFirstSceneLoad();
            }

            Assert.AreEqual(1, detachments);
            if (readDuringCallback)
            {
                Assert.AreSame(startup, observed);
            }
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out CustomStartSingleton kept));
            Assert.AreSame(startup, kept);
            yield return WaitUntilDestroyed(child);
            Assert.IsTrue(child == null);
            Assert.IsTrue(startup != null);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out kept));
            Assert.AreSame(startup, kept);
            Assert.AreEqual(1, CustomStartSingleton.InitializeCount);

            void RetireSceneCopy()
            {
                ++detachments;
                RuntimeCleanupSingleton.ClearInstance();
                if (readDuringCallback)
                {
                    observed = CustomStartSingleton.Instance;
                }
            }
        }

        [UnityTest]
        public IEnumerator ReattachingTheSelectedCopyRetiresOnlyTheLosingComponent(
            [Values(false, true)] bool duringStartup,
            [Values(false, true)] bool preserve,
            [Values(false, true)] bool clearImmediately
        )
        {
            Scene origin = CreateTempScene("Singleton origin", setActive: false, additive: true);
            GameObject parent = NewGameObject("Losing parent");
            SceneManager.MoveGameObjectToScene(parent, origin);
            GameObject child = NewGameObject("Selected copy");
            child.SetActive(false);
            CustomStartSingleton selected = child.AddComponent<CustomStartSingleton>();
            selected.stayInScene = !preserve;
            child.transform.SetParent(parent.transform);
            int detachments = 0;
            CustomStartSingleton losing;
            if (duringStartup)
            {
                RuntimeSingletonRegistry.StartPlaySession();
                try
                {
                    losing = parent.AddComponent<CustomStartSingleton>();
                    RuntimeSingletonRegistry.BeginFirstSceneLoad();
                    selected.detached = Reattach;
                    child.SetActive(true);
                }
                finally
                {
                    RuntimeSingletonRegistry.BeginFirstSceneLoad();
                    RuntimeSingletonRegistry.EndFirstSceneLoad();
                }
            }
            else
            {
                child.SetActive(true);
                child.transform.SetParent(parent.transform);
                selected.detached = Reattach;
                losing = parent.AddComponent<CustomStartSingleton>();
                LogAssert.Expect(LogType.Error, new Regex("Double singleton detected"));
                losing.RunStartForTesting();
            }

            Assert.AreEqual(1, detachments);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out CustomStartSingleton kept));
            Assert.AreSame(selected, kept);
            if (clearImmediately)
            {
                CustomStartSingleton.ClearInstance();
                Assert.IsFalse(CustomStartSingleton.HasInstance);
            }

            yield return WaitUntilDestroyed(losing);
            Assert.IsTrue(losing == null);
            yield return SceneManager.UnloadSceneAsync(origin);
            Assert.IsFalse(origin.isLoaded);
            Assert.AreEqual(1, detachments);
            if (clearImmediately)
            {
                Assert.IsTrue(child == null);
                Assert.IsTrue(parent == null);
                yield break;
            }

            Assert.IsTrue(parent != null);
            Assert.IsTrue(selected != null);
            Assert.AreEqual("DontDestroyOnLoad", parent.scene.name);
            Assert.AreEqual(parent.scene, child.scene);
            Assert.AreSame(parent.transform, selected.transform.parent);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out kept));
            Assert.AreSame(selected, kept);

            void Reattach()
            {
                ++detachments;
                if (detachments == 1)
                {
                    child.transform.SetParent(parent.transform);
                }
            }
        }

        [UnityTest]
        public IEnumerator DetachmentRechecksTheNewOwnerBeforeCleanup(
            [Values(false, true)] bool selectAnotherChild
        )
        {
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject original = Track(owner.gameObject);
            CustomStartSingleton first = original.AddComponent<CustomStartSingleton>();
            GameObject parent = NewGameObject("Reporting parent");
            CustomStartSingleton reporter = parent.AddComponent<CustomStartSingleton>();
            original.transform.SetParent(parent.transform);
            GameObject child = NewGameObject("Replacement");
            child.SetActive(false);
            child.transform.SetParent(parent.transform);
            CustomStartSingleton replacement = child.AddComponent<CustomStartSingleton>();
            replacement.stayInScene = true;
            int detachments = 0;
            first.detached = ClearOriginal;
            LogAssert.Expect(LogType.Error, new Regex("Double singleton detected"));

            reporter.RunStartForTesting();

            Assert.AreEqual(1, detachments);
            CustomStartSingleton expected = selectAnotherChild ? replacement : reporter;
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out CustomStartSingleton kept));
            Assert.AreSame(expected, kept);
            yield return WaitUntilDestroyed(original);
            if (selectAnotherChild)
            {
                yield return WaitUntilDestroyed(reporter);
                Assert.IsTrue(reporter == null);
                Assert.AreSame(parent.transform, replacement.transform.parent);
            }

            Assert.IsTrue(original == null);
            Assert.IsTrue(parent != null);
            Assert.IsTrue(expected != null);
            Assert.IsTrue(CustomStartSingleton.TryGetInstance(out kept));
            Assert.AreSame(expected, kept);

            void ClearOriginal()
            {
                ++detachments;
                RuntimeCleanupSingleton.ClearInstance();
                if (selectAnotherChild)
                {
                    child.SetActive(true);
                }
            }
        }

        [UnityTest]
        public IEnumerator RemovingTheReportingComponentKeepsItsGameObject(
            [Values(false, true)] bool duringDetach
        )
        {
            CustomStartSingleton primary = CustomStartSingleton.Instance;
            Track(primary.gameObject);
            GameObject copy = Track(new GameObject("Reporting copy"));
            CustomStartSingleton reporter = copy.AddComponent<CustomStartSingleton>();
            if (duringDetach)
            {
                primary.transform.SetParent(reporter.transform);
                primary.detached = RemoveReporter;
            }
            Regex duplicate = new("Double singleton detected");
            LogAssert.Expect(LogType.Error, duplicate);
            Application.logMessageReceived += OnReport;
            try
            {
                reporter.RunStartForTesting();
            }
            finally
            {
                Application.logMessageReceived -= OnReport;
            }

            Assert.IsTrue(reporter == null);
            yield return null;
            Assert.IsTrue(copy != null);
            Assert.AreSame(primary, CustomStartSingleton.Instance);

            void OnReport(string message, string stackTrace, LogType type)
            {
                if (!duringDetach && type == LogType.Error && duplicate.IsMatch(message))
                {
                    RemoveReporter();
                }
            }

            void RemoveReporter()
            {
                Object.DestroyImmediate(reporter); // UNH-SUPPRESS: Remove only the component before its Start resumes.
            }
        }

        [UnityTest]
        public IEnumerator RemainingDuplicateSurvivesWhenItsPrimaryHierarchyIsPendingDestruction()
        {
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject ownerObject = Track(owner.gameObject);
            CustomStartSingleton primary = ownerObject.AddComponent<CustomStartSingleton>();
            Assert.AreSame(primary, CustomStartSingleton.Instance);
            GameObject survivorObject = Track(new GameObject("Surviving singleton"));
            CustomStartSingleton survivor = survivorObject.AddComponent<CustomStartSingleton>();

            RuntimeCleanupSingleton.ClearInstance();
            survivor.RunStartForTesting();

            Assert.IsTrue(survivor != null);
            Assert.AreSame(survivor, CustomStartSingleton.Instance);
            yield return WaitUntilDestroyed(ownerObject);
            Assert.IsTrue(survivor != null);
            Assert.AreSame(survivor, CustomStartSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator OnDemandCreationDoesNotReturnSingletonClearedDuringAwake()
        {
            CustomAwakeSingleton retired = null;
            GameObject retiredObject = null;
            CustomAwakeSingleton.awakened = instance =>
            {
                CustomAwakeSingleton.awakened = null;
                retired = instance;
                retiredObject = Track(instance.gameObject);
                CustomAwakeSingleton.ClearInstance();
            };
            try
            {
                CustomAwakeSingleton result = CustomAwakeSingleton.Instance;

                Assert.IsTrue(ReferenceEquals(result, null));
                Assert.IsFalse(CustomAwakeSingleton.HasInstance);
                Assert.IsTrue(retired != null);
                CustomAwakeSingleton replacement = CustomAwakeSingleton.Instance;
                Track(replacement.gameObject);
                Assert.AreNotSame(retired, replacement);
                yield return WaitUntilDestroyed(retiredObject);
                Assert.AreSame(replacement, CustomAwakeSingleton.Instance);
            }
            finally
            {
                CustomAwakeSingleton.awakened = null;
            }
        }

        [UnityTest]
        public IEnumerator NeverCreateRecoversSurvivingDuplicateAfterSameFrameRefusal()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LogAssert.Expect(LogType.Warning, RefusalPattern);
#endif
            Assert.IsTrue(NeverCreatedSingleton.Instance == null);
            RuntimeCleanupSingleton owner = RuntimeCleanupSingleton.Instance;
            GameObject ownerObject = Track(owner.gameObject);
            NeverCreatedSingleton primary = ownerObject.AddComponent<NeverCreatedSingleton>();
            Assert.AreSame(primary, NeverCreatedSingleton.Instance);
            GameObject survivorObject = Track(new GameObject("Surviving authored singleton"));
            NeverCreatedSingleton survivor = survivorObject.AddComponent<NeverCreatedSingleton>();

            RuntimeCleanupSingleton.ClearInstance();

            Assert.AreSame(survivor, NeverCreatedSingleton.Instance);
            yield return WaitUntilDestroyed(ownerObject);
            Assert.AreSame(survivor, NeverCreatedSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator RegistryClearAllDestroysRegisteredSingletonInstances()
        {
            TestRuntimeSingleton instance = TestRuntimeSingleton.Instance;
            GameObject gameObject = instance.gameObject;

            RuntimeSingletonRegistry.ClearAllRegisteredInstances();
            // Deferred destroy in PlayMode; poll until the wrapper is nulled (flaky under CI load).
            yield return WaitUntilDestroyed(gameObject);

            Assert.IsFalse(TestRuntimeSingleton.HasInstance);
            Assert.IsTrue(gameObject == null);
        }

        [UnityTest]
        public IEnumerator RegistryStartupResetPreservesAuthoredSingletonInstances()
        {
            GameObject authoredObject = Track(new GameObject("AuthoredNeverCreatedSingleton"));
            NeverCreatedSingleton authored = authoredObject.AddComponent<NeverCreatedSingleton>();
            authored.authoredValue = 31;

            yield return null;

            Assert.AreSame(authored, NeverCreatedSingleton.Instance);

            RuntimeSingletonRegistry.ResetAllRegisteredCaches();

            Assert.IsFalse(NeverCreatedSingleton.HasInstance);
            Assert.IsTrue(authoredObject != null);

            NeverCreatedSingleton recovered = NeverCreatedSingleton.Instance;

            Assert.AreSame(authored, recovered);
            Assert.AreEqual(31, recovered.authoredValue);
        }

        [Test]
        public void ShutdownAfterCacheResetStillFindsAnAuthoredInstance()
        {
            GameObject authoredObject = Track(new GameObject("AuthoredShutdownSingleton"));
            TestRuntimeSingleton authored = authoredObject.AddComponent<TestRuntimeSingleton>();

            RuntimeSingletonRegistry.ResetAllRegisteredCaches();
            RuntimeStateTestUtilities.SimulateApplicationQuitting();
            try
            {
                TestRuntimeSingleton resolved = TestRuntimeSingleton.Instance;

                Assert.AreSame(authored, resolved);
                Assert.AreEqual(
                    1,
                    UnityObjectExtensions.FindObjectsOfTypeShim<TestRuntimeSingleton>(true).Length
                );
            }
            finally
            {
                RuntimeStateTestUtilities.PrepareForSceneLoad();
            }
        }

        [Test]
        public void CreationPolicyDefaultsToCreateOnDemand()
        {
            Assert.AreEqual(
                SingletonCreationPolicy.CreateOnDemand,
                TestRuntimeSingleton.CreationPolicy
            );
        }

        [Test]
        public void CreationPolicyComesFromTheAttribute()
        {
            Assert.AreEqual(
                SingletonCreationPolicy.NeverCreate,
                NeverCreatedSingleton.CreationPolicy
            );
        }

        [Test]
        public void AnUnrecognizedCreationPolicyStillCreates()
        {
            Assert.AreEqual(
                SingletonCreationPolicy.CreateOnDemand,
                UnrecognizedPolicySingleton.CreationPolicy
            );

            UnrecognizedPolicySingleton instance = UnrecognizedPolicySingleton.Instance;
            Track(instance.gameObject);

            Assert.IsTrue(instance != null);
        }

        [Test]
        public void InstanceReturnsNullWhenCreationIsRefused()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LogAssert.Expect(LogType.Warning, RefusalPattern);
#endif
            NeverCreatedSingleton instance = NeverCreatedSingleton.Instance;

            Assert.IsTrue(instance == null);
            Assert.IsFalse(NeverCreatedSingleton.HasInstance);
            Assert.AreEqual(
                0,
                UnityObjectExtensions.FindObjectsOfTypeShim<NeverCreatedSingleton>(true).Length,
                "A refused creation must leave no GameObject behind."
            );
        }

        [Test]
        public void TheRefusalIsReportedOncePerTypeUntilTheInstanceIsCleared()
        {
            int refusals = 0;
            Application.logMessageReceived += CountRefusal;
            try
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                LogAssert.Expect(LogType.Warning, RefusalPattern);
#endif
                for (int i = 0; i < 5; ++i)
                {
                    Assert.IsTrue(NeverCreatedSingleton.Instance == null);
                }

                Assert.AreEqual(ExpectedRefusalLogCount, refusals);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
                LogAssert.Expect(LogType.Warning, RefusalPattern);
#endif
                NeverCreatedSingleton.ClearInstance();
                Assert.IsTrue(NeverCreatedSingleton.Instance == null);

                Assert.AreEqual(ExpectedRefusalLogCount * 2, refusals);
            }
            finally
            {
                Application.logMessageReceived -= CountRefusal;
            }

            return;

            void CountRefusal(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && RefusalPattern.IsMatch(condition))
                {
                    ++refusals;
                }
            }
        }

        /// <summary>
        /// A refusal is remembered so the scene-wide search does not repeat on every access. That is
        /// only sound because an instance cannot appear without <c>Awake</c> assigning the cache, so
        /// this drives exactly that sequence: refuse, then add one, then ask again.
        /// </summary>
        [UnityTest]
        public IEnumerator AnInstanceCreatedAfterARefusalIsStillServed()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            LogAssert.Expect(LogType.Warning, RefusalPattern);
#endif
            Assert.IsTrue(NeverCreatedSingleton.Instance == null);

            GameObject lateObject = Track(new GameObject("LateNeverCreatedSingleton"));
            NeverCreatedSingleton late = lateObject.AddComponent<NeverCreatedSingleton>();
            late.authoredValue = 23;

            yield return null;

            Assert.AreSame(late, NeverCreatedSingleton.Instance);
            Assert.AreEqual(23, NeverCreatedSingleton.Instance.authoredValue);
        }

        [UnityTest]
        public IEnumerator AnAuthoredInstanceIsServedWhenCreationIsRefused()
        {
            GameObject authoredObject = Track(new GameObject("AuthoredNeverCreatedSingleton"));
            NeverCreatedSingleton authored = authoredObject.AddComponent<NeverCreatedSingleton>();
            authored.authoredValue = 11;

            yield return null;

            /*
                Dropping the cache simulates scene reload; creation policy must still permit lookup of authored
                instances.
            */
            NeverCreatedSingleton._instance = null;

            NeverCreatedSingleton instance = NeverCreatedSingleton.Instance;

            Assert.AreSame(authored, instance);
            Assert.AreEqual(11, instance.authoredValue);
            Assert.IsTrue(NeverCreatedSingleton.HasInstance);
        }
    }
}
