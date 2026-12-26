// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#pragma warning disable UAC0009 // Preserve diagnostics in development players.
#if DEVELOPMENT_BUILD
#define WALLSTOP_DEVELOPMENT_BUILD
#endif
#pragma warning restore UAC0009

// ReSharper disable ConvertClosureToMethodGroup
namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Runtime.CompilerServices;
    using System.Text;
    using System.Threading;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using Debug = UnityEngine.Debug;
#if SINGLE_THREADED
    using WallstopStudios.UnityHelpers.Core.Extension;
#else
    using System.Collections.Concurrent;
#endif
    /// <summary>
    /// Provides thread-safe pooled access to commonly used Unity coroutine yield instructions and StringBuilder instances.
    /// This class helps reduce allocations by reusing frequently created objects.
    /// </summary>
    public static class Buffers
    {
        public const int WaitInstructionDefaultMaxDistinctEntries = 512;

        /// <summary>
        /// The default bound on distinct comparers held by the comparer-keyed pool caches.
        /// </summary>
        /// <remarks>
        /// Sized for the shape that reaches this cache with a per-instance comparer:
        /// <c>SerializableDictionary</c>, <c>SerializableHashSet</c> and
        /// <c>SerializedStringComparer</c> each contribute one entry per field that carries its own
        /// comparer. A default comparer is a singleton and costs one entry for the whole process,
        /// so only authored comparers count -- but a scene can carry a lot of those, and a bound
        /// below the live set turns every access into a pool construction. Bounded is the
        /// requirement; this number only decides where the cliff is.
        /// </remarks>
        public const int ComparerPoolDefaultMaxDistinctEntries = 256;

        // Array.MaxLength is .NET 6+; Unity 2021.3 compiles against netstandard2.1.
        internal const int MaximumPooledCapacity = 0x7FFFFFC7;

        private const int WaitInstructionLimitWarningInterval = 25;
        private const string WaitForSecondsCacheName = "WaitForSeconds";
        private const string WaitForSecondsRealtimeCacheName = "WaitForSecondsRealtime";

        /// <summary>
        /// Gets or sets the quantization step (in seconds) applied to WaitForSeconds/WaitForSecondsRealtime durations.
        /// Values less than or equal to zero disable quantization.
        /// </summary>
        public static float WaitInstructionQuantizationStepSeconds
        {
            get => Volatile.Read(ref _waitInstructionQuantizationStepSeconds);
            set
            {
                float sanitized = value;
                if (float.IsNaN(sanitized) || sanitized <= 0f)
                {
                    sanitized = 0f;
                }
                Volatile.Write(ref _waitInstructionQuantizationStepSeconds, sanitized);
            }
        }

        /// <summary>
        /// Gets or sets the maximum number of distinct WaitForSeconds entries cached.
        /// </summary>
        /// <remarks>
        /// A nonpositive value removes the cap. A new positive limit immediately evicts the
        /// least recently used entries that no longer fit, even when LRU eviction is disabled.
        /// </remarks>
        public static int WaitInstructionMaxDistinctEntries
        {
            get => Volatile.Read(ref _waitInstructionMaxDistinctEntries);
            set
            {
                int sanitized = Math.Max(0, value);
#if !SINGLE_THREADED
                lock (WaitInstructionCacheLock)
                {
#endif
                    if (0 < sanitized)
                    {
                        TrimWaitInstructionCache(
                            WaitForSeconds,
                            WaitForSecondsOrder,
                            sanitized,
                            ref _waitForSecondsEvictions
                        );
                    }
                    Volatile.Write(ref _waitInstructionMaxDistinctEntries, sanitized);
#if !SINGLE_THREADED
                }
#endif
            }
        }

        /// <summary>
        /// Snapshot of the WaitForSeconds cache (distinct entries, limit hits, quantization info).
        /// </summary>
        public static WaitInstructionCacheDiagnostics WaitForSecondsCacheDiagnostics =>
            GetWaitForSecondsDiagnostics();

        /// <summary>
        /// Settings that apply to WaitForSecondsRealtime. Its entry, refusal and eviction counts are always zero.
        /// </summary>
        /// <remarks>
        /// Realtime waits are never cached; see <see cref="GetWaitForSecondsRealTime"/>.
        /// </remarks>
        public static WaitInstructionCacheDiagnostics WaitForSecondsRealtimeCacheDiagnostics =>
            BuildDiagnostics(
                WaitForSecondsRealtimeCacheName,
                distinctEntries: 0,
                limitHits: 0,
                evictions: 0
            );

        /// <summary>
        /// Allows a new <see cref="GetWaitForSeconds"/> request to evict the least recently used
        /// duration when the cache is full.
        /// </summary>
        /// <remarks>
        /// Lowering the cache limit always takes effect immediately.
        /// <para>
        /// <strong>Performance Characteristics:</strong>
        /// All LRU operations (lookup, insertion, eviction, access-order update) run in O(1) time.
        /// This is achieved by storing a <see cref="LinkedListNode{T}"/> reference directly in each
        /// cache entry, enabling O(1) removal and re-insertion for access-order updates.
        /// </para>
        /// <para>
        /// <strong>Thread Safety:</strong>
        /// When <c>SINGLE_THREADED</c> is not defined (default), all cache operations are protected
        /// by a lock. When <c>SINGLE_THREADED</c> is defined, lock overhead is eliminated for
        /// WebGL and other single-threaded runtimes.
        /// </para>
        /// </remarks>
        public static bool WaitInstructionUseLruEviction
        {
            get => Volatile.Read(ref _waitInstructionUseLruEvictionFlag) != 0;
            set => Volatile.Write(ref _waitInstructionUseLruEvictionFlag, value ? 1 : 0);
        }

        /// <summary>
        /// Gets or sets how many distinct comparers the comparer-keyed set and dictionary pool
        /// caches retain. A value of 0 or less removes the bound.
        /// </summary>
        /// <remarks>
        /// Each cached entry is a strong reference to the caller's comparer, which in Unity is
        /// routinely a scene object or a closure over one, so the bound is what keeps a comparer
        /// from outliving the scene that made it. Exceeding it evicts the least recently used
        /// comparer, costing one pool construction on the next request for it.
        /// </remarks>
        public static int ComparerPoolMaxDistinctEntries
        {
            get => Volatile.Read(ref _comparerPoolMaxDistinctEntries);
            set => CacheResizeRegistry.ResizeAndPublish(value);
        }

        /// <summary>
        /// Reusable WaitForFixedUpdate instance to avoid repeated allocations in coroutines.
        /// Use this when waiting for the next fixed update frame.
        /// </summary>
        public static readonly WaitForFixedUpdate WaitForFixedUpdate = new();

        /// <summary>
        /// Reusable WaitForEndOfFrame instance to avoid repeated allocations in coroutines.
        /// Use this when waiting for the end of the current frame.
        /// </summary>
        public static readonly WaitForEndOfFrame WaitForEndOfFrame = new();

        /// <summary>
        /// Generic pool for StringBuilder instances. Automatically clears the StringBuilder when returned to the pool.
        /// Use this to reduce allocations when building strings.
        /// </summary>
        public static readonly WallstopGenericPool<StringBuilder> StringBuilder = new(
            () => new StringBuilder(),
            onRelease: builder => builder.Clear()
        );

        internal static readonly Dictionary<
            float,
            WaitInstructionCacheEntry<WaitForSeconds>
        > WaitForSeconds = new();
        internal static readonly LinkedList<float> WaitForSecondsOrder = new();

        internal static int _waitForSecondsLimitHits;
        internal static int _waitForSecondsEvictions;
        internal static readonly object WaitInstructionCacheLock = new();

        private static float _waitInstructionQuantizationStepSeconds;
        private static int _waitInstructionMaxDistinctEntries =
            WaitInstructionDefaultMaxDistinctEntries;
        private static int _waitInstructionUseLruEvictionFlag;
        private static int _comparerPoolMaxDistinctEntries = ComparerPoolDefaultMaxDistinctEntries;

        /// <summary>
        /// Gets a pooled StringBuilder with at least the requested capacity.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The requested capacity exceeds the maximum supported pooled capacity.</exception>
        public static PooledResource<StringBuilder> GetStringBuilder(
            int capacity,
            out StringBuilder builder
        )
        {
            PooledResource<StringBuilder> pooled = StringBuilder.Get(out builder);
            try
            {
                if (MaximumPooledCapacity < capacity)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(capacity),
                        capacity,
                        "The requested capacity exceeds the maximum supported pooled capacity."
                    );
                }
                if (builder.Capacity < capacity)
                {
                    builder.Capacity = capacity;
                }
                return pooled;
            }
            catch
            {
                pooled.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Gets a bounded cached wait instruction for a constant or variable scaled duration.
        /// </summary>
        /// <param name="seconds">The duration to wait in seconds.</param>
        /// <returns>A WaitForSeconds instance that waits for the specified duration.</returns>
        /// <remarks>
        /// Variable durations are cached by value up to the configured limit, then allocated without caching.
        /// Optional quantization applies equally to cached and uncached instructions.
        /// Setting the cache limit to zero explicitly permits unbounded growth.
        /// Coroutines can share an instance, because it holds only its duration and never changes.
        /// </remarks>
        public static WaitForSeconds GetWaitForSeconds(float seconds)
        {
            float duration = QuantizeSeconds(seconds);
            WaitForSeconds pooled = RentWaitInstruction(
                WaitForSeconds,
                WaitForSecondsOrder,
                wait => CreateWaitForSeconds(wait),
                duration,
                ref _waitForSecondsLimitHits,
                ref _waitForSecondsEvictions,
                WaitForSecondsCacheName,
                allowEviction: true
            );
            return pooled ?? new WaitForSeconds(duration);
        }

        /// <summary>
        /// Attempts to retrieve a cached WaitForSeconds instance without allocating a fallback when the cache limit is reached.
        /// Returns null if the duration would exceed the configured cache size.
        /// </summary>
        public static WaitForSeconds TryGetWaitForSecondsPooled(float seconds)
        {
            return RentWaitInstruction(
                WaitForSeconds,
                WaitForSecondsOrder,
                wait => CreateWaitForSeconds(wait),
                QuantizeSeconds(seconds),
                ref _waitForSecondsLimitHits,
                ref _waitForSecondsEvictions,
                WaitForSecondsCacheName,
                allowEviction: false
            );
        }

        /// <summary>
        /// Creates a wait instruction for a constant or variable unscaled duration.
        /// </summary>
        /// <param name="seconds">The duration to wait in real seconds (unaffected by Time.timeScale).</param>
        /// <returns>A WaitForSecondsRealtime instance that no other caller holds.</returns>
        /// <remarks>
        /// WaitForSecondsRealtime stores when its wait ends, so coroutines cannot share an instance and
        /// every call allocates one. A coroutine that waits often can keep its instance and yield it
        /// again after each wait. Optional quantization applies as for <see cref="GetWaitForSeconds"/>.
        /// </remarks>
        public static WaitForSecondsRealtime GetWaitForSecondsRealTime(float seconds)
        {
            return new WaitForSecondsRealtime(QuantizeSeconds(seconds));
        }

        /// <summary>
        /// Creates a WaitForSecondsRealtime instance, the same as <see cref="GetWaitForSecondsRealTime"/>. Never returns null.
        /// </summary>
        public static WaitForSecondsRealtime TryGetWaitForSecondsRealtimePooled(float seconds)
        {
            return GetWaitForSecondsRealTime(seconds);
        }

        internal static Cache<TKey, TValue> CreateCache<TKey, TValue>()
            where TKey : class
        {
            int maximumSize = ComparerPoolMaxDistinctEntries;
            CacheBuilder<TKey, TValue> builder = CacheBuilder<TKey, TValue>
                .NewBuilder()
                .KeyComparer(ReferenceIdentityComparer<TKey>.Instance)
                .InitialCapacity(16);
            Cache<TKey, TValue> cache =
                maximumSize <= 0
                    ? builder.Unbounded().Build()
                    : builder.MaximumSize(maximumSize).Build();
            CacheResizeRegistry.Register(cache.Resize);
            return cache;
        }

        private static WaitForSeconds CreateWaitForSeconds(float seconds)
        {
            return new WaitForSeconds(seconds);
        }

        /// <summary>
        /// Core LRU cache implementation for wait instructions. Provides O(1) operations for all cache operations.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <strong>Algorithm:</strong>
        /// Uses a Dictionary for O(1) key lookup combined with a LinkedList for O(1) LRU ordering.
        /// Each cache entry stores a reference to its LinkedListNode, enabling O(1) removal and reinsertion.
        /// </para>
        /// <para>
        /// <strong>Operations:</strong>
        /// <list type="bullet">
        ///   <item><description>Cache hit: O(1) lookup + O(1) move to end of LRU list</description></item>
        ///   <item><description>Cache miss with capacity: O(1) add to dictionary + O(1) add to end of LRU list</description></item>
        ///   <item><description>Cache miss with eviction: O(1) remove oldest + O(1) add new entry</description></item>
        /// </list>
        /// </para>
        /// <para>
        /// <strong>Thread Safety:</strong>
        /// Protected by <see cref="WaitInstructionCacheLock"/> unless <c>SINGLE_THREADED</c> is defined.
        /// </para>
        /// </remarks>
        private static TInstruction RentWaitInstruction<TInstruction>(
            Dictionary<float, WaitInstructionCacheEntry<TInstruction>> cache,
            LinkedList<float> order,
            Func<float, TInstruction> factory,
            float quantized,
            ref int limitHits,
            ref int evictionCount,
            string cacheName,
            bool allowEviction
        )
            where TInstruction : class
        {
#if !SINGLE_THREADED
            lock (WaitInstructionCacheLock)
            {
#endif
                if (cache.TryGetValue(quantized, out WaitInstructionCacheEntry<TInstruction> entry))
                {
                    if (entry._node.List != null)
                    {
                        order.Remove(entry._node);
                        order.AddLast(entry._node);
                    }
                    return entry._value;
                }

                int maximum = WaitInstructionMaxDistinctEntries;
                if (0 < maximum && maximum <= cache.Count)
                {
                    if (!allowEviction || !WaitInstructionUseLruEviction)
                    {
                        ReportCacheLimit(cacheName, ref limitHits);
                        return null;
                    }

                    int retained = maximum - 1;
                    TrimWaitInstructionCache(cache, order, retained, ref evictionCount);
                }

                LinkedListNode<float> node = order.AddLast(quantized);
                TInstruction created = factory(quantized);
                cache[quantized] = new WaitInstructionCacheEntry<TInstruction>(created, node);
                return created;
#if !SINGLE_THREADED
            }
#endif
        }

        private static float QuantizeSeconds(float seconds)
        {
            float step = WaitInstructionQuantizationStepSeconds;
            if (step <= 0f || float.IsNaN(step) || float.IsInfinity(step))
            {
                return seconds;
            }

            if (float.IsNaN(seconds) || float.IsInfinity(seconds))
            {
                return seconds;
            }

            float normalized = seconds / step;
            if (float.IsInfinity(normalized))
            {
                return seconds;
            }
            float rounded = Mathf.Round(normalized);
            float quantized = rounded * step;
            return float.IsInfinity(quantized) ? seconds : quantized;
        }

        private static void TrimWaitInstructionCache<TInstruction>(
            Dictionary<float, WaitInstructionCacheEntry<TInstruction>> cache,
            LinkedList<float> order,
            int retained,
            ref int evictionCount
        )
        {
            while (retained < cache.Count && order.First != null)
            {
                float evictKey = order.First.Value;
                order.RemoveFirst();
                if (cache.Remove(evictKey))
                {
                    Interlocked.Increment(ref evictionCount);
                }
            }
        }

        private static void ReportCacheLimit(string cacheName, ref int limitHits)
        {
            int hits = Interlocked.Increment(ref limitHits);
#if UNITY_EDITOR || WALLSTOP_DEVELOPMENT_BUILD
            int maxEntries = WaitInstructionMaxDistinctEntries;
            if (0 < maxEntries && (hits == 1 || hits % WaitInstructionLimitWarningInterval == 0))
            {
                Debug.LogWarning(
                    $"[Buffers] {cacheName} cache reached the configured limit of {maxEntries} unique wait instructions. Consider using Buffers.TryGet... or increasing Buffers.WaitInstructionMaxDistinctEntries."
                );
            }
#endif
        }

        private static WaitInstructionCacheDiagnostics GetWaitForSecondsDiagnostics()
        {
#if !SINGLE_THREADED
            lock (WaitInstructionCacheLock)
            {
#endif
                return BuildDiagnostics(
                    WaitForSecondsCacheName,
                    WaitForSeconds.Count,
                    _waitForSecondsLimitHits,
                    _waitForSecondsEvictions
                );
#if !SINGLE_THREADED
            }
#endif
        }

        private static WaitInstructionCacheDiagnostics BuildDiagnostics(
            string cacheName,
            int distinctEntries,
            int limitHits,
            int evictions
        )
        {
            return new WaitInstructionCacheDiagnostics(
                cacheName,
                distinctEntries,
                WaitInstructionMaxDistinctEntries,
                limitHits,
                evictions,
                WaitInstructionQuantizationStepSeconds,
                WaitInstructionUseLruEviction
            );
        }

        /// <summary>
        /// Stores a cached wait instruction alongside its position in the LRU ordering.
        /// </summary>
        /// <typeparam name="TInstruction">The type of wait instruction.</typeparam>
        /// <remarks>
        /// By storing the <see cref="LinkedListNode{T}"/> directly, we achieve O(1) complexity for:
        /// <list type="bullet">
        ///   <item><description>Removing the entry from its current position: <see cref="LinkedList{T}.Remove(LinkedListNode{T})"/> is O(1)</description></item>
        ///   <item><description>Moving the entry to the end (most recently used): <see cref="LinkedList{T}.AddLast(LinkedListNode{T})"/> is O(1)</description></item>
        ///   <item><description>Evicting the oldest entry: <see cref="LinkedList{T}.First"/> and <see cref="LinkedList{T}.RemoveFirst"/> are O(1)</description></item>
        /// </list>
        /// This avoids the O(n) traversal that would be required if we only stored keys and had to search for them.
        /// </remarks>
        internal readonly struct WaitInstructionCacheEntry<TInstruction>
        {
            internal readonly TInstruction _value;
            internal readonly LinkedListNode<float> _node;

            internal WaitInstructionCacheEntry(TInstruction value, LinkedListNode<float> node)
            {
                this._value = value;
                this._node = node;
            }
        }

        private static class CacheResizeRegistry
        {
            private static readonly List<Action<int>> ResizeActions = new();

            internal static void Register(Action<int> resize)
            {
                lock (ResizeActions)
                {
                    ResizeActions.Add(resize);
                }
                ResizeToPublishedMaximum(resize);
            }

            internal static void ResizeAndPublish(int maximumSize)
            {
                Volatile.Write(ref _comparerPoolMaxDistinctEntries, maximumSize);
                while (true)
                {
                    using PurgeBufferLease<Action<int>> resizeActionsLease = PurgeBuffer<
                        Action<int>
                    >.Get(out List<Action<int>> resizeActions);
                    lock (ResizeActions)
                    {
                        resizeActions.AddRange(ResizeActions);
                    }

                    int publishedMaximum = ComparerPoolMaxDistinctEntries;
                    foreach (Action<int> resize in resizeActions)
                    {
                        resize(publishedMaximum);
                    }
                    if (publishedMaximum == ComparerPoolMaxDistinctEntries)
                    {
                        return;
                    }
                }
            }

            private static void ResizeToPublishedMaximum(Action<int> resize)
            {
                while (true)
                {
                    int publishedMaximum = ComparerPoolMaxDistinctEntries;
                    resize(publishedMaximum);
                    if (publishedMaximum == ComparerPoolMaxDistinctEntries)
                    {
                        return;
                    }
                }
            }
        }
    }

    public readonly struct WaitInstructionCacheDiagnostics
        : global::System.IEquatable<WaitInstructionCacheDiagnostics>
    {
        public string CacheName { get; }

        public int DistinctEntries { get; }

        public int MaxDistinctEntries { get; }

        public int LimitRefusals { get; }

        public int Evictions { get; }

        public float QuantizationStepSeconds { get; }

        public bool IsQuantized => 0f < QuantizationStepSeconds;

        public bool IsLruEnabled { get; }

        public WaitInstructionCacheDiagnostics(
            string cacheName,
            int distinctEntries,
            int maxDistinctEntries,
            int limitRefusals,
            int evictions,
            float quantizationStepSeconds,
            bool lruEnabled
        )
        {
            CacheName = cacheName;
            DistinctEntries = distinctEntries;
            MaxDistinctEntries = maxDistinctEntries;
            LimitRefusals = limitRefusals;
            Evictions = evictions;
            QuantizationStepSeconds = quantizationStepSeconds;
            IsLruEnabled = lruEnabled;
        }

        public override string ToString()
        {
            return $"{CacheName}: entries={DistinctEntries}, max={MaxDistinctEntries}, refusals={LimitRefusals}, evictions={Evictions}, quantizationStep={QuantizationStepSeconds}, lru={IsLruEnabled}";
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(WaitInstructionCacheDiagnostics other)
        {
            return EqualityComparer<string>.Default.Equals(CacheName, other.CacheName)
                && DistinctEntries.Equals(other.DistinctEntries)
                && MaxDistinctEntries.Equals(other.MaxDistinctEntries)
                && LimitRefusals.Equals(other.LimitRefusals)
                && Evictions.Equals(other.Evictions)
                && QuantizationStepSeconds.Equals(other.QuantizationStepSeconds)
                && IsLruEnabled.Equals(other.IsLruEnabled);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is WaitInstructionCacheDiagnostics other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                CacheName,
                DistinctEntries,
                MaxDistinctEntries,
                LimitRefusals,
                Evictions,
                QuantizationStepSeconds,
                IsLruEnabled
            );
        }
    }

    /// <summary>
    /// Provides thread-safe generic pools for commonly used collection types.
    /// All collections are automatically cleared when returned to their respective pools.
    /// </summary>
    /// <typeparam name="T">The element type for the collections.</typeparam>
    public static class Buffers<T>
    {
        /// <summary>
        /// Generic pool for List&lt;T&gt; instances. Lists are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<List<T>> List = new(
            () => new List<T>(),
            onRelease: list => list.Clear()
        );

        /// <summary>
        /// Generic pool for HashSet&lt;T&gt; instances. Sets are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<HashSet<T>> HashSet = new(
            () => new HashSet<T>(),
            onRelease: set => set.Clear()
        );

        /// <summary>
        /// Generic pool for Queue&lt;T&gt; instances. Queues are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<Queue<T>> Queue = new(
            () => new Queue<T>(),
            onRelease: queue => queue.Clear()
        );

        /// <summary>
        /// Generic pool for Stack&lt;T&gt; instances. Stacks are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<Stack<T>> Stack = new(
            () => new Stack<T>(),
            onRelease: stack => stack.Clear()
        );

        /// <summary>
        /// Gets a pooled List with at least the requested capacity.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The requested capacity exceeds the maximum supported pooled capacity.</exception>
        public static PooledResource<List<T>> GetList(int capacity, out List<T> list)
        {
            PooledResource<List<T>> pooled = List.Get(out list);
            try
            {
                if (Buffers.MaximumPooledCapacity < capacity)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(capacity),
                        capacity,
                        "The requested capacity exceeds the maximum supported pooled capacity."
                    );
                }
                if (list.Capacity < capacity)
                {
                    list.Capacity = capacity;
                }
                return pooled;
            }
            catch
            {
                pooled.Dispose();
                throw;
            }
        }
    }

    public static class StopwatchBuffers
    {
        public static readonly WallstopGenericPool<Stopwatch> Stopwatch = new(
            () => System.Diagnostics.Stopwatch.StartNew(),
            onGet: stopwatch => stopwatch.Restart(),
            onRelease: stopwatch => stopwatch.Stop()
        );
    }

    /// <summary>
    /// Provides thread-safe generic pools for set collections with custom comparers.
    /// Includes factory methods to create pools with custom equality and comparison logic.
    /// </summary>
    /// <typeparam name="T">The element type for the sets.</typeparam>
    public static class SetBuffers<T>
    {
        internal static int HashSetPoolCount => HashSetCache.Count;

        internal static int SortedSetPoolCount => SortedSetCache.Count;

        internal static Cache<IComparer<T>, WallstopGenericPool<SortedSet<T>>> SortedSetCache =>
            SortedSetComparerPools.Cache;

        internal static Cache<IEqualityComparer<T>, WallstopGenericPool<HashSet<T>>> HashSetCache =>
            HashSetComparerPools.Cache;

        /// <summary>
        /// Generic pool for SortedSet&lt;T&gt; instances using the default comparer.
        /// Sets are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<SortedSet<T>> SortedSet = new(
            () => new SortedSet<T>(),
            onRelease: set => set.Clear()
        );

        /// <summary>
        /// Gets or creates a pool for SortedSet&lt;T&gt; instances that use the specified comparer.
        /// </summary>
        /// <remarks>Distinct comparer instances get separate pools even when they compare equal.</remarks>
        /// <param name="comparer">The comparer to use for sorting elements in the set.</param>
        /// <returns>A pool that creates SortedSet instances with the specified comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static WallstopGenericPool<SortedSet<T>> GetSortedSetPool(IComparer<T> comparer)
        {
            return comparer == null
                ? throw new ArgumentNullException(nameof(comparer))
                : SortedSetCache.GetOrAdd(comparer, static inComparer => new WallstopGenericPool<
                    SortedSet<T>
                >(() => new SortedSet<T>(inComparer), onRelease: set => set.Clear()));
        }

        /// <summary>
        /// Gets or creates a pool for HashSet&lt;T&gt; instances that use the specified equality comparer.
        /// </summary>
        /// <remarks>Distinct comparer instances get separate pools even when they compare equal.</remarks>
        /// <param name="comparer">The equality comparer to use for determining element equality.</param>
        /// <returns>A pool that creates HashSet instances with the specified equality comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static WallstopGenericPool<HashSet<T>> GetHashSetPool(IEqualityComparer<T> comparer)
        {
            return comparer == null
                ? throw new ArgumentNullException(nameof(comparer))
                : HashSetCache.GetOrAdd(comparer, static inComparer => new WallstopGenericPool<
                    HashSet<T>
                >(() => new HashSet<T>(inComparer), onRelease: set => set.Clear()));
        }

        /// <summary>
        /// Checks if a HashSet pool has been created for the specified equality comparer.
        /// </summary>
        /// <param name="comparer">The equality comparer to check for.</param>
        /// <returns>True if a pool exists for this comparer; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool HasHashSetPool(IEqualityComparer<T> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            return HashSetCache.ContainsKey(comparer);
        }

        /// <summary>
        /// Checks if a SortedSet pool has been created for the specified comparer.
        /// </summary>
        /// <param name="comparer">The comparer to check for.</param>
        /// <returns>True if a pool exists for this comparer; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool HasSortedSetPool(IComparer<T> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            return SortedSetCache.ContainsKey(comparer);
        }

        /// <summary>
        /// Destroys the HashSet pool associated with the specified equality comparer and disposes of all pooled instances.
        /// </summary>
        /// <param name="comparer">The equality comparer whose pool should be destroyed.</param>
        /// <returns>True if the pool was found and destroyed; false if no pool existed for this comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool DestroyHashSetPool(IEqualityComparer<T> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            if (!HashSetCache.TryRemove(comparer, out WallstopGenericPool<HashSet<T>> pool))
            {
                return false;
            }
            pool.Dispose();
            return true;
        }

        /// <summary>
        /// Destroys the SortedSet pool associated with the specified comparer and disposes of all pooled instances.
        /// </summary>
        /// <param name="comparer">The comparer whose pool should be destroyed.</param>
        /// <returns>True if the pool was found and destroyed; false if no pool existed for this comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool DestroySortedSetPool(IComparer<T> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            if (!SortedSetCache.TryRemove(comparer, out WallstopGenericPool<SortedSet<T>> pool))
            {
                return false;
            }
            pool.Dispose();
            return true;
        }

        // Separate holders, so that reading one pool does not create caches for the others.
        private static class SortedSetComparerPools
        {
            internal static readonly Cache<IComparer<T>, WallstopGenericPool<SortedSet<T>>> Cache =
                Buffers.CreateCache<IComparer<T>, WallstopGenericPool<SortedSet<T>>>();
        }

        private static class HashSetComparerPools
        {
            internal static readonly Cache<
                IEqualityComparer<T>,
                WallstopGenericPool<HashSet<T>>
            > Cache = Buffers.CreateCache<IEqualityComparer<T>, WallstopGenericPool<HashSet<T>>>();
        }
    }

    /// <summary>
    /// Provides a thread-safe generic pool for LinkedList instances.
    /// </summary>
    /// <typeparam name="T">The element type for the linked list.</typeparam>
    public static class LinkedListBuffer<T>
    {
        /// <summary>
        /// Generic pool for LinkedList&lt;T&gt; instances. Lists are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<LinkedList<T>> LinkedList = new(
            () => new LinkedList<T>(),
            onRelease: linkedList => linkedList.Clear()
        );
    }

    /// <summary>
    /// Provides thread-safe generic pools for dictionary types with custom comparers.
    /// Includes factory methods to create pools with custom equality and comparison logic.
    /// </summary>
    /// <typeparam name="TKey">The key type for the dictionaries.</typeparam>
    /// <typeparam name="TValue">The value type for the dictionaries.</typeparam>
    public static class DictionaryBuffer<TKey, TValue>
    {
        internal static int DictionaryPoolCount => DictionaryCache.Count;

        internal static int SortedDictionaryPoolCount => SortedDictionaryCache.Count;

        internal static Cache<
            IEqualityComparer<TKey>,
            WallstopGenericPool<Dictionary<TKey, TValue>>
        > DictionaryCache => DictionaryComparerPools.Cache;

        internal static Cache<
            IComparer<TKey>,
            WallstopGenericPool<SortedDictionary<TKey, TValue>>
        > SortedDictionaryCache => SortedDictionaryComparerPools.Cache;

        /// <summary>
        /// Generic pool for Dictionary&lt;TKey, TValue&gt; instances using the default equality comparer.
        /// Dictionaries are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<Dictionary<TKey, TValue>> Dictionary = new(
            () => new Dictionary<TKey, TValue>(),
            onRelease: dictionary => dictionary.Clear()
        );

        /// <summary>
        /// Generic pool for SortedDictionary&lt;TKey, TValue&gt; instances using the default comparer.
        /// Dictionaries are automatically cleared when returned to the pool.
        /// </summary>
        public static readonly WallstopGenericPool<
            SortedDictionary<TKey, TValue>
        > SortedDictionary = new(
            () => new SortedDictionary<TKey, TValue>(),
            onRelease: sortedDictionary => sortedDictionary.Clear()
        );

        /// <summary>
        /// Gets or creates a pool for Dictionary&lt;TKey, TValue&gt; instances that use the specified equality comparer.
        /// </summary>
        /// <remarks>Distinct comparer instances get separate pools even when they compare equal.</remarks>
        /// <param name="comparer">The equality comparer to use for key equality.</param>
        /// <returns>A pool that creates Dictionary instances with the specified equality comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static WallstopGenericPool<Dictionary<TKey, TValue>> GetDictionaryPool(
            IEqualityComparer<TKey> comparer
        )
        {
            return comparer == null
                ? throw new ArgumentNullException(nameof(comparer))
                : DictionaryCache.GetOrAdd(comparer, static inComparer => new WallstopGenericPool<
                    Dictionary<TKey, TValue>
                >(
                    () => new Dictionary<TKey, TValue>(inComparer),
                    onRelease: dictionary => dictionary.Clear()
                ));
        }

        /// <summary>
        /// Gets or creates a pool for SortedDictionary&lt;TKey, TValue&gt; instances that use the specified comparer.
        /// </summary>
        /// <remarks>Distinct comparer instances get separate pools even when they compare equal.</remarks>
        /// <param name="comparer">The comparer to use for sorting keys.</param>
        /// <returns>A pool that creates SortedDictionary instances with the specified comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static WallstopGenericPool<SortedDictionary<TKey, TValue>> GetSortedDictionaryPool(
            IComparer<TKey> comparer
        )
        {
            return comparer == null
                ? throw new ArgumentNullException(nameof(comparer))
                : SortedDictionaryCache.GetOrAdd(
                    comparer,
                    static inComparer => new WallstopGenericPool<SortedDictionary<TKey, TValue>>(
                        () => new SortedDictionary<TKey, TValue>(inComparer),
                        onRelease: dictionary => dictionary.Clear()
                    )
                );
        }

        /// <summary>
        /// Checks if a Dictionary pool has been created for the specified equality comparer.
        /// </summary>
        /// <param name="comparer">The equality comparer to check for.</param>
        /// <returns>True if a pool exists for this comparer; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool HasDictionaryPool(IEqualityComparer<TKey> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            return DictionaryCache.ContainsKey(comparer);
        }

        /// <summary>
        /// Checks if a SortedDictionary pool has been created for the specified comparer.
        /// </summary>
        /// <param name="comparer">The comparer to check for.</param>
        /// <returns>True if a pool exists for this comparer; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool HasSortedDictionaryPool(IComparer<TKey> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            return SortedDictionaryCache.ContainsKey(comparer);
        }

        /// <summary>
        /// Destroys the Dictionary pool associated with the specified equality comparer and disposes of all pooled instances.
        /// </summary>
        /// <param name="comparer">The equality comparer whose pool should be destroyed.</param>
        /// <returns>True if the pool was found and destroyed; false if no pool existed for this comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool DestroyDictionaryPool(IEqualityComparer<TKey> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }
            if (
                !DictionaryCache.TryRemove(
                    comparer,
                    out WallstopGenericPool<Dictionary<TKey, TValue>> pool
                )
            )
            {
                return false;
            }
            pool.Dispose();
            return true;
        }

        /// <summary>
        /// Destroys the SortedDictionary pool associated with the specified comparer and disposes of all pooled instances.
        /// </summary>
        /// <param name="comparer">The comparer whose pool should be destroyed.</param>
        /// <returns>True if the pool was found and destroyed; false if no pool existed for this comparer.</returns>
        /// <exception cref="ArgumentNullException">Thrown when comparer is null.</exception>
        public static bool DestroySortedDictionaryPool(IComparer<TKey> comparer)
        {
            if (comparer == null)
            {
                throw new ArgumentNullException(nameof(comparer));
            }

            if (
                !SortedDictionaryCache.TryRemove(
                    comparer,
                    out WallstopGenericPool<SortedDictionary<TKey, TValue>> pool
                )
            )
            {
                return false;
            }

            pool.Dispose();
            return true;
        }

        // Separate holders, so that reading one pool does not create caches for the others.
        private static class DictionaryComparerPools
        {
            internal static readonly Cache<
                IEqualityComparer<TKey>,
                WallstopGenericPool<Dictionary<TKey, TValue>>
            > Cache = Buffers.CreateCache<
                IEqualityComparer<TKey>,
                WallstopGenericPool<Dictionary<TKey, TValue>>
            >();
        }

        private static class SortedDictionaryComparerPools
        {
            internal static readonly Cache<
                IComparer<TKey>,
                WallstopGenericPool<SortedDictionary<TKey, TValue>>
            > Cache = Buffers.CreateCache<
                IComparer<TKey>,
                WallstopGenericPool<SortedDictionary<TKey, TValue>>
            >();
        }
    }

