// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#pragma warning disable UAC0009 // Preserve diagnostics in development players.
#if DEVELOPMENT_BUILD
#define WALLSTOP_DEVELOPMENT_BUILD
#endif
#pragma warning restore UAC0009

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Threading;
    using Core.Attributes;
    using Core.Extension;
    using Core.Helper;
    using UnityEngine;
#if WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR && !WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES
    using RuntimeSingletonBase = Sirenix.OdinInspector.SerializedMonoBehaviour;
#else
    using RuntimeSingletonBase = UnityEngine.MonoBehaviour;
#endif

    /// <summary>
    /// Provides a simple, robust runtime singleton pattern for components.
    /// Ensures there is at most one active instance of <typeparamref name="T"/>.
    /// </summary>
    /// <remarks>
    /// Access the global instance via <see cref="Instance"/>; if no active instance exists,
    /// a new <see cref="GameObject"/> named "&lt;Type&gt;-Singleton" is created and the component is added.
    /// Annotate the type with
    /// <see cref="WallstopStudios.UnityHelpers.Core.Attributes.SingletonCreationAttribute"/> and
    /// <see cref="SingletonCreationPolicy.NeverCreate"/> to keep that from happening, which is what a
    /// singleton holding authored <c>[SerializeField]</c> state wants.
    ///
    /// Lifecycle:
    /// - On first access, searches for an active instance; otherwise creates one.
    /// - In <see cref="Awake"/>, sets the static instance and, when <see cref="Preserve"/> is true and in play mode,
    ///   detaches while retaining its world position and rotation and calls <see cref="UnityEngine.Object.DontDestroyOnLoad(UnityEngine.Object)"/> to persist across scene loads.
    /// - In <see cref="Start"/>, detects duplicate instances and destroys the newer one.
    /// - When play mode starts, <see cref="RuntimeSingletonRegistry"/> clears the instance cache before the
    ///   first auto-loaded singleton is created. An instance that was created in this play session, for
    ///   example by an auto-loader, stays. No live instance is destroyed.
    /// - When the first scene contains a copy, it replaces an instance that was created before that scene
    ///   loaded, so that values authored in the scene win. The older instance is destroyed. Objects of that
    ///   scene that awake before the copy already get the copy from <see cref="Instance"/>.
    /// - Call <see cref="ClearInstance"/> to manually drop a stale reference in editor tooling or at runtime.
    ///
    /// Odin compatibility: this runtime type derives from Odin's serialized base when the
    /// <c>odininspector</c> package is installed unless <c>WALLSTOP_UNITY_HELPERS_DISABLE_ODIN_BASES</c> is defined; otherwise it falls back to <see cref="MonoBehaviour"/>.
    /// A component whose runtime type does not implement the requested closed generic singleton type
    /// is rejected during <see cref="Awake"/> and is never stored in that singleton's static cache.
    /// </remarks>
    /// <typeparam name="T">Concrete singleton component type that derives from this base.</typeparam>
    [DisallowMultipleComponent]
    public abstract class RuntimeSingleton<T> : RuntimeSingletonBase, IRuntimeSingletonLifecycle
        where T : RuntimeSingleton<T>
    {
        /// <summary>
        /// Reports whether the current cache contains a live instance.
        /// </summary>
        public static bool HasInstance
        {
            get
            {
                T cached = Volatile.Read(ref _instance);
                return cached != null && !cached._isPendingDestruction;
            }
        }

        public static long InitializeCount => Interlocked.Read(ref _initializeCount);

        /// <summary>
        /// Gets what <see cref="Instance"/> does when no instance exists, taken from the
        /// <see cref="SingletonCreationAttribute"/> on <typeparamref name="T"/> and
        /// <see cref="SingletonCreationPolicy.CreateOnDemand"/> when there is none.
        /// </summary>
        public static SingletonCreationPolicy CreationPolicy => _creationPolicy;

        protected static long _initializeCount;

        // Keep this field compatible with derived types. Readers must validate and use the same reference.
        protected internal static T _instance;

        private static readonly SingletonCreationPolicy _creationPolicy = ResolveCreationPolicy();

        private static readonly Action _clearInstances = ClearInstances;

        // -1 rather than 0, because frame 0 is a real frame.
        private static int _creationRefusedFrame = -1;

        private static bool _isFirstSceneSearched;

        private volatile bool _isPendingDestruction;

        /* The play session in which this awoke, or 0 outside play mode. */
        private int _playSession;

        private bool _awokeDuringStartup;

#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
        private static bool _creationRefusedWarningLogged;
#endif

        /// <summary>
        /// Gets the global instance, creating one if needed. Returns <c>null</c> when none exists and
        /// <see cref="CreationPolicy"/> is <see cref="SingletonCreationPolicy.NeverCreate"/>, or
        /// when Unity has begun application shutdown, while a synchronous explicit clear is running,
        /// or when creation callbacks call ClearInstance or immediately destroy the new instance.
        /// </summary>
        /// <remarks>
        /// A worker can read a cached instance. A cache miss requires the main thread and throws
        /// <see cref="InvalidOperationException"/> on a worker. Use <see cref="TryGetInstance"/>
        /// when the cache can change between calls.
        /// </remarks>
        /// <example>
        /// <code>
        /// public sealed class GameServices : RuntimeSingleton&lt;GameServices&gt;
        /// {
        ///     protected override bool Preserve =&gt; false; // stay scene‑local
        ///     public void Log(string msg) =&gt; Debug.Log(msg);
        /// }
        ///
        /// // Usage from anywhere
        /// GameServices.Instance.Log("Hello");
        /// </code>
        /// </example>
        public static T Instance
        {
            get
            {
                T cached = Volatile.Read(ref _instance);
                if (cached != null && !cached._isPendingDestruction)
                {
                    return RuntimeSingletonRegistry.IsFirstSceneLoading
                        ? UseCopyOfFirstScene(cached)
                        : cached;
                }

                UnityMainThreadGuard.EnsureMainThread();

                // Cache misses for one frame only; editor additions and overrides may bypass Awake registration.
                int frame = Time.frameCount;
                if (_creationRefusedFrame == frame)
                {
                    return null;
                }

                T found = FindAvailableInstance();
                Volatile.Write(ref _instance, found);
                if (found != null)
                {
                    return found;
                }

                if (
                    RuntimeSingletonRegistry.IsApplicationQuitting
                    || RuntimeSingletonRegistry.IsClearingInstances
                )
                {
                    return null;
                }

                Type type = typeof(T);
                if (_creationPolicy == SingletonCreationPolicy.NeverCreate)
                {
                    _creationRefusedFrame = frame;
                    WarnCreationRefused(type);
                    return null;
                }

                GameObject instance = new($"{type.Name}-Singleton", type);
                T awakened = ReadCachedInstance();
                if (!ReferenceEquals(awakened, null))
                {
                    return awakened;
                }

                Volatile.Write(ref _instance, null);
                if (instance == null)
                {
                    return null;
                }

                if (!instance.TryGetComponent(out T attachedInstance))
                {
                    // Discard a GameObject whose behaviour failed to attach rather than caching an inert singleton.
                    instance.Destroy();
                    return null;
                }

                if (attachedInstance == null || attachedInstance._isPendingDestruction)
                {
                    return null;
                }

                Volatile.Write(ref _instance, attachedInstance);
                return attachedInstance;
            }
        }

        /// <summary>
        /// Gets a value that controls whether the instance persists across scene loads.
        /// Defaults to <c>true</c>. Override and return <c>false</c> to keep the instance
        /// scene‑local.
        /// </summary>
        protected virtual bool Preserve => true;

        protected virtual bool LogErrorOnDestruction => true;

        static RuntimeSingleton()
        {
            RuntimeSingletonRegistry.Register(
                typeof(T),
                ResetCachedInstance,
                StartPlaySession,
                ClearInstance,
                () => _instance,
                () => Resources.FindObjectsOfTypeAll<T>()
            );
        }

        /// <summary>
        /// Clears the cache and destroys active and inactive singleton GameObjects on the main thread.
        /// </summary>
        /// <remarks>
        /// Use when editor tooling or runtime code needs to drop a stale reference and force a fresh
        /// instance on the next <see cref="Instance"/> access. Automatic startup cache resets are
        /// handled by <see cref="RuntimeSingletonRegistry"/> because Unity disallows
        /// <c>[RuntimeInitializeOnLoadMethod]</c> on methods in generic classes.
        /// Runs on the main thread. Nested clears wait until the current type finishes; repeated
        /// requests for a pending or clearing type are ignored. Cache reset completes even when
        /// cleanup fails. Unity dispatches and logs exceptions from destruction callbacks.
        /// Components on the cleared GameObjects and their children are excluded from singleton lookup
        /// immediately, including before deferred PlayMode destruction. A subsequent access can create
        /// a fresh instance after the clear completes. Callbacks running synchronously inside the clear
        /// cannot create replacements; later deferred callbacks follow the ordinary lookup policy.
        ///
        /// <b>There is no fresh instance for a <see cref="SingletonCreationPolicy.NeverCreate"/>
        /// singleton.</b> This destroys every live instance, including one authored in a scene, and
        /// such a type will not build a replacement -- <see cref="Instance"/> returns <c>null</c>
        /// until something else creates one. Clearing those is for tests and for editor tooling that
        /// is about to reload the scene, not for ordinary runtime resets.
        /// </remarks>
        public static void ClearInstance()
        {
            UnityMainThreadGuard.EnsureMainThread();
            RuntimeSingletonRegistry.ClearInstances(_clearInstances);
        }

        /// <summary>
        /// Reads the assigned live instance without creating one.
        /// </summary>
        /// <remarks>
        /// Only the main thread searches for a replacement in the first scene while it loads.
        /// Each worker call takes one snapshot. The component can be destroyed after the lookup.
        /// </remarks>
        /// <param name="instance">The assigned instance, or null when absent or pending destruction.</param>
        /// <returns>Whether an assigned instance is available.</returns>
        public static bool TryGetInstance(out T instance)
        {
            T cached = Volatile.Read(ref _instance);
            if (cached != null && !cached._isPendingDestruction)
            {
                if (RuntimeSingletonRegistry.IsFirstSceneLoading)
                {
                    cached = UseCopyOfFirstScene(cached);
                    instance = cached;
                    return !ReferenceEquals(cached, null);
                }

                instance = cached;
                return true;
            }

            instance = null;
            return false;
        }

        private static T ReadCachedInstance()
        {
            T cached = Volatile.Read(ref _instance);
            return cached != null && !cached._isPendingDestruction ? cached : null;
        }

        private static SingletonCreationPolicy ResolveCreationPolicy()
        {
            if (
                !ReflectionHelpers.TryGetAttributeSafe(
                    typeof(T),
                    out SingletonCreationAttribute attribute,
                    inherit: true
                )
            )
            {
                return SingletonCreationPolicy.CreateOnDemand;
            }

            // Unknown policies use the default so newer serialized values cannot suppress singleton creation.
            return attribute.Policy == SingletonCreationPolicy.NeverCreate
                ? SingletonCreationPolicy.NeverCreate
                : SingletonCreationPolicy.CreateOnDemand;
        }

        private static T FindAvailableInstance()
        {
            T candidate = FindAnyObjectByType<T>(FindObjectsInactive.Exclude);
            if (candidate == null || !candidate._isPendingDestruction)
            {
                return candidate;
            }

            foreach (T instance in UnityObjectExtensions.FindObjectsOfTypeShim<T>(false))
            {
                if (instance != null && !instance._isPendingDestruction)
                {
                    return instance;
                }
            }

            return null;
        }

        private static void ClearInstances()
        {
            try
            {
                // Include inactive and uncached duplicates; stop coroutines before deferred destruction can leak another tick.
                T[] liveInstances = UnityObjectExtensions.FindObjectsOfTypeShim<T>(true);
                foreach (T inst in liveInstances)
                {
                    if (inst == null || inst._isPendingDestruction)
                    {
                        continue;
                    }

                    try
                    {
                        inst.DestroySingletonGameObject();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }
            }
            finally
            {
                ResetCachedInstance();
            }
        }

        private static void StartPlaySession()
        {
            /* Startup code of the game can run first and have created the instance already. */
            T created = ReadCachedInstance();
            ResetCachedInstance();
            if (
                !ReferenceEquals(created, null)
                && created._playSession == RuntimeSingletonRegistry.PlaySession
            )
            {
                created._awokeDuringStartup = true;
                Volatile.Write(ref _instance, created);
                Interlocked.Exchange(ref _initializeCount, 1);
            }
        }

        /// <summary>
        /// Uses the copy of the first scene before it awakes, so that objects which awake earlier do not keep
        /// the instance that this copy replaces.
        /// </summary>
        private static T UseCopyOfFirstScene(T cached)
        {
            if (
                _isFirstSceneSearched
                || !UnityMainThreadGuard.IsMainThread
                || !IsReplacedByFirstScene(cached)
            )
            {
                return cached;
            }

            // The objects of the scene are inactive until Unity activates them all, before the first one awakes.
            bool hasInactiveCopy = false;
            foreach (T copy in UnityObjectExtensions.FindObjectsOfTypeShim<T>(true))
            {
                if (copy == null || copy._isPendingDestruction || IsReplacedByFirstScene(copy))
                {
                    continue;
                }

                if (copy.gameObject.activeInHierarchy)
                {
                    ReplaceStartupInstance(copy, initializeCount: 0);
                    // Destruction callbacks can clear the replacement before they return.
                    return ReadCachedInstance();
                }

                hasInactiveCopy = true;
            }

            _isFirstSceneSearched = !hasInactiveCopy;
            return cached;
        }

        private static void ReplaceStartupInstance(T copy, long initializeCount)
        {
            T startupInstance = _instance;
            Volatile.Write(ref _instance, copy);
            Interlocked.Exchange(ref _initializeCount, initializeCount);
            if (copy.transform.IsChildOf(startupInstance.transform))
            {
                copy.transform.SetParent(null, worldPositionStays: true);
            }

            startupInstance.DestroySingletonGameObject();
        }

        private static bool IsReplacedByFirstScene(T existing)
        {
            return RuntimeSingletonRegistry.IsFirstSceneLoading
                && existing._awokeDuringStartup
                && existing._playSession == RuntimeSingletonRegistry.PlaySession;
        }

        private static void ResetCachedInstance()
        {
            Interlocked.Exchange(ref _initializeCount, 0);
            Volatile.Write(ref _instance, null);
            // A cache reset must also clear remembered misses.
            _creationRefusedFrame = -1;
            _isFirstSceneSearched = false;
#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
            _creationRefusedWarningLogged = false;
#endif
        }

        private static void WarnCreationRefused(Type type)
        {
#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
            if (_creationRefusedWarningLogged)
            {
                return;
            }

            _creationRefusedWarningLogged = true;
            Debug.LogWarning(
                $"RuntimeSingleton could not locate an active instance of {type.FullName}, and "
                    + $"{nameof(SingletonCreationPolicy)}.{nameof(SingletonCreationPolicy.NeverCreate)} forbids creating one. Returning null."
            );
#else
            _ = type;
#endif
        }

        protected virtual void Awake()
        {
            if (_isPendingDestruction)
            {
                return;
            }

            if (!(this is T instance))
            {
                Debug.LogError(
                    $"{GetType().FullName} derives from {typeof(RuntimeSingleton<T>).FullName} but is not assignable to {typeof(T).FullName}. Use RuntimeSingleton<{GetType().Name}> so the singleton cache cannot hold the wrong runtime type."
                );
                return;
            }

            Interlocked.Increment(ref _initializeCount);
            _playSession = Application.isPlaying ? RuntimeSingletonRegistry.PlaySession : 0;
            _awokeDuringStartup = Application.isPlaying && RuntimeSingletonRegistry.IsStartingUp;
            this.AssignRelationalComponents();
            if (!HasInstance)
            {
                Volatile.Write(ref _instance, instance);
                _creationRefusedFrame = -1;
            }
            else if (IsReplacedByFirstScene(_instance))
            {
                ReplaceStartupInstance(instance, initializeCount: 1);
            }

            if (Preserve && Application.isPlaying)
            {
                transform.SetParent(null, worldPositionStays: true);
                DontDestroyOnLoad(gameObject);
            }
        }

        protected virtual void Start()
        {
            if (_isPendingDestruction || !HasInstance || _instance == this)
            {
                return;
            }

            string duplicateMessage =
                $"Double singleton detected, {_instance.name} conflicts with {name}. Total initialize count: {InitializeCount}.";

            if (LogErrorOnDestruction)
            {
                Debug.LogError(duplicateMessage);
            }
            else
            {
                Debug.Log(duplicateMessage);
            }

            DestroySingletonGameObject();
        }

        protected virtual void OnDestroy()
        {
            if (_instance == this)
            {
                Volatile.Write(ref _instance, null);
            }
        }

        protected virtual void OnApplicationQuit() { }

        private void DestroySingletonGameObject()
        {
            foreach (
                IRuntimeSingletonLifecycle singleton in GetComponentsInChildren<IRuntimeSingletonLifecycle>(
                    true
                )
            )
            {
                singleton.MarkPendingDestruction();
            }
            gameObject.Destroy();
        }

        void IRuntimeSingletonLifecycle.MarkPendingDestruction()
        {
            _isPendingDestruction = true;
            StopAllCoroutines();
        }
    }
}
