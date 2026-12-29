// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;
#if !UNITY_WEBGL || UNITY_EDITOR
    using System.Threading.Tasks;
#endif

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SingletonAutoLoaderTests : CommonTestBase
    {
        private static readonly RuntimeInitializeLoadType[] RuntimeLoadTypes =
        {
            RuntimeInitializeLoadType.AfterAssembliesLoaded,
            RuntimeInitializeLoadType.BeforeSplashScreen,
            RuntimeInitializeLoadType.BeforeSceneLoad,
            RuntimeInitializeLoadType.AfterSceneLoad,
            RuntimeInitializeLoadType.SubsystemRegistration,
        };

        /* The order in which Unity runs them. */
        private static readonly RuntimeInitializeLoadType[] StartupPhases =
        {
            RuntimeInitializeLoadType.SubsystemRegistration,
            RuntimeInitializeLoadType.AfterAssembliesLoaded,
            RuntimeInitializeLoadType.BeforeSplashScreen,
            RuntimeInitializeLoadType.BeforeSceneLoad,
        };

        private static readonly Type[] StartupTypes =
        {
            typeof(RuntimeSingletonRegistry),
            typeof(ScriptableObjectSingletonRegistry),
            typeof(SingletonAutoLoader),
        };

        private static void RunStartup(
            bool reverseOrder,
            params AttributeMetadataCache.AutoLoadSingletonEntry[] entries
        )
        {
            foreach (RuntimeInitializeLoadType phase in StartupPhases)
            {
                // The last startup method opens the scene load after the entries of its phase.
                bool isLastPhase = phase == RuntimeInitializeLoadType.BeforeSceneLoad;
                if (isLastPhase)
                {
                    ExecuteEntries(phase, entries);
                }

                RunStartupMethods(phase, reverseOrder);
                if (!isLastPhase)
                {
                    ExecuteEntries(phase, entries);
                }
            }
        }

        /*
            Unity finds these methods by their attribute and does not define an order inside a phase. The
            test does the same with reflection, because the phase of each method is what it checks.
        */
        private static void RunStartupMethods(RuntimeInitializeLoadType phase, bool reverseOrder)
        {
            List<MethodInfo> methods = new();
            foreach (Type type in StartupTypes)
            {
                foreach (
                    MethodInfo method in type.GetMethods(
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
                    )
                )
                {
                    RuntimeInitializeOnLoadMethodAttribute attribute =
                        method.GetCustomAttribute<RuntimeInitializeOnLoadMethodAttribute>();
                    if (attribute != null && attribute.loadType == phase)
                    {
                        methods.Add(method);
                    }
                }
            }

            if (reverseOrder)
            {
                methods.Reverse();
            }

            foreach (MethodInfo method in methods)
            {
                _ = method.Invoke(null, null);
            }
        }

        private static AttributeMetadataCache.AutoLoadSingletonEntry CreateRuntimeEntry<T>(
            RuntimeInitializeLoadType loadType = RuntimeInitializeLoadType.BeforeSplashScreen
        )
        {
            return new AttributeMetadataCache.AutoLoadSingletonEntry(
                typeof(T).AssemblyQualifiedName,
                SingletonAutoLoadKind.Runtime,
                loadType
            );
        }

        private static AttributeMetadataCache.AutoLoadSingletonEntry CreateScriptableEntry<T>(
            RuntimeInitializeLoadType loadType = RuntimeInitializeLoadType.BeforeSplashScreen
        )
        {
            return new AttributeMetadataCache.AutoLoadSingletonEntry(
                typeof(T).AssemblyQualifiedName,
                SingletonAutoLoadKind.ScriptableObject,
                loadType
            );
        }

        private static void ClearLoaderCaches()
        {
            lock (SingletonAutoLoader._loaderBuildLock)
            {
                SingletonAutoLoader._cachedLoaders.Clear();
                SingletonAutoLoader._runtimeInstanceProperties.Clear();
                SingletonAutoLoader._scriptableInstanceProperties.Clear();
            }
            lock (SingletonAutoLoader._executionLock)
            {
                SingletonAutoLoader._executedLoadTypes.Clear();
            }
        }

        private static void ExecuteEntries(
            RuntimeInitializeLoadType loadType,
            params AttributeMetadataCache.AutoLoadSingletonEntry[] entries
        )
        {
            SingletonAutoLoader.ExecuteEntries(
                entries,
                loadType,
                enforceSingleExecution: false,
                requirePlayMode: false
            );
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            // Reset static caches so each test emits the warning its LogAssert expectation consumes.
            ClearLoaderCaches();
            AutoRuntimeSingleton.ClearForTests();
            AutoScriptableSingleton.ClearForTests();
            RuntimeMismatchSingleton.ClearForTests();
            ScriptableMismatchSingleton.ClearForTests();
        }

        [TearDown]
        public void FinishStartup()
        {
            RuntimeSingletonRegistry.BeginFirstSceneLoad();
            RuntimeSingletonRegistry.EndFirstSceneLoad();
        }

        [Test]
        public void LoadedRuntimeSingletonIsKeptUntilTheFirstScene(
            [Values(
                RuntimeInitializeLoadType.SubsystemRegistration,
                RuntimeInitializeLoadType.AfterAssembliesLoaded,
                RuntimeInitializeLoadType.BeforeSplashScreen,
                RuntimeInitializeLoadType.BeforeSceneLoad
            )]
                RuntimeInitializeLoadType loadType,
            [Values(false, true)] bool reverseOrder
        )
        {
            RunStartup(reverseOrder, CreateRuntimeEntry<AutoRuntimeSingleton>(loadType));

            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton loaded));
            Track(loaded.gameObject);
            Assert.AreEqual(1, AutoRuntimeSingleton.AwakenCount);
            Assert.AreEqual(1, AutoRuntimeSingleton.InitializeCount);