#if SINGLE_THREADED
    /// <summary>
    /// A generic object pool that manages reusable instances of type T with configurable auto-purging.
    /// This single-threaded implementation uses a List for storage to support purging operations.
    /// </summary>
    /// <typeparam name="T">The type of objects to pool.</typeparam>
    /// <remarks>
    /// <para>
    /// The pool supports automatic purging of idle items and capacity-based eviction.
    /// Configure purge behavior using <see cref="PoolOptions{T}"/> or by setting properties directly.
    /// </para>
    /// <para>
    /// When <see cref="UseIntelligentPurging"/> is enabled, the pool tracks usage patterns and
    /// only purges items that are unlikely to be needed, avoiding GC churn from purge-allocate cycles.
    /// </para>
    /// <para>
    /// The pool automatically registers itself with <see cref="GlobalPoolRegistry"/> on creation
    /// and unregisters on disposal, enabling cross-pool operations like <see cref="PoolPurgeSettings.PurgeAllPools()"/>.
    /// </para>
    /// <para>
    /// Returning a <see cref="PooledResource{T}"/> invokes the configured release callback. If that
    /// callback disposes the pool, or if disposal wins a concurrent return, the returning item is
    /// retired through the disposal callback exactly once and is not added back to the pool.
    /// </para>
    /// <para>
    /// A purge removes its complete selected batch before callbacks run. Reentrant rental,
    /// disposal or purging cannot reuse those entries or interrupt their cleanup notifications.
    /// </para>
    /// <example>
    /// <code><![CDATA[
    /// // Create a pool with auto-purging
    /// PoolOptions<MyObject> options = new()
    /// {
    ///     MaxPoolSize = 100,
    ///     IdleTimeoutSeconds = 60f,
    ///     Triggers = PurgeTrigger.OnRent | PurgeTrigger.OnReturn
    /// };
    /// WallstopGenericPool<MyObject> pool = new(() => new MyObject(), options: options);
    ///
    /// // Create a pool with intelligent purging
    /// PoolOptions<MyObject> smartOptions = new()
    /// {
    ///     UseIntelligentPurging = true,
    ///     IdleTimeoutSeconds = 300f,
    ///     Triggers = PurgeTrigger.OnRent
    /// };
    /// WallstopGenericPool<MyObject> smartPool = new(() => new MyObject(), options: smartOptions);
    /// ]]></code>
    /// </example>
    /// </remarks>
    public sealed class WallstopGenericPool<T>
        : IDisposable,
            GlobalPoolRegistry.IPoolStatistics,
            IAutomaticPoolMaintenance
    {
        private const float MinAutoPurgeIntervalSeconds = 1.0f;

        /// <inheritdoc />
        public int CurrentPooledCount => _pool.Count;

        /// <inheritdoc />
        public float LastAccessTime => _lastAccessTime;

        /// <summary>
        /// Gets or sets the maximum number of items to retain in the pool.
        /// A value of 0 or less means unbounded (no size limit).
        /// </summary>
        public int MaxPoolSize { get; set; }

        /// <summary>
        /// Gets or sets the minimum number of items to always retain during purge operations.
        /// This is the absolute floor - pools never purge below this.
        /// </summary>
        public int MinRetainCount { get; set; }

        /// <summary>
        /// Gets or sets the warm retain count for active pools.
        /// Active pools (accessed within <see cref="IdleTimeoutSeconds"/>) keep this many items warm
        /// to avoid cold-start allocations. Idle pools purge to <see cref="MinRetainCount"/>.
        /// Effective floor = <c>max(MinRetainCount, isActive ? WarmRetainCount : 0)</c>.
        /// </summary>
        public int WarmRetainCount { get; set; }

        /// <summary>
        /// Gets or sets the idle timeout in seconds. Items idle longer than this are eligible for purging.
        /// A value of 0 or less disables idle timeout purging.
        /// </summary>
        public float IdleTimeoutSeconds { get; set; }

        /// <summary>
        /// Gets or sets the interval in seconds between periodic purge checks.
        /// Only used when <see cref="Triggers"/> includes <see cref="PurgeTrigger.Periodic"/>.
        /// </summary>
        public float PurgeIntervalSeconds { get; set; }

        /// <summary>
        /// Gets or sets when automatic purge operations should be triggered.
        /// </summary>
        public PurgeTrigger Triggers { get; set; }

        /// <summary>
        /// Gets or sets the callback invoked when an item is purged from the pool.
        /// Global budget enforcement invokes this callback after releasing the registry lock.
        /// </summary>
        public Action<T, PurgeReason> OnPurge { get; set; }

        /// <summary>
        /// Gets or sets whether intelligent purging is enabled.
        /// When enabled, the pool tracks usage patterns and avoids purging items likely to be needed.
        /// </summary>
        public bool UseIntelligentPurging { get; set; }

        /// <summary>
        /// Gets or sets the maximum number of items to purge per operation.
        /// Limits GC pressure by spreading large purge operations across multiple calls.
        /// A value of 0 or less means unlimited (purge all eligible items in one operation).
        /// </summary>
        /// <remarks>
        /// <para>
        /// When set to a positive value, purge operations will process at most this many items
        /// before returning, setting <see cref="HasPendingPurges"/> to true to continue
        /// on subsequent operations.
        /// </para>
        /// <para>
        /// Emergency purges (e.g., <see cref="PurgeReason.MemoryPressure"/>) bypass this limit
        /// to ensure memory is freed immediately when the system is under memory pressure.
        /// </para>
        /// </remarks>
        public int MaxPurgesPerOperation
        {
            get => _maxPurgesPerOperation;
            set => _maxPurgesPerOperation = Math.Max(0, value);
        }

        /// <summary>
        /// Gets whether there are pending purges that were deferred due to <see cref="MaxPurgesPerOperation"/>.
        /// When true, subsequent Rent/Return/Periodic operations will continue purging.
        /// </summary>
        public bool HasPendingPurges => _hasPendingPurges;

        /// <summary>
        /// Gets the current number of instances in the pool.
        /// </summary>
        internal int Count => _pool.Count;

        internal int CurrentlyRented => _usageTracker.CurrentlyRented;

        private readonly Func<T> _producer;
        private readonly Action<T> _onGet;
        private readonly Action<T> _onRelease;
        private readonly Action<T> _onDispose;
        private readonly Func<float> _timeProvider;
        private float _lastValidClockSample;
        private readonly PoolUsageTracker _usageTracker;

        private readonly List<PooledEntry> _pool = new();

        private long _rentCount;
        private long _returnCount;
        private long _purgeCount;
        private long _idleTimeoutPurges;
        private long _capacityPurges;
        private long _fullPurgeOperations;
        private long _partialPurgeOperations;
        private int _peakSize;
        private float _lastPeriodicPurge;
        private float _lastAccessTime;
        private bool _hasPendingPurges;
        private int _maxPurgesPerOperation;
        private float _lastAutoPurgeTime;

        // Single-threaded platforms need no volatile publication for disposal state.
        private bool _disposed;

        // Created by the first rent that needs each, so that a pool nobody rents from stays small.
        private Action<T> _returnAction;
        private Action<T> _untrackedReturnAction;

        /// <summary>
        /// Creates a new generic pool with the specified producer function and optional callbacks.
        /// </summary>
        /// <param name="producer">Function that creates new instances when the pool is empty.</param>
        /// <param name="preWarmCount">Number of instances to create and add to the pool during initialization. Default is 0.</param>
        /// <param name="onGet">Optional callback invoked when an instance is retrieved from the pool.</param>
        /// <param name="onRelease">Optional callback invoked when an instance is returned to the pool.</param>
        /// <param name="onDisposal">
        /// Optional callback invoked on every instance that leaves the pool forever -- pool
        /// <see cref="Dispose"/>, budget purge, memory-pressure purge, idle-timeout purge or a
        /// return into an already-disposed pool. Without it, such instances are dropped as-is, so
        /// an <c>IDisposable</c> <c>T</c> requires this callback to release its resources. Global
        /// budget enforcement invokes it after releasing the registry lock. It may run again from
        /// <c>onRelease</c>, so keep it short and non-throwing.
        /// </param>
        /// <param name="options">Optional pool configuration for auto-purging behavior.</param>
        /// <exception cref="ArgumentNullException">Thrown when producer is null.</exception>
        public WallstopGenericPool(
            Func<T> producer,
            int preWarmCount = 0,
            Action<T> onGet = null,
            Action<T> onRelease = null,
            Action<T> onDisposal = null,
            PoolOptions<T> options = null
        )
        {
            _producer = producer ?? throw new ArgumentNullException(nameof(producer));
            _onGet = onGet;
            _onRelease = onRelease;
            _onDispose = onDisposal;
            _timeProvider = options?.TimeProvider;

            MaxPoolSize = options?.MaxPoolSize ?? PoolOptions<T>.DefaultMaxPoolSize;
            MinRetainCount = options?.MinRetainCount ?? PoolOptions<T>.DefaultMinRetainCount;
            IdleTimeoutSeconds = options?.IdleTimeoutSeconds
                ?? PoolOptions<T>.DefaultIdleTimeoutSeconds;
            PurgeIntervalSeconds = options?.PurgeIntervalSeconds
                ?? PoolOptions<T>.DefaultPurgeIntervalSeconds;
            Triggers = options?.Triggers ?? PurgeTrigger.Periodic;
            OnPurge = options?.OnPurge;

            PoolPurgeEffectiveOptions effectiveOptions =
                PoolPurgeSettings.GetSizeAwareEffectiveOptions<T>();
            bool useIntelligent = options?.UseIntelligentPurging ?? effectiveOptions.Enabled;
            UseIntelligentPurging = useIntelligent;
            WarmRetainCount = options?.WarmRetainCount ?? effectiveOptions.WarmRetainCount;
            MaxPurgesPerOperation = options?.MaxPurgesPerOperation
                ?? effectiveOptions.MaxPurgesPerOperation;

            float rollingWindow = options?.RollingWindowSeconds
                ?? effectiveOptions.RollingWindowSeconds;
            float hysteresis = options?.HysteresisSeconds ?? effectiveOptions.HysteresisSeconds;
            float spikeThreshold = options?.SpikeThresholdMultiplier
                ?? effectiveOptions.SpikeThresholdMultiplier;
            float bufferMult = options?.BufferMultiplier ?? effectiveOptions.BufferMultiplier;

            _usageTracker = new PoolUsageTracker(
                rollingWindow,
                hysteresis,
                spikeThreshold,
                bufferMult
            );

            if (useIntelligent && !(options?.IdleTimeoutSeconds).HasValue)
            {
                IdleTimeoutSeconds = effectiveOptions.IdleTimeoutSeconds;
            }

            _lastPeriodicPurge = ReadClock();

            float warmTime = ReadClock();
            try
            {
                for (int i = 0; i < preWarmCount; ++i)
                {
                    T value = _producer();
                    try
                    {
                        _onGet?.Invoke(value);
                        _onRelease?.Invoke(value);
                        _pool.Add(new PooledEntry { Value = value, ReturnTime = warmTime });
                    }
                    catch
                    {
                        InvokeOnDispose(value);
                        throw;
                    }
                }
            }
            catch
            {
                foreach (PooledEntry entry in _pool)
                {
                    InvokeOnDispose(entry.Value);
                }
                _pool.Clear();
                throw;
            }
            int warmCount = _pool.Count;
            if (_peakSize < warmCount)
            {
                _peakSize = warmCount;
            }
            if (0 < warmCount)
            {
                // Callers prewarm a pool so that its first rent allocates nothing.
                _usageTracker.PrepareHistory();
                _returnAction = ReturnToPool;
            }

            GlobalPoolRegistry.Register(this);
        }

        /// <summary>
        /// Gets a pooled resource. When disposed, the resource is automatically returned to the pool.
        /// If the pool is empty, a new instance is created using the producer function.
        /// </summary>
        /// <remarks>
        /// A failed producer or acquisition callback balances active rental tracking. An item whose
        /// acquisition callback fails is retired through the disposal callback before the original
        /// failure propagates. Acquisition callbacks execute outside the storage lock.
        /// The configured release callback may dispose this pool. In that case the returned item is
        /// retired through the disposal callback instead of being retained.
        /// </remarks>
        /// <returns>A PooledResource wrapping the retrieved instance.</returns>
        public PooledResource<T> Get()
        {
            return Get(out _);
        }

        /// <summary>
        /// Gets a pooled resource and outputs the value. When disposed, the resource is automatically returned to the pool.
        /// If the pool is empty, a new instance is created using the producer function.
        /// </summary>
        /// <remarks>
        /// A failed producer or acquisition callback balances active rental tracking. An item whose
        /// acquisition callback fails is retired through the disposal callback before the original
        /// failure propagates. Acquisition callbacks execute outside the storage lock.
        /// The configured release callback may dispose this pool. In that case the returned item is
        /// retired through the disposal callback instead of being retained.
        /// </remarks>
        /// <param name="value">The retrieved instance.</param>
        /// <returns>A PooledResource wrapping the retrieved instance.</returns>
        public PooledResource<T> Get(out T value)
        {
            if (_disposed)
            {
                T produced = _producer();
                try
                {
                    _onGet?.Invoke(produced);
                }
                catch
                {
                    InvokeOnDispose(produced);
                    throw;
                }
                value = produced;
                return new PooledResource<T>(produced, GetUntrackedReturnAction());
            }

            float currentTime = ReadClock(out long rentsBeforeSample);

            if ((Triggers & PurgeTrigger.OnRent) != 0)
            {
                PurgeInternal(false, currentTime);
            }

            if ((Triggers & PurgeTrigger.Periodic) != 0)
            {
                TryPeriodicPurge(currentTime);
            }

            // A second rent can finish between the clock read and acquisition.
            if (rentsBeforeSample != _rentCount && currentTime < _lastAccessTime)
            {
                currentTime = _lastAccessTime;
            }
            if (_timeProvider != null && _lastValidClockSample < currentTime)
            {
                _lastValidClockSample = currentTime;
            }
            ++_rentCount;
            _lastAccessTime = currentTime;
            _usageTracker.RecordRent(currentTime);

            T rented;
            try
            {
                rented = AcquireValue();
            }
            catch
            {
                _usageTracker.RecordRetiredReturn();
                throw;
            }
            try
            {
                int totalInCirculation = _pool.Count + _usageTracker.CurrentlyRented;
                if (_peakSize < totalInCirculation)
                {
                    _peakSize = totalInCirculation;
                }
                _onGet?.Invoke(rented);
            }
            catch
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(rented);
                throw;
            }
            value = rented;
            return new PooledResource<T>(rented, _returnAction);
        }

        /// <summary>
        /// Explicitly purges eligible items from the pool.
        /// </summary>
        /// <returns>The number of items purged.</returns>
        public int Purge()
        {
            return PurgeInternal(true, ReadClock());
        }

        /// <summary>
        /// Explicitly purges eligible items from the pool with a specified reason.
        /// </summary>
        /// <param name="reason">The reason for purging (used in callbacks).</param>
        /// <param name="ignoreHysteresis">
        /// If <c>true</c>, bypasses the hysteresis check and purges immediately.
        /// Used for emergency purges (e.g., low memory situations).
        /// </param>
        /// <returns>The number of items purged.</returns>
        /// <remarks>
        /// This method purges all eligible items without respecting <see cref="MaxPurgesPerOperation"/> limits.
        /// It is treated as an explicit cleanup operation similar to <see cref="ForceFullPurge(PurgeReason, bool)"/>.
        /// Use this method when you need immediate, complete cleanup of the pool.
        /// </remarks>
        public int Purge(PurgeReason reason, bool ignoreHysteresis = false)
        {
            if (_disposed)
            {
                return 0;
            }

            float currentTime = ReadClock();

            // Idle-timeout cleanup must proceed even during hysteresis.
            bool shouldBypassHysteresis = ignoreHysteresis || reason == PurgeReason.IdleTimeout;
            if (
                !shouldBypassHysteresis
                && UseIntelligentPurging
                && _usageTracker.IsInHysteresisPeriod(currentTime)
            )
            {
                return 0;
            }

            // Explicit cleanup retains only the absolute minimum, not the warm target.
            int effectiveMinRetain = MinRetainCount;

            if (_pool.Count <= effectiveMinRetain)
            {
                return 0;
            }

            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            int purged = 0;

            for (int i = _pool.Count - 1; 0 <= i && effectiveMinRetain < _pool.Count; i--)
            {
                PooledEntry entry = _pool[i];
                _pool.RemoveAt(i);
                ++purged;
                ++_purgeCount;

                toPurge.Add(entry);
            }

            if (0 < purged)
            {
                ++_fullPurgeOperations;
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, reason);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        /// <summary>
        /// Forces a full purge that bypasses <see cref="MaxPurgesPerOperation"/> limits.
        /// Use this when immediate cleanup is required regardless of gradual purge settings.
        /// </summary>
        /// <returns>The number of items purged.</returns>
        /// <remarks>
        /// This method is useful for:
        /// <list type="bullet">
        ///   <item><description>Manual cleanup before application shutdown</description></item>
        ///   <item><description>Responding to memory pressure warnings</description></item>
        ///   <item><description>Testing and debugging pool behavior</description></item>
        /// </list>
        /// Unlike emergency purges (<see cref="PurgeReason.MemoryPressure"/>), this still respects
        /// <see cref="MinRetainCount"/> and intelligent purging hysteresis.
        /// </remarks>
        public int ForceFullPurge()
        {
            return PurgeInternalCore(true, ReadClock(), forceFullPurge: true);
        }

        /// <summary>
        /// Forces a full purge with a specified reason, bypassing <see cref="MaxPurgesPerOperation"/> limits.
        /// </summary>
        /// <param name="reason">The reason for purging (used in callbacks).</param>
        /// <param name="ignoreHysteresis">
        /// If <c>true</c>, bypasses the hysteresis check and purges immediately.
        /// Used for emergency purges (e.g., low memory situations).
        /// </param>
        /// <returns>The number of items purged.</returns>
        public int ForceFullPurge(PurgeReason reason, bool ignoreHysteresis = false)
        {
            if (_disposed)
            {
                return 0;
            }

            float currentTime = ReadClock();

            if (
                !ignoreHysteresis
                && UseIntelligentPurging
                && _usageTracker.IsInHysteresisPeriod(currentTime)
            )
            {
                return 0;
            }

            int effectiveMinRetain = MinRetainCount;

            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            int purged = 0;

            for (int i = _pool.Count - 1; 0 <= i && effectiveMinRetain < _pool.Count; i--)
            {
                PooledEntry entry = _pool[i];
                _pool.RemoveAt(i);
                ++purged;
                ++_purgeCount;

                toPurge.Add(entry);
            }

            _hasPendingPurges = false;

            if (0 < purged)
            {
                ++_fullPurgeOperations;
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, reason);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        /// <inheritdoc />
        public int PurgeForBudget(int count)
        {
            if (_disposed || count <= 0)
            {
                return 0;
            }

            int minRetain = MinRetainCount;
            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            int purged = 0;

            for (int i = _pool.Count - 1; 0 <= i && purged < count && minRetain < _pool.Count; i--)
            {
                PooledEntry entry = _pool[i];
                _pool.RemoveAt(i);
                ++purged;
                ++_purgeCount;

                toPurge.Add(entry);
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, PurgeReason.BudgetExceeded);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        /// <summary>
        /// Gets the current pool statistics.
        /// </summary>
        /// <returns>A snapshot of pool statistics.</returns>
        public PoolStatistics GetStatistics()
        {
            float currentTime = ReadClock();
            PoolFrequencyStatistics freqStats = _usageTracker.GetFrequencyStatistics(currentTime);

            return new PoolStatistics(
                currentSize: _pool.Count,
                peakSize: _peakSize,
                rentCount: _rentCount,
                returnCount: _returnCount,
                purgeCount: _purgeCount,
                idleTimeoutPurges: _idleTimeoutPurges,
                capacityPurges: _capacityPurges,
                fullPurgeOperations: _fullPurgeOperations,
                partialPurgeOperations: _partialPurgeOperations,
                rentalsPerMinute: freqStats.RentalsPerMinute,
                averageInterRentalTimeSeconds: freqStats.AverageInterRentalTimeSeconds,
                lastAccessTime: freqStats.LastAccessTime,
                isHighFrequency: freqStats.IsHighFrequency,
                isLowFrequency: freqStats.IsLowFrequency,
                isUnused: freqStats.IsUnused
            );
        }

        /// <summary>
        /// Disposes the pool. If an onDisposal callback was provided, it is invoked for each pooled instance.
        /// Otherwise, the pool is simply cleared.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            GlobalPoolRegistry.Unregister(this);

            if (_onDispose == null)
            {
                _pool.Clear();
                return;
            }

            foreach (PooledEntry entry in _pool)
            {
                InvokeOnDispose(entry.Value);
            }
            _pool.Clear();
        }

        internal int PurgeCritical(float currentTime)
        {
            int minRetain = MinRetainCount;
            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            int purged = 0;

            for (int i = _pool.Count - 1; 0 <= i && minRetain < _pool.Count; i--)
            {
                PooledEntry entry = _pool[i];
                _pool.RemoveAt(i);
                ++purged;
                ++_purgeCount;

                toPurge.Add(entry);
            }

            _hasPendingPurges = false;
            if (0 < purged)
            {
                ++_fullPurgeOperations;
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, PurgeReason.MemoryPressure);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        private void ReturnToPool(T value)
        {
            if (_disposed)
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(value);
                return;
            }

            float currentTime;
            try
            {
                _onRelease?.Invoke(value);
                currentTime = ReadClock();
            }
            catch
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(value);
                throw;
            }
            if (_disposed)
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(value);
                return;
            }

            _pool.Add(new PooledEntry { Value = value, ReturnTime = currentTime });
            ++_returnCount;
            _usageTracker.RecordReturn(currentTime);

            int currentCount = _pool.Count;
            if (_peakSize < currentCount)
            {
                _peakSize = currentCount;
            }

            if ((Triggers & PurgeTrigger.OnReturn) != 0)
            {
                PurgeInternal(false, currentTime);
            }

            if ((Triggers & PurgeTrigger.Periodic) != 0)
            {
                TryPeriodicPurge(currentTime);
            }

            GlobalPoolRegistry.TryEnforceBudgetIfNeeded();
        }

        private void TryPeriodicPurge(float currentTime)
        {
            if (PurgeIntervalSeconds <= 0f)
            {
                return;
            }

            if (PurgeIntervalSeconds <= currentTime - _lastPeriodicPurge)
            {
                _lastPeriodicPurge = currentTime;
                PurgeInternal(false, currentTime);
            }
        }

        private int PurgeInternal(bool isExplicit, float currentTime)
        {
            return PurgeInternalCore(isExplicit, currentTime, forceFullPurge: false);
        }

        private int PurgeInternalCore(bool isExplicit, float currentTime, bool forceFullPurge)
        {
            if (_disposed)
            {
                return 0;
            }

            if (_pool.Count == 0)
            {
                _hasPendingPurges = false;
                return 0;
            }

            // Without purge criteria, avoid scanning the pool; memory-pressure checks throttle themselves.
            if (!isExplicit && !forceFullPurge)
            {
                bool hasPurgeCriteria = 0f < IdleTimeoutSeconds || 0 < MaxPoolSize;
                if (!hasPurgeCriteria && !_hasPendingPurges)
                {
                    MemoryPressureMonitor.Update();
                    MemoryPressureLevel fastPathPressure = MemoryPressureMonitor.CurrentPressure;
                    if (fastPathPressure == MemoryPressureLevel.Critical)
                    {
                        return PurgeCritical(currentTime);
                    }
                    return 0;
                }
            }

            // Amortize automatic scans as in Caffeine; over-capacity pools bypass throttling to bound growth.
            if (!isExplicit && !forceFullPurge && !_hasPendingPurges)
            {
                int configuredMaxPoolSize = MaxPoolSize;
                bool appearsOverCapacity =
                    0 < configuredMaxPoolSize && configuredMaxPoolSize < _pool.Count;

                if (
                    !appearsOverCapacity
                    && currentTime - _lastAutoPurgeTime < MinAutoPurgeIntervalSeconds
                )
                {
                    return 0;
                }
            }

            MemoryPressureMonitor.Update();
            MemoryPressureLevel pressureLevel = MemoryPressureMonitor.CurrentPressure;

            if (pressureLevel == MemoryPressureLevel.Critical)
            {
                return PurgeCritical(currentTime);
            }

            float baseIdleTimeout = IdleTimeoutSeconds;
            int maxSize = MaxPoolSize;
            int minRetain = MinRetainCount;
            int warmRetain = WarmRetainCount;
            int maxPurgesLimit = forceFullPurge ? 0 : _maxPurgesPerOperation;
            bool useIntelligent = UseIntelligentPurging;

            PurgeParameters purgeParams = _usageTracker.GetPurgeParameters(
                currentTime,
                baseIdleTimeout,
                minRetain,
                warmRetain,
                useIntelligent,
                pressureLevel
            );

            float effectiveIdleTimeout = purgeParams.EffectiveIdleTimeout;
            int effectiveMinRetain = purgeParams.EffectiveMinRetainCount;
            if (0 < maxSize)
            {
                effectiveMinRetain = Math.Max(minRetain, Math.Min(effectiveMinRetain, maxSize));
            }
            int comfortableSize = purgeParams.ComfortableSize;
            bool inHysteresis = purgeParams.InHysteresis;

            bool hasIdleTimeout = 0f < effectiveIdleTimeout;
            bool hasMaxSize = 0 < maxSize;
            bool hasMaxPurgesLimit = 0 < maxPurgesLimit;

            if (inHysteresis && !hasIdleTimeout && (!hasMaxSize || _pool.Count <= maxSize))
            {
                return 0;
            }

            List<KeyValuePair<T, PurgeReason>> pendingCallbacks = null;
            PurgeBufferLease<KeyValuePair<T, PurgeReason>> pendingCallbacksLease = default;
            try
            {
                int purged = 0;
                bool hitPurgeLimit = false;
                bool moreEligibleItems = false;

                // Return times are ordered, so the first unexpired entry ends an idle-only scan.
                if (hasIdleTimeout && !hasMaxSize && !isExplicit && !inHysteresis)
                {
                    int expiredCount = 0;
                    foreach (PooledEntry entry in _pool)
                    {
                        if (_pool.Count - expiredCount <= effectiveMinRetain)
                        {
                            break;
                        }

                        if (hasMaxPurgesLimit && maxPurgesLimit <= expiredCount)
                        {
                            hitPurgeLimit = true;
                            moreEligibleItems = true;
                            break;
                        }

                        if (effectiveIdleTimeout <= (currentTime - entry.ReturnTime))
                        {
                            ++expiredCount;
                        }
                        else
                        {
                            // All subsequent items are newer, none can be expired
                            break;
                        }
                    }

                    // Remove entries before callbacks can reenter and rent them.
                    if (0 < expiredCount)
                    {
                        pendingCallbacksLease = PurgeBuffer<KeyValuePair<T, PurgeReason>>.Get(
                            out pendingCallbacks
                        );
                        for (int i = 0; i < expiredCount; ++i)
                        {
                            pendingCallbacks.Add(
                                new KeyValuePair<T, PurgeReason>(
                                    _pool[i].Value,
                                    PurgeReason.IdleTimeout
                                )
                            );
                        }

                        _pool.RemoveRange(0, expiredCount);
                        purged += expiredCount;
                        _purgeCount += expiredCount;
                        _idleTimeoutPurges += expiredCount;
                    }
                }
                else
                {
                    for (
                        int i = _pool.Count - 1;
                        0 <= i
                            && (
                                isExplicit
                                || hasIdleTimeout
                                || (hasMaxSize && maxSize < _pool.Count)
                                || comfortableSize < _pool.Count
                            )
                            && effectiveMinRetain < _pool.Count;
                        i--
                    )
                    {
                        if (hasMaxPurgesLimit && maxPurgesLimit <= purged)
                        {
                            hitPurgeLimit = true;
                            moreEligibleItems = true;
                            break;
                        }

                        PooledEntry entry = _pool[i];
                        PurgeReason reason = PurgeReason.Explicit;
                        bool shouldPurge = false;

                        if (
                            hasIdleTimeout
                            && effectiveIdleTimeout <= (currentTime - entry.ReturnTime)
                        )
                        {
                            reason = PurgeReason.IdleTimeout;
                            shouldPurge = true;
                            ++_idleTimeoutPurges;
                        }
                        else if (hasMaxSize && maxSize < _pool.Count)
                        {
                            reason = PurgeReason.CapacityExceeded;
                            shouldPurge = true;
                            ++_capacityPurges;
                        }
                        else if (!inHysteresis && isExplicit)
                        {
                            shouldPurge = true;
                        }

                        if (shouldPurge)
                        {
                            // Remove before invoking callbacks so reentrant rents cannot observe the purged entry.
                            _pool.RemoveAt(i);
                            ++purged;
                            ++_purgeCount;

                            if (pendingCallbacks == null)
                            {
                                pendingCallbacksLease = PurgeBuffer<
                                    KeyValuePair<T, PurgeReason>
                                >.Get(out pendingCallbacks);
                            }
                            pendingCallbacks.Add(
                                new KeyValuePair<T, PurgeReason>(entry.Value, reason)
                            );
                        }
                    }
                }

                if (hitPurgeLimit && moreEligibleItems)
                {
                    _hasPendingPurges = true;
                    ++_partialPurgeOperations;
                }
                else
                {
                    _hasPendingPurges = false;
                    if (0 < purged)
                    {
                        ++_fullPurgeOperations;
                    }
                }

                // Advance the throttle after empty scans too; over-capacity pools already bypass it.
                if (_lastAutoPurgeTime < currentTime)
                {
                    _lastAutoPurgeTime = currentTime;
                }

                if (pendingCallbacks != null)
                {
                    foreach (KeyValuePair<T, PurgeReason> pending in pendingCallbacks)
                    {
                        InvokeOnPurge(pending.Key, pending.Value);
                        InvokeOnDispose(pending.Key);
                    }
                }

                return purged;
            }
            finally
            {
                pendingCallbacksLease.Dispose();
            }
        }

        private void InvokeOnPurge(T value, PurgeReason reason)
        {
            if (OnPurge == null)
            {
                return;
            }

            try
            {
                OnPurge(value, reason);
            }
            catch { }
        }

        private T AcquireValue()
        {
            int count = _pool.Count;
            if (0 < count)
            {
                int index = count - 1;
                T value = _pool[index].Value;
                _pool.RemoveAt(index);
                return value;
            }
            // An item is only pooled after a rent or by prewarming, so the first rent comes here.
            _returnAction ??= ReturnToPool;
            return _producer();
        }

        private float ReadClock()
        {
            return _timeProvider == null ? GlobalPoolRegistry.ElapsedSeconds : ReadClock(out _);
        }

        private float ReadClock(out long rentsBeforeSample)
        {
            long priorRents = _rentCount;
            if (_timeProvider == null)
            {
                rentsBeforeSample = priorRents;
                return GlobalPoolRegistry.ElapsedSeconds;
            }

            float sample = _timeProvider();
            rentsBeforeSample = priorRents;
            return GlobalPoolRegistry.ResolveCustomClock(
                sample,
                priorRents != _rentCount,
                _lastAccessTime,
                ref _lastValidClockSample
            );
        }

        private Action<T> GetUntrackedReturnAction()
        {
            return _untrackedReturnAction ??= InvokeOnDispose;
        }

        private void InvokeOnDispose(T value)
        {
            if (_onDispose == null)
            {
                return;
            }

            try
            {
                _onDispose(value);
            }
            catch { }
        }

        void IAutomaticPoolMaintenance.Maintain()
        {
            if (_disposed)
            {
                return;
            }
            if ((Triggers & PurgeTrigger.Periodic) != 0)
            {
                TryPeriodicPurge(ReadClock());
            }
        }

        private struct PooledEntry
        {
            public T Value;
            public float ReturnTime;
        }
    }
