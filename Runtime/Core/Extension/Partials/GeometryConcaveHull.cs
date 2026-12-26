// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// ReSharper disable once CheckNamespace
namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using DataStructure.Adapters;
    using UnityEngine;
    using Utils;
    using WallstopStudios.UnityHelpers.Core.Math;
#if UNITY_EDITOR
#endif

    /// <summary>
    /// Provides extension methods for Unity types including GameObject, Transform, Bounds, Rect,
    /// Vector types, UI components, and advanced geometric algorithms such as convex/concave hull generation.
    /// </summary>
    /// <remarks>
    /// <para><b>Thread Safety:</b> Most methods require execution on the Unity main thread due to Unity API calls.</para>
    /// <para><b>Performance:</b> Methods use object pooling where possible to minimize allocations.</para>
    /// <para>This class contains geometric algorithms adapted from various sources (see method-level comments).</para>
    ///
    /// <para><b>Concave Hull Architecture</b></para>
    /// <para>
    /// The concave hull system is organized as a partial class across multiple files, each handling a specific aspect:
    /// </para>
    /// <list type="table">
    ///   <listheader>
    ///     <term>File</term>
    ///     <description>Responsibility</description>
    ///   </listheader>
    ///   <item>
    ///     <term><c>GeometryConcaveHull.cs</c></term>
    ///     <description>Core types: <see cref="ConcaveHullStrategy"/> enum, <see cref="ConcaveHullOptions"/> struct.
    ///       This is the architecture documentation entry point.</description>
    ///   </item>
    ///   <item>
    ///     <term><c>GridConcaveHull.cs</c></term>
    ///     <description>Main entry point for <c>Vector2</c> inputs. Strategy dispatcher that routes to the
    ///       appropriate algorithm based on <see cref="ConcaveHullOptions.Strategy"/>. Also contains the
    ///       post-processing repair logic that fixes axis-aligned hull artifacts.</description>
    ///   </item>
    ///   <item>
    ///     <term><c>GeometryConcaveHullGrid.cs</c></term>
    ///     <description>Grid-aware entry points for <c>FastVector3Int</c> inputs with Unity <c>Grid</c> context.
    ///       Converts grid positions to world coordinates for hull computation.</description>
    ///   </item>
    ///   <item>
    ///     <term><c>GridConcaveHullKnn.cs</c></term>
    ///     <description>K-Nearest Neighbors (KNN) algorithm implementation (<see cref="ConcaveHullStrategy.Knn"/>).
    ///       Iteratively builds the hull by selecting the next point from k nearest neighbors that produces
    ///       the maximum right turn without intersecting existing edges. Good for general point clouds.</description>
    ///   </item>
    ///   <item>
    ///     <term><c>GridConcaveHullEdgeSplit.cs</c></term>
    ///     <description>Edge-splitting algorithm implementation (<see cref="ConcaveHullStrategy.EdgeSplit"/>).
    ///       Starts with convex hull, then recursively splits the longest edges by inserting interior points.
    ///       Better for grid-aligned data with uniform density. Contains <c>HullEdge</c> struct and comparer.</description>
    ///   </item>
    ///   <item>
    ///     <term><c>GridConcaveHullDiagnostics.cs</c></term>
    ///     <description>Diagnostics and repair utilities. Contains <c>ConcaveHullRepairStats</c> for tracking
    ///       repair operations (enabled via <c>ENABLE_CONCAVE_HULL_STATS</c>), axis-corner repair methods,
    ///       and shared geometry helpers (intersection tests, angle calculations).</description>
    ///   </item>
    ///   <item>
    ///     <term><c>GridConcaveHullLineDivision.cs</c></term>
    ///     <description>Legacy line-division algorithm (retired/obsolete). Throws <c>NotSupportedException</c>;
    ///       kept only for API compatibility guidance.</description>
    ///   </item>
    /// </list>
    ///
    /// <para><b>Algorithm Selection Guidelines</b></para>
    /// <list type="bullet">
    ///   <item><b>KNN (default):</b> Best for irregular point distributions. More robust but slower for large datasets.</item>
    ///   <item><b>EdgeSplit:</b> Best for grid-aligned/lattice data. Faster but may produce artifacts on irregular data.</item>
    /// </list>
    ///
    /// <para><b>Post-Processing</b></para>
    /// <para>
    /// Both algorithms apply optional axis-corner repair to fix common artifacts in grid-aligned data.
    /// The repair pass inserts missing axis-aligned corners and removes redundant colinear points.
    /// </para>
    /// </remarks>
    public static partial class UnityExtensions
    {
        public static List<FastVector3Int> BuildConcaveHull(
            this IReadOnlyCollection<FastVector3Int> positions,
            ConcaveHullOptions? options = null
        )
        {
            if (positions == null)
            {
                throw new ArgumentNullException(nameof(positions));
            }

            ConcaveHullOptions appliedOptions = options ?? ConcaveHullOptions.Default;
            using PooledResource<List<FastVector3Int>> sourcePointsLease =
                Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> sourcePoints);
            sourcePoints.AddRange(positions);
            if (
                TryTraceFilledArea(
                    sourcePoints,
                    appliedOptions,
                    out List<FastVector3Int> tracedHull
                )
            )
            {
#if ENABLE_CONCAVE_HULL_STATS
                int tracedCount = tracedHull.Count;
                ConcaveHullRepairStats tracedStats = new(tracedCount, sourcePoints.Count);
                tracedStats.MarkFinalHullCount(tracedCount);
                TrackHullRepairStats(tracedHull, tracedStats);
#endif
                return tracedHull;
            }

            using PooledResource<List<Vector2>> vectorPointsResource = Buffers<Vector2>.List.Get(
                out List<Vector2> vectorPoints
            );
            using PooledResource<Dictionary<Vector2, FastVector3Int>> mappingResource =
                DictionaryBuffer<Vector2, FastVector3Int>.Dictionary.Get(
                    out Dictionary<Vector2, FastVector3Int> mapping
                );

            PopulateVectorBuffers(positions, vectorPoints, mapping, out int fallbackZ);
            List<Vector2> vectorHull = BuildConcaveHullRaw(vectorPoints, appliedOptions);
            List<FastVector3Int> fastHull = ConvertVector2HullToFastVector3(
                vectorHull,
                mapping,
                fallbackZ
            );
#if ENABLE_CONCAVE_HULL_STATS
            ConcaveHullRepairStats repairStats = new(fastHull.Count, sourcePoints.Count);
            MaybeRepairConcaveCorners(
                fastHull,
                sourcePoints,
                appliedOptions.Strategy,
                appliedOptions.AngleThreshold,
                repairStats
            );
            TrackHullRepairStats(fastHull, repairStats);
#else
            MaybeRepairConcaveCorners(
                fastHull,
                sourcePoints,
                appliedOptions.Strategy,
                appliedOptions.AngleThreshold
            );
#endif
            return fastHull;
        }

        public static List<FastVector3Int> BuildConcaveHullKnn(
            this IReadOnlyCollection<FastVector3Int> positions,
            int nearestNeighbors = 3
        )
        {
            ConcaveHullOptions options = ConcaveHullOptions
                .Default.WithStrategy(ConcaveHullStrategy.Knn)
                .WithNearestNeighbors(Math.Max(3, nearestNeighbors));
            return positions.BuildConcaveHull(options);
        }

        public static List<FastVector3Int> BuildConcaveHullEdgeSplit(
            this IReadOnlyCollection<FastVector3Int> positions,
            int bucketSize = 40,
            float angleThreshold = 90f
        )
        {
            int clampedBucketSize = Math.Max(1, bucketSize);
            float effectiveAngleThreshold = clampedBucketSize <= 1 ? 0f : angleThreshold;
            ConcaveHullOptions options = ConcaveHullOptions
                .Default.WithStrategy(ConcaveHullStrategy.EdgeSplit)
                .WithBucketSize(clampedBucketSize)
                .WithAngleThreshold(effectiveAngleThreshold);
            return positions.BuildConcaveHull(options);
        }

        /// <summary>
        /// Builds a convex hull from a set of Vector2 points using the Monotone Chain algorithm.
        /// </summary>
        /// <param name="pointsSet">The collection of points.</param>
        /// <param name="includeColinearPoints">When true, includes colinear points along edges.</param>
        public static List<Vector2> BuildConvexHull(
            this IEnumerable<Vector2> pointsSet,
            bool includeColinearPoints = true
        )
        {
            return BuildConvexHullMonotoneChain(pointsSet, includeColinearPoints);
        }

        /// <summary>
        /// Builds a convex hull from Vector2 with an explicit algorithm selection.
        /// </summary>
        public static List<Vector2> BuildConvexHull(
            this IEnumerable<Vector2> pointsSet,
            bool includeColinearPoints,
            ConvexHullAlgorithm algorithm
        )
        {
            switch (algorithm)
            {
                case ConvexHullAlgorithm.MonotoneChain:
                    return BuildConvexHullMonotoneChain(pointsSet, includeColinearPoints);
                case ConvexHullAlgorithm.Jarvis:
                    return BuildConvexHullJarvis(pointsSet, includeColinearPoints);
                default:
                    throw new InvalidEnumArgumentException(
                        nameof(algorithm),
                        (int)algorithm,
                        typeof(ConvexHullAlgorithm)
                    );
            }
        }

        private static List<Vector2> BuildConvexHullJarvis(
            IEnumerable<Vector2> pointsSet,
            bool includeColinearPoints
        )
        {
            using PooledResource<List<Vector2>> pointsResource = Buffers<Vector2>.List.Get(
                out List<Vector2> points
            );
            points.AddRange(pointsSet);
            points.Sort(Vector2LexicographicalComparison);
            DeduplicateSortedVector2(points);
            int pointCount = points.Count;
            using PooledArray<Vector2> positionsResource = SystemArrayPool<Vector2>.Get(
                pointCount,
                out Vector2[] positions
            );
            points.CopyTo(positions);
            using PooledResource<List<int>> hullIndicesResource = Buffers<int>.List.Get(
                out List<int> hullIndices
            );
            Vector2ConvexHull.BuildJarvis(
                positions,
                pointCount,
                start: 0,
                includeColinearPoints,
                hullIndices
            );
            return SelectHull(positions, hullIndices, includeColinearPoints);
        }

        private static List<Vector2> SelectHull(
            Vector2[] positions,
            List<int> hullIndices,
            bool includeColinearPoints
        )
        {
            List<Vector2> hull = new(hullIndices.Count);
            foreach (int index in hullIndices)
            {
                hull.Add(positions[index]);
            }

            if (!includeColinearPoints)
            {
                Vector2ConvexHull.RemoveStraightCorners(hull);
            }

            return hull;
        }

        private static void TrimTailColinear(List<FastVector3Int> hull)
        {
            if (hull == null)
            {
                return;
            }

            while (3 <= hull.Count)
            {
                int count = hull.Count;
                FastVector3Int a = hull[count - 3];
                FastVector3Int b = hull[count - 2];
                FastVector3Int c = hull[count - 1];
                if (Cross(a, b, c) == 0)
                {
                    hull.RemoveAt(count - 2);
                    continue;
                }
                break;
            }
        }

        private static List<Vector2> BuildConvexHullMonotoneChain(
            IEnumerable<Vector2> pointsSet,
            bool includeColinearPoints
        )
        {
            using PooledResource<List<Vector2>> pointsResource = Buffers<Vector2>.List.Get(
                out List<Vector2> points
            );
            points.AddRange(pointsSet);
            points.Sort(Vector2LexicographicalComparison);
            DeduplicateSortedVector2(points);
            int pointCount = points.Count;
            using PooledArray<Vector2> positionsResource = SystemArrayPool<Vector2>.Get(
                pointCount,
                out Vector2[] positions
            );
            points.CopyTo(positions);
            using PooledResource<List<int>> hullIndicesResource = Buffers<int>.List.Get(
                out List<int> hullIndices
            );
            Vector2ConvexHull.BuildMonotoneChain(
                positions,
                pointCount,
                includeColinearPoints,
                hullIndices
            );
            return SelectHull(positions, hullIndices, includeColinearPoints);
        }

        public enum ConcaveHullStrategy
        {
            [Obsolete("Do not use default value; specify a strategy explicitly.")]
            Unknown = 0,
            Knn = 1,
            EdgeSplit = 2,
        }

        public readonly struct ConcaveHullOptions : global::System.IEquatable<ConcaveHullOptions>
        {
            private const int DefaultNearestNeighbors = 3;
            private const int DefaultBucketSize = 40;
            private const float DefaultAngleThreshold = 90f;

            public static ConcaveHullOptions Default => DefaultOptions;

            private static readonly ConcaveHullOptions DefaultOptions = new(
                ConcaveHullStrategy.Knn,
                DefaultNearestNeighbors,
                DefaultBucketSize,
                DefaultAngleThreshold,
                initialized: true
            );

            public ConcaveHullStrategy Strategy =>
                _initialized ? _strategy : ConcaveHullStrategy.Knn;

            public int NearestNeighbors =>
                _initialized ? _nearestNeighbors : DefaultNearestNeighbors;

            public int BucketSize => _initialized ? _bucketSize : DefaultBucketSize;

            public float AngleThreshold => _initialized ? _angleThreshold : DefaultAngleThreshold;

            private readonly ConcaveHullStrategy _strategy;
            private readonly int _nearestNeighbors;
            private readonly int _bucketSize;
            private readonly float _angleThreshold;
            private readonly bool _initialized;

            public ConcaveHullOptions(
                ConcaveHullStrategy strategy,
                int nearestNeighbors = DefaultNearestNeighbors,
                int bucketSize = DefaultBucketSize,
                float angleThreshold = DefaultAngleThreshold
            )
                : this(strategy, nearestNeighbors, bucketSize, angleThreshold, initialized: true)
            { }

            private ConcaveHullOptions(
                ConcaveHullStrategy strategy,
                int nearestNeighbors,
                int bucketSize,
                float angleThreshold,
                bool initialized
            )
            {
                _strategy = strategy;
                _nearestNeighbors = Math.Max(DefaultNearestNeighbors, nearestNeighbors);
                _bucketSize = Math.Max(1, bucketSize);
                _angleThreshold = angleThreshold;
                _initialized = initialized;
            }

            public static Builder CreateBuilder()
            {
                return new Builder(Default);
            }

            public static ConcaveHullOptions ForKnn(
                int nearestNeighbors = DefaultNearestNeighbors,
                float angleThreshold = DefaultAngleThreshold
            )
            {
                return Default
                    .WithStrategy(ConcaveHullStrategy.Knn)
                    .WithNearestNeighbors(nearestNeighbors)
                    .WithAngleThreshold(angleThreshold);
            }

            public static ConcaveHullOptions ForEdgeSplit(
                int bucketSize = DefaultBucketSize,
                float angleThreshold = DefaultAngleThreshold
            )
            {
                return Default
                    .WithStrategy(ConcaveHullStrategy.EdgeSplit)
                    .WithBucketSize(bucketSize)
                    .WithAngleThreshold(angleThreshold);
            }

            public ConcaveHullOptions WithStrategy(ConcaveHullStrategy strategy)
            {
                return new ConcaveHullOptions(
                    strategy,
                    NearestNeighbors,
                    BucketSize,
                    AngleThreshold
                );
            }

            public ConcaveHullOptions WithNearestNeighbors(int nearestNeighbors)
            {
                return new ConcaveHullOptions(
                    Strategy,
                    nearestNeighbors,
                    BucketSize,
                    AngleThreshold
                );
            }

            public ConcaveHullOptions WithBucketSize(int bucketSize)
            {
                return new ConcaveHullOptions(
                    Strategy,
                    NearestNeighbors,
                    bucketSize,
                    AngleThreshold
                );
            }

            public ConcaveHullOptions WithAngleThreshold(float angleThreshold)
            {
                return new ConcaveHullOptions(
                    Strategy,
                    NearestNeighbors,
                    BucketSize,
                    angleThreshold
                );
            }

            /// <summary>Compares the stored fields with another value.</summary>
            public bool Equals(ConcaveHullOptions other)
            {
                return EqualityComparer<ConcaveHullStrategy>.Default.Equals(
                        _strategy,
                        other._strategy
                    )
                    && _nearestNeighbors.Equals(other._nearestNeighbors)
                    && _bucketSize.Equals(other._bucketSize)
                    && _angleThreshold.Equals(other._angleThreshold)
                    && _initialized.Equals(other._initialized);
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is ConcaveHullOptions other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    _strategy,
                    _nearestNeighbors,
                    _bucketSize,
                    _angleThreshold,
                    _initialized
                );
            }

            public struct Builder : global::System.IEquatable<Builder>
            {
                private ConcaveHullStrategy _strategy;
                private int _nearestNeighbors;
                private int _bucketSize;
                private float _angleThreshold;

                internal Builder(ConcaveHullOptions seed)
                {
                    _strategy = seed.Strategy;
                    _nearestNeighbors = seed.NearestNeighbors;
                    _bucketSize = seed.BucketSize;
                    _angleThreshold = seed.AngleThreshold;
                }

                public Builder WithStrategy(ConcaveHullStrategy strategy)
                {
                    _strategy = strategy;
                    return this;
                }

                public Builder WithNearestNeighbors(int nearestNeighbors)
                {
                    _nearestNeighbors = nearestNeighbors;
                    return this;
                }

                public Builder WithBucketSize(int bucketSize)
                {
                    _bucketSize = bucketSize;
                    return this;
                }

                public Builder WithAngleThreshold(float angleThreshold)
                {
                    _angleThreshold = angleThreshold;
                    return this;
                }

                public ConcaveHullOptions Build()
                {
                    return new ConcaveHullOptions(
                        _strategy,
                        _nearestNeighbors,
                        _bucketSize,
                        _angleThreshold
                    );
                }

                /// <summary>Compares the stored fields with another value.</summary>
                public bool Equals(Builder other)
                {
                    return EqualityComparer<ConcaveHullStrategy>.Default.Equals(
                            _strategy,
                            other._strategy
                        )
                        && _nearestNeighbors.Equals(other._nearestNeighbors)
                        && _bucketSize.Equals(other._bucketSize)
                        && _angleThreshold.Equals(other._angleThreshold);
                }

                /// <inheritdoc />
                public override bool Equals(object obj)
                {
                    return obj is Builder other && Equals(other);
                }

                /// <inheritdoc />
                public override int GetHashCode()
                {
                    return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                        _strategy,
                        _nearestNeighbors,
                        _bucketSize,
                        _angleThreshold
                    );
                }
            }
        }
    }
}