#if !UNITY_WEBGL || UNITY_EDITOR
            Task<AutoRuntimeSingleton> workerAccess = Task.Run(() => AutoRuntimeSingleton.Instance);
            Assert.AreSame(loaded, workerAccess.GetAwaiter().GetResult());
#endif
        }

        [Test]
        public void LoadedScriptableSingletonIsKeptUntilTheFirstScene(
            [Values(
                RuntimeInitializeLoadType.SubsystemRegistration,
                RuntimeInitializeLoadType.AfterAssembliesLoaded,
                RuntimeInitializeLoadType.BeforeSplashScreen,
                RuntimeInitializeLoadType.BeforeSceneLoad
            )]
                RuntimeInitializeLoadType loadType,
            [Values(false, true)] bool reverseOrder
        )
        {
            AutoScriptableSingleton asset = Track(
                ScriptableObject.CreateInstance<AutoScriptableSingleton>()
            );
            asset.hideFlags = HideFlags.DontSave;
            RunStartup(reverseOrder, CreateScriptableEntry<AutoScriptableSingleton>(loadType));

            Assert.IsTrue(
                AutoScriptableSingleton.TryGetInstance(out AutoScriptableSingleton loaded)
            );
            Assert.AreSame(asset, loaded);
        }

        /* A startup method of the game can run before the ones of this package. */
        [Test]
        public void InstanceCreatedBeforeTheResetIsKept([Values(false, true)] bool reverseOrder)
        {
            AutoRuntimeSingleton created = AutoRuntimeSingleton.Instance;
            Track(created.gameObject);
            RunStartup(reverseOrder);

            Assert.AreEqual(Application.isPlaying, AutoRuntimeSingleton.HasInstance);
            Assert.AreEqual(Application.isPlaying ? 1 : 0, AutoRuntimeSingleton.InitializeCount);
            Assert.AreSame(created, AutoRuntimeSingleton.Instance);
        }

        [Test]
        public void SecondPlaySessionWithoutDomainReloadLoadsANewInstance(
            [Values(false, true)] bool reverseOrder
        )
        {
            AttributeMetadataCache.AutoLoadSingletonEntry entry =
                CreateRuntimeEntry<AutoRuntimeSingleton>();
            RunStartup(reverseOrder, entry);
            AutoRuntimeSingleton first = AutoRuntimeSingleton.Instance;
            Object.DestroyImmediate(first.gameObject); // UNH-SUPPRESS: Leaving play mode destroys it
            RuntimeStateTestUtilities.ReturnToEditMode();

            RunStartup(reverseOrder, entry);
            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton second));
            Track(second.gameObject);
            Assert.AreNotSame(first, second);
            Assert.AreEqual(2, AutoRuntimeSingleton.AwakenCount);
            Assert.AreEqual(1, AutoRuntimeSingleton.InitializeCount);
        }

        [Test]
        public void InstanceOfAnEarlierPlaySessionIsForgotten(
            [Values(false, true)] bool reverseOrder
        )
        {
            AutoRuntimeSingleton leftOver = AutoRuntimeSingleton.Instance;
            Track(leftOver.gameObject);
            RuntimeStateTestUtilities.ReturnToEditMode();

            RunStartup(reverseOrder);
            Assert.IsFalse(AutoRuntimeSingleton.HasInstance);
            Assert.AreEqual(0, AutoRuntimeSingleton.InitializeCount);
        }

        /* The scene copy holds the values that the author entered in the Inspector. */
        [UnityTest]
        public IEnumerator CopyInTheFirstSceneReplacesTheStartupInstance(
            [Values(
                RuntimeInitializeLoadType.SubsystemRegistration,
                RuntimeInitializeLoadType.AfterAssembliesLoaded,
                RuntimeInitializeLoadType.BeforeSplashScreen,
                RuntimeInitializeLoadType.BeforeSceneLoad
            )]
                RuntimeInitializeLoadType loadType,
            [Values(false, true)] bool isCreatedByTheGame
        )
        {
            foreach (RuntimeInitializeLoadType phase in StartupPhases)
            {
                if (phase == loadType && isCreatedByTheGame)
                {
                    // A startup method of the game that ran before the ones of this package.
                    _ = AutoRuntimeSingleton.Instance;
                }
                else if (phase == loadType && phase == RuntimeInitializeLoadType.BeforeSceneLoad)
                {
                    ExecuteEntries(phase, CreateRuntimeEntry<AutoRuntimeSingleton>(phase));
                }

                RunStartupMethods(phase, reverseOrder: false);
                if (phase == loadType)
                {
                    ExecuteEntries(phase, CreateRuntimeEntry<AutoRuntimeSingleton>(phase));
                }
            }

            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton startup));
            Track(startup.gameObject);

            AutoRuntimeSingleton sceneCopy = Track(new GameObject("Scene copy"))
                .AddComponent<AutoRuntimeSingleton>();
            Assert.AreSame(sceneCopy, AutoRuntimeSingleton.Instance);
            Assert.AreEqual(1, AutoRuntimeSingleton.InitializeCount);
            RunStartupMethods(RuntimeInitializeLoadType.AfterSceneLoad, reverseOrder: false);

            yield return null;
            yield return null;
            Assert.IsTrue(startup == null);
            Assert.IsTrue(sceneCopy != null);
            Assert.AreSame(sceneCopy, AutoRuntimeSingleton.Instance);
        }

        /*
            Unity loads the objects of the first scene before the last startup phase, and activates all of them
            before the first one awakes.
        */
        [UnityTest]
        public IEnumerator ObjectThatAwakesBeforeTheSceneCopyGetsTheCopy(
            [Values(false, true)] bool isCopyFirst,
            [Values(false, true)] bool usesTryGetInstance
        )
        {
            GameObject scene = Track(new GameObject("Scene"));
            scene.SetActive(false);
            GameObject copyOwner = Track(new GameObject("Scene copy"));
            GameObject listenerOwner = Track(new GameObject("Listener"));
            (isCopyFirst ? copyOwner : listenerOwner).transform.SetParent(scene.transform);
            (isCopyFirst ? listenerOwner : copyOwner).transform.SetParent(scene.transform);
            AutoRuntimeSingleton sceneCopy = copyOwner.AddComponent<AutoRuntimeSingleton>();
            AutoRuntimeSingletonListener listener =
                listenerOwner.AddComponent<AutoRuntimeSingletonListener>();
            listener.usesTryGetInstance = usesTryGetInstance;

            RunStartup(reverseOrder: false, CreateRuntimeEntry<AutoRuntimeSingleton>());
            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton startup));
            Track(startup.gameObject);
            Assert.AreNotSame(sceneCopy, startup);
            scene.SetActive(true);
            RunStartupMethods(RuntimeInitializeLoadType.AfterSceneLoad, reverseOrder: false);

            Assert.AreSame(sceneCopy, listener.found);
            Assert.AreSame(sceneCopy, AutoRuntimeSingleton.Instance);
            Assert.AreEqual(1, AutoRuntimeSingleton.InitializeCount);
            yield return null;
            yield return null;
            Assert.IsTrue(startup == null);
            Assert.IsTrue(sceneCopy != null);
            Assert.AreSame(sceneCopy, AutoRuntimeSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator CopyBelowTheStartupInstanceSurvivesTheReplacement()
        {
            RunStartup(reverseOrder: false, CreateRuntimeEntry<AutoRuntimeSingleton>());
            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton startup));
            Track(startup.gameObject);
            GameObject copyOwner = Track(new GameObject("Copy"));
            copyOwner.SetActive(false);
            AutoRuntimeSingleton copy = copyOwner.AddComponent<AutoRuntimeSingleton>();
            copyOwner.transform.SetParent(startup.transform);
            copyOwner.SetActive(true);

            Assert.IsTrue(AutoRuntimeSingleton.HasInstance);
            Assert.AreSame(copy, AutoRuntimeSingleton.Instance);
            yield return null;
            yield return null;
            Assert.IsTrue(startup == null);
            Assert.IsTrue(copy != null);
            Assert.AreSame(copy, AutoRuntimeSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator OnlyTheFirstCopyInTheFirstSceneReplacesTheStartupInstance()
        {
            RunStartup(reverseOrder: false, CreateRuntimeEntry<AutoRuntimeSingleton>());
            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton startup));
            Track(startup.gameObject);

            LogAssert.Expect(LogType.Error, new Regex("Double singleton detected"));
            AutoRuntimeSingleton first = Track(new GameObject("First copy"))
                .AddComponent<AutoRuntimeSingleton>();
            AutoRuntimeSingleton second = Track(new GameObject("Second copy"))
                .AddComponent<AutoRuntimeSingleton>();

            yield return null;
            yield return null;
            Assert.IsTrue(startup == null);
            Assert.IsTrue(second == null);
            Assert.AreSame(first, AutoRuntimeSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator CopyInALaterSceneIsDestroyedAsADuplicate()
        {
            RunStartup(reverseOrder: false, CreateRuntimeEntry<AutoRuntimeSingleton>());
            RunStartupMethods(RuntimeInitializeLoadType.AfterSceneLoad, reverseOrder: false);
            Assert.IsTrue(AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton loaded));
            Track(loaded.gameObject);

            LogAssert.Expect(LogType.Error, new Regex("Double singleton detected"));
            GameObject sceneCopy = Track(new GameObject("Scene copy"));
            sceneCopy.AddComponent<AutoRuntimeSingleton>();
            Assert.AreSame(loaded, AutoRuntimeSingleton.Instance);

            yield return null;
            yield return null;
            Assert.IsTrue(sceneCopy == null);
            Assert.IsTrue(loaded != null);
            Assert.AreSame(loaded, AutoRuntimeSingleton.Instance);
        }

        [UnityTest]
        public IEnumerator AutoLoaderInitializesRuntimeSingletons()
        {
            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                CreateRuntimeEntry<AutoRuntimeSingleton>()
            );

            yield return null;

            Assert.IsTrue(AutoRuntimeSingleton.HasInstance);
            Assert.GreaterOrEqual(AutoRuntimeSingleton.AwakenCount, 1);
            Track(AutoRuntimeSingleton.Instance.gameObject);
        }

        [UnityTest]
        public IEnumerator AutoLoaderInitializesScriptableSingletons()
        {
            AutoScriptableSingleton instance =
                ScriptableObject.CreateInstance<AutoScriptableSingleton>();
            instance.name = nameof(AutoScriptableSingleton);
            instance.hideFlags = HideFlags.DontSave;
            Track(instance);

            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                CreateScriptableEntry<AutoScriptableSingleton>()
            );

            yield return null;

            Assert.IsTrue(AutoScriptableSingleton.HasInstance);
            Assert.GreaterOrEqual(AutoScriptableSingleton.CreatedCount, 1);
        }

        [UnityTest]
        public IEnumerator AutoLoaderRuntimeEntryRespectsActualPlayMode()
        {
            bool isPlaying = Application.isPlaying;
            SingletonAutoLoader.ExecuteEntries(
                new[] { CreateRuntimeEntry<AutoRuntimeSingleton>() },
                RuntimeInitializeLoadType.BeforeSplashScreen,
                enforceSingleExecution: false,
                requirePlayMode: true
            );

            yield return null;

            Assert.AreEqual(isPlaying, AutoRuntimeSingleton.HasInstance);
            Assert.AreEqual(
                isPlaying,
                SingletonAutoLoader._cachedLoaders.ContainsKey(
                    typeof(AutoRuntimeSingleton).AssemblyQualifiedName
                )
            );
            if (isPlaying)
            {
                Assert.GreaterOrEqual(AutoRuntimeSingleton.AwakenCount, 1);
                Track(AutoRuntimeSingleton.Instance.gameObject);
            }
            else
            {
                Assert.AreEqual(0, AutoRuntimeSingleton.AwakenCount);
            }
        }

        [UnityTest]
        public IEnumerator AutoLoaderScriptableEntryRespectsActualPlayMode()
        {
            AutoScriptableSingleton instance = Track(
                ScriptableObject.CreateInstance<AutoScriptableSingleton>()
            );
            instance.hideFlags = HideFlags.DontSave;
            AutoScriptableSingleton.ClearForTests();
            bool isPlaying = Application.isPlaying;
            SingletonAutoLoader.ExecuteEntries(
                new[] { CreateScriptableEntry<AutoScriptableSingleton>() },
                RuntimeInitializeLoadType.BeforeSplashScreen,
                enforceSingleExecution: false,
                requirePlayMode: true
            );

            yield return null;

            Assert.AreEqual(isPlaying, AutoScriptableSingleton.HasInstance);
            Assert.AreEqual(
                isPlaying,
                SingletonAutoLoader._cachedLoaders.ContainsKey(
                    typeof(AutoScriptableSingleton).AssemblyQualifiedName
                )
            );
            Assert.AreEqual(0, AutoScriptableSingleton.CreatedCount);
        }

        [UnityTest]
        public IEnumerator AutoLoaderLogsWarningWhenTypeCannotBeResolved()
        {
            LogAssert.Expect(
                LogType.Warning,
                new Regex("Unable to resolve type", RegexOptions.IgnoreCase)
            );

            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                new AttributeMetadataCache.AutoLoadSingletonEntry(
                    "Missing.Type, UnknownAssembly",
                    SingletonAutoLoadKind.Runtime,
                    RuntimeInitializeLoadType.BeforeSplashScreen
                )
            );

            yield return null;
        }

        [UnityTest]
        public IEnumerator AutoLoaderWarnsWhenRuntimeEntryTargetsScriptableSingleton()
        {
            LogAssert.Expect(
                LogType.Warning,
                new Regex("does not derive from RuntimeSingleton", RegexOptions.IgnoreCase)
            );

            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                CreateRuntimeEntry<ScriptableMismatchSingleton>()
            );

            yield return null;

            Assert.AreEqual(0, ScriptableMismatchSingleton.CreatedCount);
            Assert.IsFalse(ScriptableMismatchSingleton.HasInstance);
        }

        [UnityTest]
        public IEnumerator AutoLoaderWarnsWhenScriptableEntryTargetsRuntimeSingleton()
        {
            LogAssert.Expect(
                LogType.Warning,
                new Regex("does not derive from ScriptableObjectSingleton", RegexOptions.IgnoreCase)
            );

            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                CreateScriptableEntry<RuntimeMismatchSingleton>()
            );

            yield return null;

            Assert.AreEqual(0, RuntimeMismatchSingleton.AwakeCount);
            Assert.IsFalse(RuntimeMismatchSingleton.HasInstance);
        }

        [UnityTest]
        public IEnumerator AutoLoaderSkipsEntriesWithDifferentLoadType()
        {
            ExecuteEntries(
                RuntimeInitializeLoadType.AfterSceneLoad,
                new AttributeMetadataCache.AutoLoadSingletonEntry(
                    typeof(AutoRuntimeSingleton).AssemblyQualifiedName,
                    SingletonAutoLoadKind.Runtime,
                    RuntimeInitializeLoadType.BeforeSplashScreen
                )
            );

            yield return null;

            Assert.IsFalse(AutoRuntimeSingleton.HasInstance);
            Assert.AreEqual(0, AutoRuntimeSingleton.AwakenCount);
        }

        [UnityTest]
        public IEnumerator AutoLoaderIgnoresDuplicateEntries()
        {
            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                CreateRuntimeEntry<AutoRuntimeSingleton>(),
                CreateRuntimeEntry<AutoRuntimeSingleton>()
            );

            yield return null;
            Assert.AreEqual(1, AutoRuntimeSingleton.AwakenCount);
        }

        [UnityTest]
        public IEnumerator MissingTypeWarningEmittedOnceForDuplicates()
        {
            LogAssert.Expect(
                LogType.Warning,
                new Regex("Unable to resolve type", RegexOptions.IgnoreCase)
            );

            ExecuteEntries(
                RuntimeInitializeLoadType.BeforeSplashScreen,
                new AttributeMetadataCache.AutoLoadSingletonEntry(
                    "Unknown.Type, MissingAssembly",
                    SingletonAutoLoadKind.Runtime,
                    RuntimeInitializeLoadType.BeforeSplashScreen
                ),
                new AttributeMetadataCache.AutoLoadSingletonEntry(
                    "Unknown.Type, MissingAssembly",
                    SingletonAutoLoadKind.Runtime,
                    RuntimeInitializeLoadType.BeforeSplashScreen
                )
            );

            yield return null;
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator AutoLoaderExecutesOnlyMatchingLoadType(
            [ValueSource(nameof(RuntimeLoadTypes))] RuntimeInitializeLoadType loadType
        )
        {
            AutoRuntimeSingleton.ClearForTests();
            RuntimeMismatchSingleton.ClearForTests();

            RuntimeInitializeLoadType otherLoadType =
                loadType == RuntimeInitializeLoadType.BeforeSplashScreen
                    ? RuntimeInitializeLoadType.AfterSceneLoad
                    : RuntimeInitializeLoadType.BeforeSplashScreen;

            ExecuteEntries(
                loadType,
                CreateRuntimeEntry<AutoRuntimeSingleton>(loadType),
                CreateRuntimeEntry<RuntimeMismatchSingleton>(otherLoadType)
            );

            yield return null;

            Assert.AreEqual(1, AutoRuntimeSingleton.AwakenCount);
            Assert.AreEqual(0, RuntimeMismatchSingleton.AwakeCount);
        }
    }
}