#else
    /// <summary>
    /// A thread-safe generic object pool that manages reusable instances of type T with configurable auto-purging.
    /// This multi-threaded implementation uses locks for thread-safe storage and purging operations.
    /// </summary>
    /// <typeparam name="T">The type of objects to pool.</typeparam>
    /// <remarks>
    /// <para>
    /// The pool supports automatic purging of idle items and capacity-based eviction.
    /// Configure purge behavior using <see cref="PoolOptions{T}"/> or by setting properties directly.
    /// </para>
    /// <para>
    /// When <see cref="UseIntelligentPurging"/> is enabled, the pool tracks usage patterns and
    /// only purges items that are unlikely to be needed, avoiding GC churn from purge-allocate cycles.
    /// </para>
    /// <para>
    /// The pool automatically registers itself with <see cref="GlobalPoolRegistry"/> on creation
    /// and unregisters on disposal, enabling cross-pool operations like <see cref="PoolPurgeSettings.PurgeAllPools()"/>.
    /// </para>
    /// <para>
    /// Returning a <see cref="PooledResource{T}"/> invokes the configured release callback. If that
    /// callback disposes the pool, or if disposal wins a concurrent return, the returning item is
    /// retired through the disposal callback exactly once and is not added back to the pool.
    /// </para>
    /// <para>
    /// A purge removes its complete selected batch before callbacks run. Reentrant rental,
    /// disposal or purging cannot reuse those entries or interrupt their cleanup notifications.
    /// </para>
    /// <example>
    /// <code><![CDATA[
    /// // Create a pool with auto-purging
    /// PoolOptions<MyObject> options = new()
    /// {
    ///     MaxPoolSize = 100,
    ///     IdleTimeoutSeconds = 60f,
    ///     Triggers = PurgeTrigger.OnRent | PurgeTrigger.OnReturn
    /// };
    /// WallstopGenericPool<MyObject> pool = new(() => new MyObject(), options: options);
    ///
    /// // Create a pool with intelligent purging
    /// PoolOptions<MyObject> smartOptions = new()
    /// {
    ///     UseIntelligentPurging = true,
    ///     IdleTimeoutSeconds = 300f,
    ///     Triggers = PurgeTrigger.OnRent
    /// };
    /// WallstopGenericPool<MyObject> smartPool = new(() => new MyObject(), options: smartOptions);
    /// ]]></code>
    /// </example>
    /// </remarks>
    public sealed class WallstopGenericPool<T>
        : IDisposable,
            GlobalPoolRegistry.IPoolStatistics,
            IAutomaticPoolMaintenance
    {
        private const float MinAutoPurgeIntervalSeconds = 1.0f;

        /// <inheritdoc />
        public int CurrentPooledCount
        {
            get
            {
                lock (_lock)
                {
                    return _pool.Count;
                }
            }
        }

        /// <inheritdoc />
        public float LastAccessTime => Volatile.Read(ref _lastAccessTime);

        /// <summary>
        /// Gets or sets the maximum number of items to retain in the pool.
        /// A value of 0 or less means unbounded (no size limit).
        /// </summary>
        public int MaxPoolSize
        {
            get => Volatile.Read(ref _maxPoolSize);
            set => Volatile.Write(ref _maxPoolSize, value);
        }

        /// <summary>
        /// Gets or sets the minimum number of items to always retain during purge operations.
        /// This is the absolute floor - pools never purge below this.
        /// </summary>
        public int MinRetainCount
        {
            get => Volatile.Read(ref _minRetainCount);
            set => Volatile.Write(ref _minRetainCount, value);
        }

        /// <summary>
        /// Gets or sets the warm retain count for active pools.
        /// Active pools (accessed within <see cref="IdleTimeoutSeconds"/>) keep this many items warm
        /// to avoid cold-start allocations. Idle pools purge to <see cref="MinRetainCount"/>.
        /// Effective floor = <c>max(MinRetainCount, isActive ? WarmRetainCount : 0)</c>.
        /// </summary>
        public int WarmRetainCount
        {
            get => Volatile.Read(ref _warmRetainCount);
            set => Volatile.Write(ref _warmRetainCount, value);
        }

        /// <summary>
        /// Gets or sets the idle timeout in seconds. Items idle longer than this are eligible for purging.
        /// A value of 0 or less disables idle timeout purging.
        /// </summary>
        public float IdleTimeoutSeconds
        {
            get => Volatile.Read(ref _idleTimeoutSeconds);
            set => Volatile.Write(ref _idleTimeoutSeconds, value);
        }

        /// <summary>
        /// Gets or sets the interval in seconds between periodic purge checks.
        /// Only used when <see cref="Triggers"/> includes <see cref="PurgeTrigger.Periodic"/>.
        /// </summary>
        public float PurgeIntervalSeconds
        {
            get => Volatile.Read(ref _purgeIntervalSeconds);
            set => Volatile.Write(ref _purgeIntervalSeconds, value);
        }

        /// <summary>
        /// Gets or sets when automatic purge operations should be triggered.
        /// </summary>
        public PurgeTrigger Triggers
        {
            get => (PurgeTrigger)Volatile.Read(ref _triggers);
            set => Volatile.Write(ref _triggers, (int)value);
        }

        /// <summary>
        /// Gets or sets the callback invoked when an item is purged from the pool.
        /// Global budget enforcement invokes this callback after releasing the registry lock.
        /// This property is thread-safe.
        /// </summary>
        public Action<T, PurgeReason> OnPurge
        {
            get => Volatile.Read(ref _onPurge);
            set => Volatile.Write(ref _onPurge, value);
        }

        /// <summary>
        /// Gets or sets whether intelligent purging is enabled.
        /// When enabled, the pool tracks usage patterns and avoids purging items likely to be needed.
        /// </summary>
        public bool UseIntelligentPurging
        {
            get => Volatile.Read(ref _useIntelligentPurging) != 0;
            set => Volatile.Write(ref _useIntelligentPurging, value ? 1 : 0);
        }

        /// <summary>
        /// Gets or sets the maximum number of items to purge per operation.
        /// Limits GC pressure by spreading large purge operations across multiple calls.
        /// A value of 0 or less means unlimited (purge all eligible items in one operation).
        /// </summary>
        /// <remarks>
        /// <para>
        /// When set to a positive value, purge operations will process at most this many items
        /// before returning, setting <see cref="HasPendingPurges"/> to true to continue
        /// on subsequent operations.
        /// </para>
        /// <para>
        /// Emergency purges (e.g., <see cref="PurgeReason.MemoryPressure"/>) bypass this limit
        /// to ensure memory is freed immediately when the system is under memory pressure.
        /// </para>
        /// </remarks>
        public int MaxPurgesPerOperation
        {
            get => Volatile.Read(ref _maxPurgesPerOperation);
            set => Volatile.Write(ref _maxPurgesPerOperation, Math.Max(0, value));
        }

        /// <summary>
        /// Gets whether there are pending purges that were deferred due to <see cref="MaxPurgesPerOperation"/>.
        /// When true, subsequent Rent/Return/Periodic operations will continue purging.
        /// </summary>
        public bool HasPendingPurges => Volatile.Read(ref _hasPendingPurges) != 0;

        /// <summary>
        /// Gets the current number of instances in the pool.
        /// </summary>
        internal int Count
        {
            get
            {
                lock (_lock)
                {
                    return _pool.Count;
                }
            }
        }

        internal int CurrentlyRented => _usageTracker.CurrentlyRented;

        private readonly Func<T> _producer;
        private readonly Action<T> _onGet;
        private readonly Action<T> _onRelease;
        private readonly Action<T> _onDispose;
        private readonly Func<float> _timeProvider;
        private float _lastValidClockSample;
        private readonly object _lock = new();
        private readonly PoolUsageTracker _usageTracker;
        private Action<T, PurgeReason> _onPurge;

        /*
         * Created by the first rent that needs each, so that a pool nobody rents from stays small.
         * Both are written under _lock, or before the constructor publishes the pool, and every rent
         * takes _lock before it reads one.
         */
        private Action<T> _returnAction;
        private Action<T> _untrackedReturnAction;

        private readonly List<PooledEntry> _pool = new();

        private int _maxPoolSize;
        private int _minRetainCount;
        private int _warmRetainCount;
        private float _idleTimeoutSeconds;
        private float _purgeIntervalSeconds;
        private int _triggers;
        private int _useIntelligentPurging;

        private long _rentCount;
        private long _returnCount;
        private long _purgeCount;
        private long _idleTimeoutPurges;
        private long _capacityPurges;
        private long _fullPurgeOperations;
        private long _partialPurgeOperations;
        private int _peakSize;
        private float _lastPeriodicPurge;
        private float _lastAccessTime;
        private int _disposed;
        private int _hasPendingPurges;
        private int _maxPurgesPerOperation;
        private float _lastAutoPurgeTime;

        /// <summary>
        /// Creates a new thread-safe generic pool with the specified producer function and optional callbacks.
        /// </summary>
        /// <param name="producer">Function that creates new instances when the pool is empty.</param>
        /// <param name="preWarmCount">Number of instances to create and add to the pool during initialization. Default is 0.</param>
        /// <param name="onGet">Optional callback invoked when an instance is retrieved from the pool.</param>
        /// <param name="onRelease">Optional callback invoked when an instance is returned to the pool.</param>
        /// <param name="onDisposal">
        /// Optional callback invoked on every instance that leaves the pool forever -- pool
        /// <see cref="Dispose"/>, budget purge, memory-pressure purge, idle-timeout purge or a
        /// return into an already-disposed pool. Without it, such instances are dropped as-is, so
        /// an <c>IDisposable</c> <c>T</c> requires this callback to release its resources. Global
        /// budget enforcement invokes it after releasing the registry lock. It may run again from
        /// <c>onRelease</c>, so keep it short and non-throwing.
        /// </param>
        /// <param name="options">Optional pool configuration for auto-purging behavior.</param>
        /// <exception cref="ArgumentNullException">Thrown when producer is null.</exception>
        public WallstopGenericPool(
            Func<T> producer,
            int preWarmCount = 0,
            Action<T> onGet = null,
            Action<T> onRelease = null,
            Action<T> onDisposal = null,
            PoolOptions<T> options = null
        )
        {
            _producer = producer ?? throw new ArgumentNullException(nameof(producer));
            _onGet = onGet;
            _onRelease = onRelease;
            _onDispose = onDisposal;
            _timeProvider = options?.TimeProvider;

            _maxPoolSize = options?.MaxPoolSize ?? PoolOptions<T>.DefaultMaxPoolSize;
            _minRetainCount = options?.MinRetainCount ?? PoolOptions<T>.DefaultMinRetainCount;
            _idleTimeoutSeconds = options?.IdleTimeoutSeconds
                ?? PoolOptions<T>.DefaultIdleTimeoutSeconds;
            _purgeIntervalSeconds = options?.PurgeIntervalSeconds
                ?? PoolOptions<T>.DefaultPurgeIntervalSeconds;
            _triggers = (int)(options?.Triggers ?? PurgeTrigger.Periodic);
            OnPurge = options?.OnPurge;

            PoolPurgeEffectiveOptions effectiveOptions =
                PoolPurgeSettings.GetSizeAwareEffectiveOptions<T>();
            bool useIntelligent = options?.UseIntelligentPurging ?? effectiveOptions.Enabled;
            _useIntelligentPurging = useIntelligent ? 1 : 0;
            _warmRetainCount = options?.WarmRetainCount ?? effectiveOptions.WarmRetainCount;
            _maxPurgesPerOperation = Math.Max(
                0,
                options?.MaxPurgesPerOperation ?? effectiveOptions.MaxPurgesPerOperation
            );

            float rollingWindow = options?.RollingWindowSeconds
                ?? effectiveOptions.RollingWindowSeconds;
            float hysteresis = options?.HysteresisSeconds ?? effectiveOptions.HysteresisSeconds;
            float spikeThreshold = options?.SpikeThresholdMultiplier
                ?? effectiveOptions.SpikeThresholdMultiplier;
            float bufferMult = options?.BufferMultiplier ?? effectiveOptions.BufferMultiplier;

            _usageTracker = new PoolUsageTracker(
                rollingWindow,
                hysteresis,
                spikeThreshold,
                bufferMult,
                _lock
            );

            if (useIntelligent && !(options?.IdleTimeoutSeconds).HasValue)
            {
                _idleTimeoutSeconds = effectiveOptions.IdleTimeoutSeconds;
            }

            _lastPeriodicPurge = ReadClock();

            float warmTime = ReadClock();
            try
            {
                for (int i = 0; i < preWarmCount; ++i)
                {
                    T value = _producer();
                    try
                    {
                        _onGet?.Invoke(value);
                        _onRelease?.Invoke(value);
                        _pool.Add(new PooledEntry { Value = value, ReturnTime = warmTime });
                    }
                    catch
                    {
                        InvokeOnDispose(value);
                        throw;
                    }
                }
            }
            catch
            {
                foreach (PooledEntry entry in _pool)
                {
                    InvokeOnDispose(entry.Value);
                }
                _pool.Clear();
                throw;
            }
            int warmCount = _pool.Count;
            if (_peakSize < warmCount)
            {
                _peakSize = warmCount;
            }
            if (0 < warmCount)
            {
                // Callers prewarm a pool so that its first rent allocates nothing.
                _usageTracker.PrepareHistory();
                _returnAction = ReturnToPool;
            }

            GlobalPoolRegistry.Register(this);
        }

        /// <summary>
        /// Gets a pooled resource. When disposed, the resource is automatically returned to the pool.
        /// If the pool is empty, a new instance is created using the producer function.
        /// This method is thread-safe.
        /// </summary>
        /// <remarks>
        /// A failed producer or acquisition callback balances active rental tracking. An item whose
        /// acquisition callback fails is retired through the disposal callback before the original
        /// failure propagates. Acquisition callbacks execute outside the storage lock.
        /// The configured release callback may dispose this pool. In that case the returned item is
        /// retired through the disposal callback instead of being retained.
        /// </remarks>
        /// <returns>A PooledResource wrapping the retrieved instance.</returns>
        public PooledResource<T> Get()
        {
            return Get(out _);
        }

        /// <summary>
        /// Gets a pooled resource and outputs the value. When disposed, the resource is automatically returned to the pool.
        /// If the pool is empty, a new instance is created using the producer function.
        /// This method is thread-safe.
        /// </summary>
        /// <remarks>
        /// A failed producer or acquisition callback balances active rental tracking. An item whose
        /// acquisition callback fails is retired through the disposal callback before the original
        /// failure propagates. Acquisition callbacks execute outside the storage lock.
        /// The configured release callback may dispose this pool. In that case the returned item is
        /// retired through the disposal callback instead of being retained.
        /// </remarks>
        /// <param name="value">The retrieved instance.</param>
        /// <returns>A PooledResource wrapping the retrieved instance.</returns>
        public PooledResource<T> Get(out T value)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                T produced = _producer();
                try
                {
                    _onGet?.Invoke(produced);
                }
                catch
                {
                    InvokeOnDispose(produced);
                    throw;
                }
                value = produced;
                return new PooledResource<T>(produced, GetUntrackedReturnAction());
            }

            float currentTime = ReadClock(out long rentsBeforeSample);
            PurgeTrigger currentTriggers = Triggers;

            if ((currentTriggers & PurgeTrigger.OnRent) != 0)
            {
                PurgeInternal(false, currentTime);
            }

            if ((currentTriggers & PurgeTrigger.Periodic) != 0)
            {
                TryPeriodicPurge(currentTime);
            }

            T rented;
            try
            {
                rented = AcquireValue(currentTime, rentsBeforeSample);
            }
            catch
            {
                _usageTracker.RecordRetiredReturn();
                throw;
            }
            try
            {
                _onGet?.Invoke(rented);
            }
            catch
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(rented);
                throw;
            }
            value = rented;
            return new PooledResource<T>(rented, _returnAction);
        }

        /// <summary>
        /// Explicitly purges eligible items from the pool.
        /// This method is thread-safe.
        /// </summary>
        /// <returns>The number of items purged.</returns>
        public int Purge()
        {
            return PurgeInternal(true, ReadClock());
        }

        /// <summary>
        /// Explicitly purges eligible items from the pool with a specified reason.
        /// This method is thread-safe.
        /// </summary>
        /// <param name="reason">The reason for purging (used in callbacks).</param>
        /// <param name="ignoreHysteresis">
        /// If <c>true</c>, bypasses the hysteresis check and purges immediately.
        /// Used for emergency purges (e.g., low memory situations).
        /// </param>
        /// <returns>The number of items purged.</returns>
        /// <remarks>
        /// This method purges all eligible items without respecting <see cref="MaxPurgesPerOperation"/> limits.
        /// It is treated as an explicit cleanup operation similar to <see cref="ForceFullPurge(PurgeReason, bool)"/>.
        /// Use this method when you need immediate, complete cleanup of the pool.
        /// </remarks>
        public int Purge(PurgeReason reason, bool ignoreHysteresis = false)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return 0;
            }

            float currentTime = ReadClock();

            // Idle-timeout cleanup must proceed even during hysteresis.
            bool shouldBypassHysteresis = ignoreHysteresis || reason == PurgeReason.IdleTimeout;
            if (
                !shouldBypassHysteresis
                && UseIntelligentPurging
                && _usageTracker.IsInHysteresisPeriod(currentTime)
            )
            {
                return 0;
            }

            // Explicit cleanup retains only the absolute minimum, not the warm target.
            int effectiveMinRetain = MinRetainCount;

            // A stale count only defers cleanup or takes an unnecessary lock; the locked path rechecks it.
            if (_pool.Count <= effectiveMinRetain)
            {
                return 0;
            }

            // Renting a pooled list here can recursively trigger this purge and overflow the stack.
            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            lock (_lock)
            {
                for (int i = _pool.Count - 1; 0 <= i && effectiveMinRetain < _pool.Count; i--)
                {
                    toPurge.Add(_pool[i]);
                    _pool.RemoveAt(i);
                }
            }

            int purged = toPurge.Count;
            if (0 < purged)
            {
                Interlocked.Add(ref _purgeCount, purged);

                Interlocked.Increment(ref _fullPurgeOperations);
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, reason);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        /// <summary>
        /// Forces a full purge that bypasses <see cref="MaxPurgesPerOperation"/> limits.
        /// Use this when immediate cleanup is required regardless of gradual purge settings.
        /// </summary>
        /// <returns>The number of items purged.</returns>
        /// <remarks>
        /// This method is useful for:
        /// <list type="bullet">
        ///   <item><description>Manual cleanup before application shutdown</description></item>
        ///   <item><description>Responding to memory pressure warnings</description></item>
        ///   <item><description>Testing and debugging pool behavior</description></item>
        /// </list>
        /// Unlike emergency purges (<see cref="PurgeReason.MemoryPressure"/>), this still respects
        /// <see cref="MinRetainCount"/> and intelligent purging hysteresis.
        /// </remarks>
        public int ForceFullPurge()
        {
            return PurgeInternalCore(true, ReadClock(), forceFullPurge: true);
        }

        /// <summary>
        /// Forces a full purge with a specified reason, bypassing <see cref="MaxPurgesPerOperation"/> limits.
        /// </summary>
        /// <param name="reason">The reason for purging (used in callbacks).</param>
        /// <param name="ignoreHysteresis">
        /// If <c>true</c>, bypasses the hysteresis check and purges immediately.
        /// Used for emergency purges (e.g., low memory situations).
        /// </param>
        /// <returns>The number of items purged.</returns>
        public int ForceFullPurge(PurgeReason reason, bool ignoreHysteresis = false)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return 0;
            }

            float currentTime = ReadClock();

            if (
                !ignoreHysteresis
                && UseIntelligentPurging
                && _usageTracker.IsInHysteresisPeriod(currentTime)
            )
            {
                return 0;
            }

            int effectiveMinRetain = MinRetainCount;

            // Renting a pooled list here can recursively trigger this purge.
            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            lock (_lock)
            {
                for (int i = _pool.Count - 1; 0 <= i && effectiveMinRetain < _pool.Count; i--)
                {
                    toPurge.Add(_pool[i]);
                    _pool.RemoveAt(i);
                }
            }

            Volatile.Write(ref _hasPendingPurges, 0);

            int purged = toPurge.Count;
            if (0 < purged)
            {
                Interlocked.Add(ref _purgeCount, purged);
                Interlocked.Increment(ref _fullPurgeOperations);
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, reason);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        /// <inheritdoc />
        public int PurgeForBudget(int count)
        {
            if (Volatile.Read(ref _disposed) != 0 || count <= 0)
            {
                return 0;
            }

            int minRetain = MinRetainCount;

            // Renting a pooled list here can recursively trigger this purge.
            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            lock (_lock)
            {
                for (
                    int i = _pool.Count - 1;
                    0 <= i && toPurge.Count < count && minRetain < _pool.Count;
                    i--
                )
                {
                    toPurge.Add(_pool[i]);
                    _pool.RemoveAt(i);
                }
            }

            int purged = toPurge.Count;
            if (0 < purged)
            {
                Interlocked.Add(ref _purgeCount, purged);
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, PurgeReason.BudgetExceeded);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        /// <summary>
        /// Gets the current pool statistics.
        /// This method is thread-safe.
        /// </summary>
        /// <returns>A snapshot of pool statistics.</returns>
        public PoolStatistics GetStatistics()
        {
            float currentTime = ReadClock();
            int currentSize;
            lock (_lock)
            {
                currentSize = _pool.Count;
            }

            PoolFrequencyStatistics freqStats = _usageTracker.GetFrequencyStatistics(currentTime);

            return new PoolStatistics(
                currentSize: currentSize,
                peakSize: Volatile.Read(ref _peakSize),
                rentCount: Interlocked.Read(ref _rentCount),
                returnCount: Interlocked.Read(ref _returnCount),
                purgeCount: Interlocked.Read(ref _purgeCount),
                idleTimeoutPurges: Interlocked.Read(ref _idleTimeoutPurges),
                capacityPurges: Interlocked.Read(ref _capacityPurges),
                fullPurgeOperations: Interlocked.Read(ref _fullPurgeOperations),
                partialPurgeOperations: Interlocked.Read(ref _partialPurgeOperations),
                rentalsPerMinute: freqStats.RentalsPerMinute,
                averageInterRentalTimeSeconds: freqStats.AverageInterRentalTimeSeconds,
                lastAccessTime: freqStats.LastAccessTime,
                isHighFrequency: freqStats.IsHighFrequency,
                isLowFrequency: freqStats.IsLowFrequency,
                isUnused: freqStats.IsUnused
            );
        }

        /// <summary>
        /// Disposes the pool. If an onDisposal callback was provided, it is invoked for each pooled instance.
        /// Otherwise, the pool is simply cleared.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            GlobalPoolRegistry.Unregister(this);

            using PurgeBufferLease<PooledEntry> toDisposeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toDispose
            );
            lock (_lock)
            {
                toDispose.AddRange(_pool);
                _pool.Clear();
            }

            if (_onDispose == null)
            {
                return;
            }

            foreach (PooledEntry entry in toDispose)
            {
                InvokeOnDispose(entry.Value);
            }
        }

        internal int PurgeCritical(float currentTime)
        {
            int minRetain = MinRetainCount;

            using PurgeBufferLease<PooledEntry> toPurgeLease = PurgeBuffer<PooledEntry>.Get(
                out List<PooledEntry> toPurge
            );
            lock (_lock)
            {
                for (int i = _pool.Count - 1; 0 <= i && minRetain < _pool.Count; i--)
                {
                    toPurge.Add(_pool[i]);
                    _pool.RemoveAt(i);
                }
            }

            Volatile.Write(ref _hasPendingPurges, 0);

            int purged = toPurge.Count;
            if (0 < purged)
            {
                Interlocked.Add(ref _purgeCount, purged);
                Interlocked.Increment(ref _fullPurgeOperations);
            }

            foreach (PooledEntry entry in toPurge)
            {
                InvokeOnPurge(entry.Value, PurgeReason.MemoryPressure);
                InvokeOnDispose(entry.Value);
            }

            return purged;
        }

        private void ReturnToPool(T value)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(value);
                return;
            }

            float currentTime;
            try
            {
                _onRelease?.Invoke(value);
                currentTime = ReadClock();
            }
            catch
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(value);
                throw;
            }
            bool disposeReturnedValue;

            lock (_lock)
            {
                disposeReturnedValue = Volatile.Read(ref _disposed) != 0;
                if (!disposeReturnedValue)
                {
                    _usageTracker.RecordReturnCore(currentTime);
                    _pool.Add(new PooledEntry { Value = value, ReturnTime = currentTime });
                    Interlocked.Increment(ref _returnCount);

                    int currentCount = _pool.Count;
                    UpdatePeakSize(currentCount);
                }
            }

            if (disposeReturnedValue)
            {
                _usageTracker.RecordRetiredReturn();
                InvokeOnDispose(value);
                return;
            }

            PurgeTrigger currentTriggers = Triggers;

            if ((currentTriggers & PurgeTrigger.OnReturn) != 0)
            {
                PurgeInternal(false, currentTime);
            }

            if ((currentTriggers & PurgeTrigger.Periodic) != 0)
            {
                TryPeriodicPurge(currentTime);
            }

            GlobalPoolRegistry.TryEnforceBudgetIfNeeded();
        }

        private void TryPeriodicPurge(float currentTime)
        {
            float interval = PurgeIntervalSeconds;
            if (interval <= 0f)
            {
                return;
            }

            float lastPurge = Volatile.Read(ref _lastPeriodicPurge);

            if (interval <= currentTime - lastPurge)
            {
                float original = Interlocked.CompareExchange(
                    ref _lastPeriodicPurge,
                    currentTime,
                    lastPurge
                );
                if (original == lastPurge)
                {
                    PurgeInternal(false, currentTime);
                }
            }
        }

        private int PurgeInternal(bool isExplicit, float currentTime)
        {
            return PurgeInternalCore(isExplicit, currentTime, forceFullPurge: false);
        }

        private int PurgeInternalCore(bool isExplicit, float currentTime, bool forceFullPurge)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return 0;
            }

            // A stale count only defers cleanup or takes an unnecessary lock; the locked path rechecks it.
            if (_pool.Count == 0)
            {
                Volatile.Write(ref _hasPendingPurges, 0);
                return 0;
            }

            if (!isExplicit && !forceFullPurge)
            {
                bool hasPurgeCriteria = 0f < IdleTimeoutSeconds || 0 < MaxPoolSize;
                if (!hasPurgeCriteria && Volatile.Read(ref _hasPendingPurges) == 0)
                {
                    MemoryPressureMonitor.Update();
                    MemoryPressureLevel fastPathPressure = MemoryPressureMonitor.CurrentPressure;
                    if (fastPathPressure == MemoryPressureLevel.Critical)
                    {
                        return PurgeCritical(currentTime);
                    }
                    return 0;
                }
            }

            // Amortize scans as in Caffeine; over-capacity pools bypass throttling and the lock rechecks stale counts.
            if (!isExplicit && !forceFullPurge && Volatile.Read(ref _hasPendingPurges) == 0)
            {
                int configuredMaxPoolSize = MaxPoolSize;
                int sizeHint = _pool.Count;
                bool appearsOverCapacity =
                    0 < configuredMaxPoolSize && configuredMaxPoolSize < sizeHint;

                if (!appearsOverCapacity)
                {
                    float lastPurge = Volatile.Read(ref _lastAutoPurgeTime);
                    if (currentTime - lastPurge < MinAutoPurgeIntervalSeconds)
                    {
                        return 0;
                    }
                }
            }

            MemoryPressureMonitor.Update();
            MemoryPressureLevel pressureLevel = MemoryPressureMonitor.CurrentPressure;

            if (pressureLevel == MemoryPressureLevel.Critical)
            {
                return PurgeCritical(currentTime);
            }

            float baseIdleTimeout = IdleTimeoutSeconds;
            int maxSize = MaxPoolSize;
            int minRetain = MinRetainCount;
            int warmRetain = WarmRetainCount;
            int maxPurgesLimit = forceFullPurge ? 0 : MaxPurgesPerOperation;
            bool useIntelligent = UseIntelligentPurging;

            PurgeParameters purgeParams = _usageTracker.GetPurgeParameters(
                currentTime,
                baseIdleTimeout,
                minRetain,
                warmRetain,
                useIntelligent,
                pressureLevel
            );

            float effectiveIdleTimeout = purgeParams.EffectiveIdleTimeout;
            int effectiveMinRetain = purgeParams.EffectiveMinRetainCount;
            if (0 < maxSize)
            {
                effectiveMinRetain = Math.Max(minRetain, Math.Min(effectiveMinRetain, maxSize));
            }
            int comfortableSize = purgeParams.ComfortableSize;
            bool inHysteresis = purgeParams.InHysteresis;

            bool hasIdleTimeout = 0f < effectiveIdleTimeout;
            bool hasMaxSize = 0 < maxSize;
            bool hasMaxPurgesLimit = 0 < maxPurgesLimit;

            if (inHysteresis && !hasIdleTimeout && (!hasMaxSize || _pool.Count <= maxSize))
            {
                return 0;
            }

            // Renting a pooled list here can recursively trigger this purge and overflow the stack.
            List<PooledEntry> entriesToPurge = null;
            PurgeBufferLease<PooledEntry> entriesToPurgeLease = default;
            List<PurgeReason> purgeReasons = null;
            PurgeBufferLease<PurgeReason> purgeReasonsLease = default;
            try
            {
                int purgeCount = 0;
                bool hitPurgeLimit = false;
                bool moreEligibleItems = false;

                lock (_lock)
                {
                    if (hasIdleTimeout && !hasMaxSize && !isExplicit && !inHysteresis)
                    {
                        int expiredCount = 0;
                        foreach (PooledEntry entry in _pool)
                        {
                            if (_pool.Count - expiredCount <= effectiveMinRetain)
                            {
                                break;
                            }

                            if (hasMaxPurgesLimit && maxPurgesLimit <= expiredCount)
                            {
                                hitPurgeLimit = true;
                                moreEligibleItems = true;
                                break;
                            }

                            if (effectiveIdleTimeout <= (currentTime - entry.ReturnTime))
                            {
                                if (entriesToPurge == null)
                                {
                                    entriesToPurgeLease = PurgeBuffer<PooledEntry>.Get(
                                        out entriesToPurge
                                    );
                                }
                                if (purgeReasons == null)
                                {
                                    purgeReasonsLease = PurgeBuffer<PurgeReason>.Get(
                                        out purgeReasons
                                    );
                                }
                                entriesToPurge.Add(entry);
                                purgeReasons.Add(PurgeReason.IdleTimeout);
                                ++expiredCount;
                                Interlocked.Increment(ref _idleTimeoutPurges);
                            }
                            else
                            {
                                break;
                            }
                        }

                        if (0 < expiredCount)
                        {
                            _pool.RemoveRange(0, expiredCount);
                            purgeCount += expiredCount;
                        }
                    }
                    else
                    {
                        for (
                            int i = _pool.Count - 1;
                            0 <= i
                                && (
                                    isExplicit
                                    || hasIdleTimeout
                                    || (hasMaxSize && maxSize < _pool.Count)
                                    || comfortableSize < _pool.Count
                                )
                                && effectiveMinRetain < _pool.Count;
                            i--
                        )
                        {
                            if (hasMaxPurgesLimit && maxPurgesLimit <= purgeCount)
                            {
                                hitPurgeLimit = true;
                                moreEligibleItems = true;
                                break;
                            }

                            PooledEntry entry = _pool[i];
                            PurgeReason reason = PurgeReason.Explicit;
                            bool shouldPurge = false;

                            if (
                                hasIdleTimeout
                                && effectiveIdleTimeout <= (currentTime - entry.ReturnTime)
                            )
                            {
                                reason = PurgeReason.IdleTimeout;
                                shouldPurge = true;
                                Interlocked.Increment(ref _idleTimeoutPurges);
                            }
                            else if (hasMaxSize && maxSize < _pool.Count)
                            {
                                reason = PurgeReason.CapacityExceeded;
                                shouldPurge = true;
                                Interlocked.Increment(ref _capacityPurges);
                            }
                            else if (!inHysteresis && isExplicit)
                            {
                                shouldPurge = true;
                            }

                            if (shouldPurge)
                            {
                                if (entriesToPurge == null)
                                {
                                    entriesToPurgeLease = PurgeBuffer<PooledEntry>.Get(
                                        out entriesToPurge
                                    );
                                }
                                if (purgeReasons == null)
                                {
                                    purgeReasonsLease = PurgeBuffer<PurgeReason>.Get(
                                        out purgeReasons
                                    );
                                }
                                entriesToPurge.Add(entry);
                                purgeReasons.Add(reason);
                                _pool.RemoveAt(i);
                                ++purgeCount;
                            }
                        }
                    }
                }

                if (hitPurgeLimit && moreEligibleItems)
                {
                    Volatile.Write(ref _hasPendingPurges, 1);
                    Interlocked.Increment(ref _partialPurgeOperations);
                }
                else
                {
                    Volatile.Write(ref _hasPendingPurges, 0);
                    if (0 < purgeCount)
                    {
                        Interlocked.Increment(ref _fullPurgeOperations);
                    }
                }

                Interlocked.Add(ref _purgeCount, purgeCount);

                if (entriesToPurge != null)
                {
                    for (int i = 0; i < entriesToPurge.Count; ++i)
                    {
                        InvokeOnPurge(entriesToPurge[i].Value, purgeReasons[i]);
                        InvokeOnDispose(entriesToPurge[i].Value);
                    }
                }

                // Advance after empty scans too; CAS max prevents out-of-order callers from regressing the throttle clock.
                while (true)
                {
                    float current = Volatile.Read(ref _lastAutoPurgeTime);
                    if (!(current < currentTime))
                    {
                        break;
                    }
                    float observed = Interlocked.CompareExchange(
                        ref _lastAutoPurgeTime,
                        currentTime,
                        current
                    );
                    if (observed == current)
                    {
                        break;
                    }
                }

                return purgeCount;
            }
            finally
            {
                entriesToPurgeLease.Dispose();
                purgeReasonsLease.Dispose();
            }
        }

        private void InvokeOnPurge(T value, PurgeReason reason)
        {
            if (OnPurge == null)
            {
                return;
            }

            try
            {
                OnPurge(value, reason);
            }
            catch { }
        }

        private T AcquireValue(float currentTime, long rentsBeforeSample)
        {
            lock (_lock)
            {
                // A second rent can finish between the clock read and acquisition.
                if (rentsBeforeSample != _rentCount && currentTime < _lastAccessTime)
                {
                    currentTime = _lastAccessTime;
                }
                if (_timeProvider != null && _lastValidClockSample < currentTime)
                {
                    _lastValidClockSample = currentTime;
                }
                Volatile.Write(ref _lastAccessTime, currentTime);
                Volatile.Write(ref _rentCount, _rentCount + 1);
                int currentlyRented = _usageTracker.RecordRentCore(currentTime);
                int count = _pool.Count;
                if (0 < count)
                {
                    int index = count - 1;
                    T value = _pool[index].Value;
                    _pool.RemoveAt(index);
                    int totalInCirculation = index + currentlyRented;
                    UpdatePeakSize(totalInCirculation);
                    return value;
                }
                // An item is only pooled after a rent or by prewarming, so the first rent comes here.
                _returnAction ??= ReturnToPool;
            }
            T produced = _producer();
            int producedTotalInCirculation = CurrentPooledCount + _usageTracker.CurrentlyRented;
            UpdatePeakSize(producedTotalInCirculation);
            return produced;
        }

        private void UpdatePeakSize(int totalInCirculation)
        {
            int peak = _peakSize;
            while (peak < totalInCirculation)
            {
                int original = Interlocked.CompareExchange(ref _peakSize, totalInCirculation, peak);
                if (original == peak)
                {
                    break;
                }
                peak = original;
            }
        }

        private float ReadClock()
        {
            return _timeProvider == null ? GlobalPoolRegistry.ElapsedSeconds : ReadClock(out _);
        }

        private float ReadClock(out long rentsBeforeSample)
        {
            long priorRents = Volatile.Read(ref _rentCount);
            if (_timeProvider == null)
            {
                rentsBeforeSample = priorRents;
                return GlobalPoolRegistry.ElapsedSeconds;
            }

            float sample = _timeProvider();
            lock (_lock)
            {
                rentsBeforeSample = priorRents;
                return GlobalPoolRegistry.ResolveCustomClock(
                    sample,
                    priorRents != _rentCount,
                    _lastAccessTime,
                    ref _lastValidClockSample
                );
            }
        }

        private Action<T> GetUntrackedReturnAction()
        {
            lock (_lock)
            {
                return _untrackedReturnAction ??= InvokeOnDispose;
            }
        }

        private void InvokeOnDispose(T value)
        {
            if (_onDispose == null)
            {
                return;
            }

            try
            {
                _onDispose(value);
            }
            catch { }
        }

        void IAutomaticPoolMaintenance.Maintain()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }
            if ((Triggers & PurgeTrigger.Periodic) != 0)
            {
                TryPeriodicPurge(ReadClock());
            }
        }

        private struct PooledEntry
        {
            public T Value;
            public float ReturnTime;
        }
    }
