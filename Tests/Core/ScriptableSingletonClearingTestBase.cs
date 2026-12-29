// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
    using System;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    /// <summary>Shares singleton cleanup contracts between editor and runtime fixtures.</summary>
    public abstract class ScriptableSingletonClearingTestBase : CommonTestBase
    {
        private static void Clear(bool global)
        {
            if (global)
            {
                ScriptableObjectSingletonRegistry.ClearAllInstances();
            }
            else
            {
                ClearingScriptableSingleton.ClearInstance();
            }
        }

        [TearDown]
        public void ResetSingletonCaches()
        {
            ClearingScriptableSingleton.ClearInstance();
            ClearingPeerScriptableSingleton.ClearInstance();
            ValueEqualScriptableSingleton.ClearInstance();
        }

        [TestCase(false, true, TestName = "AssetSelection.EqualSettings.Forward")]
        [TestCase(true, true, TestName = "AssetSelection.EqualSettings.Reverse")]
        [TestCase(false, false, TestName = "AssetSelection.DifferentSettings.Forward")]
        [TestCase(true, false, TestName = "AssetSelection.DifferentSettings.Reverse")]
        public void DuplicateSelectionIgnoresAssetValueEquality(bool reverse, bool equalSettings)
        {
            ValueEqualScriptableSingleton first =
                CreateScriptableObject<ValueEqualScriptableSingleton>();
            ValueEqualScriptableSingleton second =
                CreateScriptableObject<ValueEqualScriptableSingleton>();
            first.setting = 1;
            second.setting = equalSettings ? 1 : 2;
            first.name = reverse ? "Entry2" : "Entry10";
            second.name = reverse ? "Entry10" : "Entry2";
            ValueEqualScriptableSingleton expected = reverse ? first : second;
            Assert.AreEqual(equalSettings, first.Equals(second));
            first.comparisons = 0;
            second.comparisons = 0;
            Regex warning = new(
                "Found multiple ScriptableSingletons of type "
                    + nameof(ValueEqualScriptableSingleton)
            );
            LogAssert.Expect(LogType.Warning, warning);

            ValueEqualScriptableSingleton selected = ValueEqualScriptableSingleton.Instance;

            Assert.AreSame(expected, selected);
            Assert.IsTrue(ValueEqualScriptableSingleton.HasInstance);
            Assert.IsTrue(
                ValueEqualScriptableSingleton.TryGetInstance(
                    out ValueEqualScriptableSingleton cached
                )
            );
            Assert.AreSame(expected, cached);
            Assert.AreSame(expected, ValueEqualScriptableSingleton.Instance);
            Assert.Zero(first.comparisons);
            Assert.Zero(second.comparisons);
        }

        [TestCase(false, true, TestName = "AssetSelection.DestroyLater.KeepsFirst")]
        [TestCase(true, false, TestName = "AssetSelection.DestroyFirst.UsesLater")]
        [TestCase(true, true, TestName = "AssetSelection.DestroyAll.Retries")]
        public void DuplicateWarningCanDestroyCandidates(bool destroyFirst, bool destroyLater)
        {
            ClearingScriptableSingleton first =
                CreateScriptableObject<ClearingScriptableSingleton>();
            ClearingScriptableSingleton later =
                CreateScriptableObject<ClearingScriptableSingleton>();
            first.name = "Entry2";
            later.name = "Entry10";
            Regex warning = new(
                "Found multiple ScriptableSingletons of type " + nameof(ClearingScriptableSingleton)
            );
            LogAssert.Expect(LogType.Warning, warning);
            int warnings = 0;
            ClearingScriptableSingleton selected;
            Application.logMessageReceived += DestroyCandidates;
            try
            {
                selected = ClearingScriptableSingleton.Instance;
            }
            finally
            {
                Application.logMessageReceived -= DestroyCandidates;
            }

            Assert.AreEqual(1, warnings);
            Assert.AreEqual(destroyFirst, first == null);
            Assert.AreEqual(destroyLater, later == null);
            ClearingScriptableSingleton expected;
            if (destroyFirst && destroyLater)
            {
                Assert.IsTrue(ReferenceEquals(selected, null));
                Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
                Assert.IsFalse(
                    ClearingScriptableSingleton.TryGetInstance(
                        out ClearingScriptableSingleton missing
                    )
                );
                Assert.IsTrue(ReferenceEquals(missing, null));
                expected = CreateScriptableObject<ClearingScriptableSingleton>();
            }
            else
            {
                expected = destroyFirst ? later : first;
                Assert.AreSame(expected, selected);
            }

            Assert.AreSame(expected, ClearingScriptableSingleton.Instance);
            Assert.IsTrue(ClearingScriptableSingleton.HasInstance);
            Assert.IsTrue(
                ClearingScriptableSingleton.TryGetInstance(out ClearingScriptableSingleton cached)
            );
            Assert.AreSame(expected, cached);

            void DestroyCandidates(string message, string stackTrace, LogType type)
            {
                if (type != LogType.Warning || !warning.IsMatch(message))
                {
                    return;
                }

                ++warnings;
                if (destroyFirst)
                {
                    Object.DestroyImmediate(first); // UNH-SUPPRESS: Simulates destruction during the duplicate warning.
                }
                if (destroyLater)
                {
                    Object.DestroyImmediate(later); // UNH-SUPPRESS: Simulates destruction during the duplicate warning.
                }
            }
        }

        [Test]
        public void DestroyedInstanceCannotReloadInsideItsClearCallback(
            [Values(false, true)] bool global
        )
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton replacement = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
                original
            );
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
            ClearingScriptableSingleton observed = replacement;
            original.clearing = () =>
            {
                Object.DestroyImmediate(original); // UNH-SUPPRESS: Verifies reload refusal after destruction inside cleanup.
                observed = ClearingScriptableSingleton.Instance;
            };

            Clear(global);

            Assert.IsTrue(ReferenceEquals(observed, null));
            Assert.IsFalse(ClearingScriptableSingleton._lazyInstance.IsValueCreated);
            Assert.AreSame(replacement, ClearingScriptableSingleton.Instance);
        }

        [Test]
        public void LiveInstanceRemainsAvailableInsideItsClearCallback(
            [Values(false, true)] bool global
        )
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
                original
            );
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
            ClearingScriptableSingleton observed = null;
            original.clearing = () =>
            {
                observed = ClearingScriptableSingleton.Instance;
                ClearingScriptableSingleton.ClearInstance();
            };

            Clear(global);

            Assert.AreSame(original, observed);
            Assert.IsFalse(ClearingScriptableSingleton._lazyInstance.IsValueCreated);
        }

        [Test]
        public void GlobalClearDoesNotLoadAnUncachedSingletonFromACallback()
        {
            ClearingPeerScriptableSingleton replacement = Track(
                ScriptableObject.CreateInstance<ClearingPeerScriptableSingleton>()
            );
            int loads = 0;
            Lazy<ClearingPeerScriptableSingleton> pending = new(() =>
            {
                ++loads;
                return replacement;
            });
            ClearingPeerScriptableSingleton observed = replacement;
            Action callback = () =>
            {
                ClearingPeerScriptableSingleton._lazyInstance = pending;
                observed = ClearingPeerScriptableSingleton.Instance;
            };
            ScriptableObjectSingletonRegistry.Register(callback);
            try
            {
                ScriptableObjectSingletonRegistry.ClearAllInstances();
                Assert.AreEqual(0, loads);
                Assert.IsTrue(ReferenceEquals(observed, null));
                Assert.IsFalse(pending.IsValueCreated);
            }
            finally
            {
                ScriptableObjectSingletonRegistry.Unregister(callback);
            }
            ClearingPeerScriptableSingleton._lazyInstance = pending;
            Assert.AreSame(replacement, ClearingPeerScriptableSingleton.Instance);
            Assert.AreEqual(1, loads);
        }

        [Test]
        public void ReentrantGlobalClearInvokesEachCallbackOnceAndCanRunAgain()
        {
            int calls = 0;
            bool requesting = false;
            Action callback = () =>
            {
                ++calls;
                bool wasRequesting = requesting;
                if (wasRequesting)
                {
                    return;
                }

                requesting = true;
                try
                {
                    ScriptableObjectSingletonRegistry.ClearAllInstances();
                }
                finally
                {
                    requesting = wasRequesting;
                }
            };
            ScriptableObjectSingletonRegistry.Register(callback);
            try
            {
                ScriptableObjectSingletonRegistry.ClearAllInstances();
                Assert.AreEqual(1, calls);
                ScriptableObjectSingletonRegistry.ClearAllInstances();
                Assert.AreEqual(2, calls);
            }
            finally
            {
                ScriptableObjectSingletonRegistry.Unregister(callback);
            }
        }

        [TestCase(false, false, TestName = "AssetLoad.Direct.Missing")]
        [TestCase(false, true, TestName = "AssetLoad.Direct.Live")]
        [TestCase(true, false, TestName = "AssetLoad.ViaPeer.Missing")]
        [TestCase(true, true, TestName = "AssetLoad.ViaPeer.Live")]
        public void RecursiveReadCannotFaultOrPublishAnUnfinishedLoad(bool viaPeer, bool found)
        {
            ClearingScriptableSingleton asset = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingPeerScriptableSingleton peer = Track(
                ScriptableObject.CreateInstance<ClearingPeerScriptableSingleton>()
            );
            ClearingScriptableSingleton expected = found ? asset : null;
            ClearingScriptableSingleton nested = asset;
            int loads = 0;
            int peerLoads = 0;
            int reads = 0;
            void ReadWhileLoading()
            {
                ++reads;
                Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
                Assert.IsFalse(ClearingScriptableSingleton.TryGetInstance(out _));
                nested = ClearingScriptableSingleton.Instance;
                Assert.IsTrue(ReferenceEquals(ClearingScriptableSingleton.Instance, null));
            }

            ClearingPeerScriptableSingleton._lazyInstance =
                new Lazy<ClearingPeerScriptableSingleton>(() =>
                {
                    ++peerLoads;
                    ReadWhileLoading();
                    return peer;
                });
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
            {
                ++loads;
                if (viaPeer)
                {
                    Assert.AreSame(peer, ClearingPeerScriptableSingleton.Instance);
                }
                else
                {
                    ReadWhileLoading();
                }

                return expected;
            });

            Assert.AreSame(expected, ClearingScriptableSingleton.Instance);
            Assert.IsTrue(ReferenceEquals(nested, null));
            Assert.AreEqual(
                found,
                ClearingScriptableSingleton.TryGetInstance(out ClearingScriptableSingleton cached)
            );
            Assert.AreSame(expected, cached);
            Assert.AreSame(expected, ClearingScriptableSingleton.Instance);
            Assert.AreEqual(1, loads);
            Assert.AreEqual(1, reads);
            Assert.AreEqual(viaPeer ? 1 : 0, peerLoads);
        }

        [Test]
        public void FailedAssetLoadStillPropagatesAndReleasesTheRecursionGuard()
        {
            InvalidOperationException expected = new("Loader failed");
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
                throw expected
            );
            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
            {
                _ = ClearingScriptableSingleton.Instance;
            });
            Assert.AreSame(expected, actual);
            Assert.IsFalse(ClearingScriptableSingleton.TryGetInstance(out _));

            ClearingScriptableSingleton.ClearInstance();
            ClearingScriptableSingleton replacement = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
                replacement
            );
            Assert.AreSame(replacement, ClearingScriptableSingleton.Instance);
        }

        [Test]
        public void ClearDuringFirstLoadDoesNotPublishTheRetiredValue()
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
            {
                ClearingScriptableSingleton.ClearInstance();
                Assert.IsTrue(ReferenceEquals(ClearingScriptableSingleton.Instance, null));
                Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
                return original;
            });

            ClearingScriptableSingleton observed = ClearingScriptableSingleton.Instance;

            Assert.IsTrue(ReferenceEquals(observed, null));
            Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
        }

        [Test]
        public void DestroyDuringFirstLoadReturnsNull()
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
            {
                Object.DestroyImmediate(original); // UNH-SUPPRESS: Verifies publication after destruction during loading.
                return original;
            });

            Assert.IsTrue(ReferenceEquals(ClearingScriptableSingleton.Instance, null));
            Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
        }

        [Test]
        public void CallbackExceptionStillReleasesClearState([Values(false, true)] bool global)
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
                original
            );
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
            original.clearing = () =>
            {
                original.clearing = null;
                throw new InvalidOperationException(
                    nameof(CallbackExceptionStillReleasesClearState)
                );
            };
            LogAssert.Expect(
                LogType.Exception,
                new Regex(nameof(CallbackExceptionStillReleasesClearState))
            );

            Clear(global);

            Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
        }

        [Test]
        public void IndividualClearAllowsOtherSingletonTypesToLoad()
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingPeerScriptableSingleton other = Track(
                ScriptableObject.CreateInstance<ClearingPeerScriptableSingleton>()
            );
            ClearingScriptableSingleton._lazyInstance = new Lazy<ClearingScriptableSingleton>(() =>
                original
            );
            ClearingPeerScriptableSingleton._lazyInstance =
                new Lazy<ClearingPeerScriptableSingleton>(() => other);
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
            ClearingPeerScriptableSingleton observed = null;
            original.clearing = () => observed = ClearingPeerScriptableSingleton.Instance;

            ClearingScriptableSingleton.ClearInstance();

            Assert.AreSame(other, observed);
            Assert.IsTrue(ClearingPeerScriptableSingleton.HasInstance);
        }

        [Test]
        public void GlobalCallbackFailureDoesNotSkipOtherCallbacksOrPoisonLaterClears()
        {
            int calls = 0;
            Action failing = () =>
                throw new InvalidOperationException(
                    nameof(GlobalCallbackFailureDoesNotSkipOtherCallbacksOrPoisonLaterClears)
                );
            Action succeeding = () => ++calls;
            ScriptableObjectSingletonRegistry.Register(failing);
            ScriptableObjectSingletonRegistry.Register(succeeding);
            try
            {
                LogAssert.Expect(
                    LogType.Exception,
                    new Regex(
                        nameof(GlobalCallbackFailureDoesNotSkipOtherCallbacksOrPoisonLaterClears)
                    )
                );
                ScriptableObjectSingletonRegistry.ClearAllInstances();
                Assert.AreEqual(1, calls);
                ScriptableObjectSingletonRegistry.Unregister(failing);
                ScriptableObjectSingletonRegistry.ClearAllInstances();
                Assert.AreEqual(2, calls);
            }
            finally
            {
                ScriptableObjectSingletonRegistry.Unregister(failing);
                ScriptableObjectSingletonRegistry.Unregister(succeeding);
            }
        }

        [Test]
        public void ShutdownRepairsDestroyedCacheWithoutLoading()
        {
            ClearingScriptableSingleton original = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            ClearingScriptableSingleton replacement = Track(
                ScriptableObject.CreateInstance<ClearingScriptableSingleton>()
            );
            Lazy<ClearingScriptableSingleton> cached = new(() => original);
            ClearingScriptableSingleton._lazyInstance = cached;
            Assert.AreSame(original, ClearingScriptableSingleton.Instance);
            Object.DestroyImmediate(original); // UNH-SUPPRESS: Verifies cache repair without loading during shutdown.
            RuntimeStateTestUtilities.SimulateApplicationQuitting();
            try
            {
                Assert.IsTrue(ReferenceEquals(ClearingScriptableSingleton.Instance, null));
                Assert.AreNotSame(cached, ClearingScriptableSingleton._lazyInstance);
                Assert.IsFalse(ClearingScriptableSingleton._lazyInstance.IsValueCreated);
                Assert.IsFalse(ClearingScriptableSingleton.HasInstance);
            }
            finally
            {
                RuntimeStateTestUtilities.PrepareForSceneLoad();
            }
            Assert.AreSame(replacement, ClearingScriptableSingleton.Instance);
        }
    }
}