#endif

    /// <summary>
    /// A static array pool that provides pooled arrays of specific sizes.
    /// Arrays are cleared (set to default values) when returned to the pool.
    /// </summary>
    /// <typeparam name="T">The element type for the arrays.</typeparam>
    /// <remarks>
    /// <para>
    /// Unlike <see cref="SystemArrayPool{T}"/>, this pool returns arrays of the <em>exact</em> requested size,
    /// making it ideal for fixed-size or predictable-size scenarios where memory efficiency is important.
    /// </para>
    /// <para>
    /// Arrays are automatically cleared when returned to the pool to prevent data leakage.
    /// </para>
    /// <para>
    /// <strong>Thread Safety:</strong> every operation is thread-safe, and renting or returning an
    /// array allocates nothing once a size has been seen. When <c>SINGLE_THREADED</c> is defined the
    /// synchronization is compiled out.
    /// </para>
    /// <para>
    /// <strong>⚠️ MEMORY LEAK WARNING:</strong> This pool creates a separate pool bucket for EVERY unique
    /// size requested. If you pass variable sizes (user input, collection.Count, dynamic values), each unique
    /// size creates a new bucket that persists forever, causing unbounded memory growth.
    /// </para>
    /// <para>
    /// <strong>SAFE uses:</strong>
    /// <list type="bullet">
    ///   <item><description>Compile-time constants: <c>Get(16)</c>, <c>Get(64)</c>, <c>Get(256)</c></description></item>
    ///   <item><description>Algorithm-bounded sizes with small fixed upper limits</description></item>
    ///   <item><description>PRNG internal state buffers (fixed sizes like 16, 32, 64 bytes)</description></item>
    ///   <item><description>Sizes from a small, known set of values</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <strong>UNSAFE uses (will leak memory):</strong>
    /// <list type="bullet">
    ///   <item><description><c>Get(userInput)</c> — Every unique user value creates a permanent bucket</description></item>
    ///   <item><description><c>Get(collection.Count)</c> — Every unique collection size leaks memory</description></item>
    ///   <item><description><c>Get(random.Next(1, 1000))</c> — Creates up to 1000 permanent buckets</description></item>
    ///   <item><description><c>Get(dynamicCalculation)</c> — Unbounded sizes = unbounded memory</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <strong>Rule of thumb:</strong> If you cannot enumerate ALL possible sizes at compile time,
    /// use <see cref="SystemArrayPool{T}"/> instead.
    /// </para>
    /// </remarks>
    public static class WallstopArrayPool<T>
    {
        private static readonly PoolBucketMap<T[]> Pool = new();
        private static readonly Action<T[]> OnRelease = Release;

        /// <summary>
        /// Gets a pooled array of the specified size. When disposed, the array is cleared and returned to the pool.
        /// This method is thread-safe.
        /// </summary>
        /// <param name="size">The size of the array to retrieve. Must be non-negative.</param>
        /// <returns>A <see cref="PooledArray{T}"/> wrapping an array of the exact specified size.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when size is negative.</exception>
        public static PooledArray<T> Get(int size)
        {
            return Get(size, out _);
        }

        /// <summary>
        /// Gets a pooled array of the specified size and outputs the value. When disposed, the array is cleared and returned to the pool.
        /// This method is thread-safe.
        /// </summary>
        /// <param name="size">The size of the array to retrieve. Must be non-negative.</param>
        /// <param name="array">The retrieved array. Will be exactly <paramref name="size"/> elements.</param>
        /// <returns>A <see cref="PooledArray{T}"/> wrapping an array of the exact specified size.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when size is negative.</exception>
        public static PooledArray<T> Get(int size, out T[] array)
        {
            switch (size)
            {
                case < 0:
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(size),
                        size,
                        "Must be non-negative."
                    );
                }
                case 0:
                {
                    array = Array.Empty<T>();
                    return new PooledArray<T>(array, 0, null);
                }
            }

            if (!Pool.Bucket(size).TryRent(out T[] rented))
            {
                rented = new T[size];
            }

            array = rented;
            return new PooledArray<T>(rented, size, OnRelease);
        }

        private static void Release(T[] resource)
        {
            int length = resource.Length;
            Array.Clear(resource, 0, length);
            Pool.Bucket(length).Return(resource);
        }
    }

    /// <summary>
    /// A fast static array pool optimized for index-based lookup with minimal overhead.
    /// Unlike WallstopArrayPool, arrays are NOT cleared when returned to the pool, providing better performance.
    /// </summary>
    /// <typeparam name="T">The element type for the arrays. Must be an unmanaged type.</typeparam>
    /// <remarks>
    /// <para>
    /// <strong>Warning:</strong> This pool does NOT clear arrays on release. Arrays may contain
    /// data from previous uses. Only use this pool when you will overwrite all array contents
    /// before reading, or when stale data is acceptable.
    /// </para>
    /// <para>
    /// Unlike <see cref="SystemArrayPool{T}"/>, this pool returns arrays of the <em>exact</em> requested size.
    /// </para>
    /// <para>
    /// <strong>Thread Safety:</strong> every operation is thread-safe, and renting or returning an
    /// array allocates nothing once a size has been seen. When <c>SINGLE_THREADED</c> is defined the
    /// synchronization is compiled out.
    /// </para>
    /// <para>
    /// <strong>⚠️ MEMORY LEAK WARNING:</strong> This pool creates a separate pool bucket for EVERY unique
    /// size requested. If you pass variable sizes (user input, collection.Count, dynamic values), each unique
    /// size creates a new bucket that persists forever, causing unbounded memory growth.
    /// </para>
    /// <para>
    /// <strong>SAFE uses:</strong>
    /// <list type="bullet">
    ///   <item><description>Compile-time constants: <c>Get(16)</c>, <c>Get(64)</c>, <c>Get(256)</c></description></item>
    ///   <item><description>Algorithm-bounded sizes with small fixed upper limits</description></item>
    ///   <item><description>PRNG internal state buffers (fixed sizes like 16, 32, 64 bytes)</description></item>
    ///   <item><description>Sizes from a small, known set of values</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <strong>UNSAFE uses (will leak memory):</strong>
    /// <list type="bullet">
    ///   <item><description><c>Get(userInput)</c> — Every unique user value creates a permanent bucket</description></item>
    ///   <item><description><c>Get(collection.Count)</c> — Every unique collection size leaks memory</description></item>
    ///   <item><description><c>Get(random.Next(1, 1000))</c> — Creates up to 1000 permanent buckets</description></item>
    ///   <item><description><c>Get(dynamicCalculation)</c> — Unbounded sizes = unbounded memory</description></item>
    /// </list>
    /// </para>
    /// <para>
    /// <strong>Rule of thumb:</strong> If you cannot enumerate ALL possible sizes at compile time,
    /// use <see cref="SystemArrayPool{T}"/> instead.
    /// </para>
    /// </remarks>
    public static class WallstopFastArrayPool<T>
        where T : unmanaged
    {
        internal static readonly PoolBucketTable<T[]> Pool = new();
        private static readonly Action<T[]> OnRelease = Release;

        /// <summary>
        /// Gets a pooled array of the specified size. When disposed, the array is returned to the pool WITHOUT being cleared.
        /// This method is thread-safe.
        /// </summary>
        /// <param name="size">The size of the array to retrieve. Must be non-negative.</param>
        /// <returns>A <see cref="PooledArray{T}"/> wrapping an array of the exact specified size.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when size is negative.</exception>
        /// <remarks>Arrays are NOT cleared on return. The caller is responsible for clearing if needed.</remarks>
        public static PooledArray<T> Get(int size)
        {
            return Get(size, out _);
        }

        /// <summary>
        /// Gets a pooled array of the specified size and outputs the value. When disposed, the array is returned to the pool WITHOUT being cleared.
        /// This method is thread-safe.
        /// </summary>
        /// <param name="size">The size of the array to retrieve. Must be non-negative.</param>
        /// <param name="array">The retrieved array. Will be exactly <paramref name="size"/> elements.</param>
        /// <returns>A <see cref="PooledArray{T}"/> wrapping an array of the exact specified size.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when size is negative.</exception>
        /// <remarks>Arrays are NOT cleared on return. The caller is responsible for clearing if needed.</remarks>
        public static PooledArray<T> Get(int size, out T[] array)
        {
            switch (size)
            {
                case < 0:
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(size),
                        size,
                        "Must be non-negative."
                    );
                }
                case 0:
                {
                    array = Array.Empty<T>();
                    return new PooledArray<T>(array, 0, null);
                }
            }

            if (!Pool.Bucket(size).TryRent(out T[] rented))
            {
                rented = new T[size];
            }

            array = rented;
            return new PooledArray<T>(rented, size, OnRelease);
        }

        private static void Release(T[] resource)
        {
            Pool.Bucket(resource.Length).Return(resource);
        }
    }

    /// <summary>
    /// A readonly struct that wraps a pooled resource and automatically returns it to the pool when disposed.
    /// This type is designed to be used with 'using' statements to ensure resources are properly returned.
    /// </summary>
    /// <typeparam name="T">The type of the pooled resource.</typeparam>
    /// <remarks>
    /// This struct implements IDisposable to enable automatic resource return via 'using' statements.
    /// The resource is returned to its pool when Dispose is called, typically at the end of a 'using' block.
    /// </remarks>
    public readonly struct PooledResource<T>
        : IDisposable,
            global::System.IEquatable<PooledResource<T>>
    {
        /// <summary>
        /// Whether this resource is still outstanding, so a holder keeping a safety net can drop
        /// what the consumer has already returned rather than retaining it to the end.
        /// </summary>
        internal bool IsHeld => _lease.IsHeld;

        /// <summary>
        /// The pooled resource instance. Access this to use the resource.
        /// </summary>
        public readonly T resource;
        private readonly Action<T> _onDispose;
        private readonly DisposalLease _lease;

        /// <summary>
        /// Creates a new PooledResource wrapping the specified resource with a disposal action.
        /// </summary>
        /// <param name="resource">The resource to wrap.</param>
        /// <param name="onDispose">The return action, or null for an inert wrapper that reserves no disposal state.</param>
        public PooledResource(T resource, Action<T> onDispose)
        {
            this.resource = resource;
            _onDispose = onDispose;
            _lease = onDispose == null ? default : DisposalLeases.Acquire();
        }

        /// <summary>
        /// Returns the resource to its pool. This method is automatically called at the end of a
        /// 'using' block. It does not call <see cref="IDisposable.Dispose"/> on the resource
        /// itself; disposing an <c>IDisposable</c> resource that leaves the pool forever is the
        /// pool's <c>onDisposal</c> callback's job.
        /// </summary>
        /// <remarks>
        /// The resource is released at most once per <c>Get</c>, however many copies of this struct
        /// exist and whenever each is disposed. See <see cref="DisposalLease"/> for why a copy is
        /// the ordinary way a resource used to be returned twice.
        /// </remarks>
        public void Dispose()
        {
            if (!_lease.TryClaim())
            {
                return;
            }

            _onDispose?.Invoke(resource);
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(PooledResource<T> other)
        {
            return EqualityComparer<T>.Default.Equals(resource, other.resource)
                && EqualityComparer<Action<T>>.Default.Equals(_onDispose, other._onDispose)
                && EqualityComparer<DisposalLease>.Default.Equals(_lease, other._lease);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PooledResource<T> other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                resource,
                _onDispose,
                _lease
            );
        }
    }
}
