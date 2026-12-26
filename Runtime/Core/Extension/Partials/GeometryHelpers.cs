// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// ReSharper disable once CheckNamespace
namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using DataStructure.Adapters;
    using Helper;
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
    /// Thread Safety: Most methods require execution on the Unity main thread due to Unity API calls.
    /// Performance: Methods use object pooling where possible to minimize allocations.
    /// This class contains geometric algorithms adapted from various sources (see method-level comments).
    /// </remarks>
    public static partial class UnityExtensions
    {
        private const float ConvexHullRelationEpsilon = 1e-5f;
        private const double ConvexHullOrientationEpsilon = 1e-8d;

        private static readonly Comparison<Vector2> Vector2LexicographicalComparison = (lhs, rhs) =>
        {
            int cmp = lhs.x.CompareTo(rhs.x);
            return cmp != 0 ? cmp : lhs.y.CompareTo(rhs.y);
        };

        internal static List<Vector2> BuildConvexHullJarvisFallback(
            List<Vector2> points,
            List<Vector2> hull,
            bool includeColinearPoints
        )
        {
            hull ??= new List<Vector2>();
            hull.Clear();
            if (points == null || points.Count == 0)
            {
                return hull;
            }

            using PooledResource<List<Vector2>> uniquePointsResource = Buffers<Vector2>.List.Get(
                out List<Vector2> uniquePoints
            );
            using PooledResource<HashSet<Vector2>> seenResource = Buffers<Vector2>.HashSet.Get(
                out HashSet<Vector2> seen
            );
            int lowestIndex = 0;
            foreach (Vector2 point in points)
            {
                if (!seen.Add(point))
                {
                    continue;
                }

                uniquePoints.Add(point);
                Vector2 lowest = uniquePoints[lowestIndex];
                if (point.y < lowest.y || (point.y == lowest.y && point.x < lowest.x))
                {
                    lowestIndex = uniquePoints.Count - 1;
                }
            }

            int uniqueCount = uniquePoints.Count;
            using PooledArray<Vector2> positionsResource = SystemArrayPool<Vector2>.Get(
                uniqueCount,
                out Vector2[] positions
            );
            uniquePoints.CopyTo(positions);
            using PooledResource<List<int>> hullIndicesResource = Buffers<int>.List.Get(
                out List<int> hullIndices
            );
            Vector2ConvexHull.BuildJarvis(
                positions,
                uniqueCount,
                lowestIndex,
                includeColinearPoints,
                hullIndices
            );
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

        internal static List<FastVector3Int> BuildGridConvexHullJarvisFallback(
            List<FastVector3Int> points,
            Vector2[] worldPositions,
            List<FastVector3Int> hull,
            bool includeColinearPoints
        )
        {
            hull ??= new List<FastVector3Int>();
            hull.Clear();
            int pointCount = points?.Count ?? 0;
            if (pointCount == 0 || points == null)
            {
                return hull;
            }

            using PooledResource<List<Vector2>> positionsResource = Buffers<Vector2>.List.Get(
                out List<Vector2> positions
            );
            using PooledResource<Dictionary<Vector2, FastVector3Int>> mappingResource =
                DictionaryBuffer<Vector2, FastVector3Int>.Dictionary.Get(
                    out Dictionary<Vector2, FastVector3Int> mapping
                );
            for (int i = 0; i < pointCount; ++i)
            {
                Vector2 position = worldPositions[i];
                positions.Add(position);
                mapping.TryAdd(position, points[i]);
            }

            using PooledResource<List<Vector2>> worldHullResource = Buffers<Vector2>.List.Get(
                out List<Vector2> worldHull
            );
            BuildConvexHullJarvisFallback(positions, worldHull, includeColinearPoints);
            foreach (Vector2 position in worldHull)
            {
                if (mapping.TryGetValue(position, out FastVector3Int point))
                {
                    hull.Add(point);
                }
            }

            return hull;
        }

        private static bool AreVector2PointsEquivalent(Vector2 lhs, Vector2 rhs)
        {
            /* The difference of two infinities, or of NaN and NaN, is not a number. */
            return (lhs.x.Equals(rhs.x) || Mathf.Abs(lhs.x - rhs.x) <= ConvexHullRelationEpsilon)
                && (lhs.y.Equals(rhs.y) || Mathf.Abs(lhs.y - rhs.y) <= ConvexHullRelationEpsilon);
        }

        private static void DeduplicateSortedVector2(List<Vector2> points)
        {
            if (points == null || points.Count <= 1)
            {
                return;
            }

            int writeIndex = 1;
            int pointsCount = points.Count;
            for (int readIndex = 1; readIndex < pointsCount; ++readIndex)
            {
                Vector2 previous = points[writeIndex - 1];
                Vector2 current = points[readIndex];
                if (!AreVector2PointsEquivalent(previous, current))
                {
                    if (writeIndex != readIndex)
                    {
                        points[writeIndex] = current;
                    }
                    ++writeIndex;
                }
            }

            int finalPointCount = points.Count;
            if (writeIndex < finalPointCount)
            {
                points.RemoveRange(writeIndex, finalPointCount - writeIndex);
            }
        }

        private static void DeduplicateSortedVector3Int(List<Vector3Int> points)
        {
            if (points == null || points.Count <= 1)
            {
                return;
            }

            int writeIndex = 1;
            int pointsCount = points.Count;
            for (int readIndex = 1; readIndex < pointsCount; ++readIndex)
            {
                Vector3Int previous = points[writeIndex - 1];
                Vector3Int current = points[readIndex];
                if (previous != current)
                {
                    if (writeIndex != readIndex)
                    {
                        points[writeIndex] = current;
                    }
                    ++writeIndex;
                }
            }

            int finalPointCount = points.Count;
            if (writeIndex < finalPointCount)
            {
                points.RemoveRange(writeIndex, finalPointCount - writeIndex);
            }
        }

        private static void DeduplicateSortedFastVector3Int(List<FastVector3Int> points)
        {
            if (points == null || points.Count <= 1)
            {
                return;
            }

            int writeIndex = 1;
            int pointsCount = points.Count;
            for (int readIndex = 1; readIndex < pointsCount; ++readIndex)
            {
                FastVector3Int previous = points[writeIndex - 1];
                FastVector3Int current = points[readIndex];
                if (previous != current)
                {
                    if (writeIndex != readIndex)
                    {
                        points[writeIndex] = current;
                    }
                    ++writeIndex;
                }
            }

            int finalPointCount = points.Count;
            if (writeIndex < finalPointCount)
            {
                points.RemoveRange(writeIndex, finalPointCount - writeIndex);
            }
        }

        private static int FindLowestGridPointIndex(List<FastVector3Int> points, Grid grid)
        {
            if (points == null || points.Count == 0)
            {
                return -1;
            }

            if (grid == null)
            {
                throw new ArgumentNullException(nameof(grid));
            }

            int lowestIndex = -1;
            float lowestY = float.MaxValue;
            int pointsCount = points.Count;
            for (int i = 0; i < pointsCount; ++i)
            {
                Vector2 candidateWorld = grid.CellToWorld(points[i]);
                if (lowestIndex < 0 || candidateWorld.y < lowestY)
                {
                    lowestIndex = i;
                    lowestY = candidateWorld.y;
                }
            }

            return lowestIndex;
        }

        private static bool TryBuildGridConcaveHullAttempt(
            List<FastVector3Int> points,
            List<FastVector3Int> hull,
            Grid grid,
            bool[] availability,
            List<int> neighborIndices,
            float[] neighborDistances,
            Vector2[] worldPositions,
            int nearestNeighbors,
            int firstIndex,
            FastVector3Int firstPoint,
            int maxSteps
        )
        {
            int totalPoints = points.Count;
            int availableCount = ResetAvailabilityFlags(availability, totalPoints, firstIndex);

            int step = 2;
            float previousAngle = 0f;
            Vector2 currentWorld = worldPositions[firstIndex];
            bool includeFirstCandidate = false;

            while (0 < availableCount)
            {
                if (!includeFirstCandidate && step == 5)
                {
                    includeFirstCandidate = true;
                }

                FillNearestNeighborIndices(
                    availability,
                    neighborIndices,
                    neighborDistances,
                    worldPositions,
                    totalPoints,
                    nearestNeighbors,
                    currentWorld,
                    includeFirstCandidate,
                    firstIndex
                );

                if (neighborIndices.Count == 0)
                {
                    break;
                }

                SortByRightHandTurnIndices(
                    neighborIndices,
                    worldPositions,
                    currentWorld,
                    previousAngle
                );

                bool intersects = true;
                int neighborOffset = -1;
                while (intersects && neighborOffset < neighborIndices.Count - 1)
                {
                    ++neighborOffset;
                    int candidateIndex = neighborIndices[neighborOffset];
                    FastVector3Int candidate = points[candidateIndex];
                    int lastPoint = candidate == firstPoint ? 1 : 0;
                    int j = 2;
                    intersects = false;
                    Vector2 lhsTo = worldPositions[candidateIndex];
                    while (!intersects && j < hull.Count - lastPoint)
                    {
                        Vector2 lhsFrom = grid.CellToWorld(hull[step - 2]);
                        Vector2 rhsFrom = grid.CellToWorld(hull[step - 2 - j]);
                        Vector2 rhsTo = grid.CellToWorld(hull[step - 1 - j]);
                        intersects = Intersects(lhsFrom, lhsTo, rhsFrom, rhsTo);
                        ++j;
                    }
                }

                if (intersects)
                {
                    return RemainingPointsInside(points, availability, hull, grid);
                }

                int nextIndex = neighborIndices[neighborOffset];
                if (nextIndex == firstIndex)
                {
                    break;
                }

                FastVector3Int nextPoint = points[nextIndex];
                hull.Add(nextPoint);
                if (availability[nextIndex])
                {
                    availability[nextIndex] = false;
                    --availableCount;
                }

                currentWorld = worldPositions[nextIndex];
                previousAngle = CalculateAngle(
                    grid.CellToWorld(hull[step - 1]),
                    grid.CellToWorld(hull[step - 2])
                );
                ++step;
                if (maxSteps < step)
                {
                    break;
                }
            }

            return RemainingPointsInside(points, availability, hull, grid);
        }

        private static void FillNearestNeighborIndices(
            bool[] availability,
            List<int> neighborIndices,
            float[] neighborDistances,
            Vector2[] worldPositions,
            int totalPoints,
            int nearestNeighbors,
            Vector2 currentWorld,
            bool includeFirstCandidate,
            int firstIndex
        )
        {
            neighborIndices.Clear();
            if (nearestNeighbors <= 0 || worldPositions == null || totalPoints <= 0)
            {
                return;
            }

            int storedCount = 0;
            for (int i = 0; i < totalPoints; ++i)
            {
                if (!availability[i])
                {
                    continue;
                }

                Vector2 candidateWorld = worldPositions[i];
                float distance = (candidateWorld - currentWorld).sqrMagnitude;
                InsertNeighborCandidate(
                    neighborIndices,
                    neighborDistances,
                    i,
                    distance,
                    ref storedCount,
                    nearestNeighbors
                );
            }

            if (includeFirstCandidate)
            {
                Vector2 firstWorld = worldPositions[firstIndex];
                float firstDistance = (firstWorld - currentWorld).sqrMagnitude;
                InsertNeighborCandidate(
                    neighborIndices,
                    neighborDistances,
                    firstIndex,
                    firstDistance,
                    ref storedCount,
                    nearestNeighbors
                );
            }
        }

        private static void SortByRightHandTurnIndices(
            List<int> neighborIndices,
            Vector2[] worldPositions,
            Vector2 currentWorld,
            float previousAngle
        )
        {
            int count = neighborIndices.Count;
            if (count <= 1)
            {
                return;
            }

            using PooledArray<float> angleBufferResource = SystemArrayPool<float>.Get(
                count,
                out float[] angles
            );
            for (int i = 0; i < count; ++i)
            {
                Vector2 candidatePoint = worldPositions[neighborIndices[i]];
                float candidateAngle = CalculateAngle(currentWorld, candidatePoint);
                angles[i] = -AngleDifference(previousAngle, candidateAngle);
            }

            SelectionSort(neighborIndices, angles, count);
        }

        private static bool RemainingPointsInside(
            List<FastVector3Int> points,
            bool[] availability,
            List<FastVector3Int> hull,
            Grid grid
        )
        {
            for (int i = 0; i < points.Count; ++i)
            {
                if (!availability[i])
                {
                    continue;
                }

                if (!IsPositionInside(hull, points[i], grid))
                {
                    return false;
                }
            }

            return true;
        }

        private static int FindLowestPointIndex(List<Vector2> points)
        {
            if (points == null || points.Count == 0)
            {
                return -1;
            }

            int lowestIndex = -1;
            float lowestY = float.MaxValue;
            Vector2 lowestPoint = default;
            int pointsCount = points.Count;
            for (int i = 0; i < pointsCount; ++i)
            {
                Vector2 candidate = points[i];
                if (
                    lowestIndex < 0
                    || candidate.y < lowestY
                    || (Mathf.Approximately(candidate.y, lowestY) && candidate.x < lowestPoint.x)
                )
                {
                    lowestIndex = i;
                    lowestY = candidate.y;
                    lowestPoint = candidate;
                }
            }

            return lowestIndex;
        }

        private static bool TryBuildConcaveHull2Attempt(
            List<Vector2> points,
            List<Vector2> hull,
            bool[] availability,
            List<int> neighborIndices,
            float[] neighborDistances,
            int nearestNeighbors,
            int firstIndex,
            Vector2 firstPoint,
            int maxSteps
        )
        {
            int totalPoints = points.Count;
            int availableCount = ResetAvailabilityFlags(availability, totalPoints, firstIndex);

            int step = 2;
            float previousAngle = 0f;
            Vector2 currentPoint = firstPoint;
            bool includeFirstCandidate = false;

            while (0 < availableCount)
            {
                if (!includeFirstCandidate && step == 5)
                {
                    includeFirstCandidate = true;
                }

                FillNearestNeighborIndices(
                    points,
                    availability,
                    neighborIndices,
                    neighborDistances,
                    nearestNeighbors,
                    currentPoint,
                    includeFirstCandidate,
                    firstIndex
                );

                if (neighborIndices.Count == 0)
                {
                    break;
                }

                SortByRightHandTurnIndices(neighborIndices, points, currentPoint, previousAngle);

                bool intersects = true;
                int neighborOffset = -1;
                while (intersects && neighborOffset < neighborIndices.Count - 1)
                {
                    ++neighborOffset;
                    Vector2 candidate = points[neighborIndices[neighborOffset]];
                    int lastPoint = candidate == firstPoint ? 1 : 0;
                    int j = 2;
                    intersects = false;
                    Vector2 lhsTo = candidate;
                    while (!intersects && j < hull.Count - lastPoint)
                    {
                        Vector2 lhsFrom = hull[step - 2];
                        Vector2 rhsFrom = hull[step - 2 - j];
                        Vector2 rhsTo = hull[step - 1 - j];
                        intersects = Intersects(lhsFrom, lhsTo, rhsFrom, rhsTo);
                        ++j;
                    }
                }

                if (intersects)
                {
                    return RemainingPointsInside(points, availability, hull);
                }

                int nextIndex = neighborIndices[neighborOffset];
                if (nextIndex == firstIndex)
                {
                    break;
                }

                Vector2 nextPoint = points[nextIndex];
                hull.Add(nextPoint);
                if (availability[nextIndex])
                {
                    availability[nextIndex] = false;
                    --availableCount;
                }

                currentPoint = nextPoint;
                previousAngle = CalculateAngle(hull[step - 1], hull[step - 2]);
                ++step;
                if (maxSteps < step)
                {
                    break;
                }
            }

            return RemainingPointsInside(points, availability, hull);
        }

        private static void FillNearestNeighborIndices(
            List<Vector2> points,
            bool[] availability,
            List<int> neighborIndices,
            float[] neighborDistances,
            int nearestNeighbors,
            Vector2 currentPoint,
            bool includeFirstCandidate,
            int firstIndex
        )
        {
            neighborIndices.Clear();
            if (nearestNeighbors <= 0 || points.Count == 0)
            {
                return;
            }

            int storedCount = 0;
            int totalPoints = points.Count;
            for (int i = 0; i < totalPoints; ++i)
            {
                if (!availability[i])
                {
                    continue;
                }

                Vector2 candidate = points[i];
                float distance = (candidate - currentPoint).sqrMagnitude;
                InsertNeighborCandidate(
                    neighborIndices,
                    neighborDistances,
                    i,
                    distance,
                    ref storedCount,
                    nearestNeighbors
                );
            }

            if (includeFirstCandidate)
            {
                Vector2 firstPoint = points[firstIndex];
                float firstDistance = (firstPoint - currentPoint).sqrMagnitude;
                InsertNeighborCandidate(
                    neighborIndices,
                    neighborDistances,
                    firstIndex,
                    firstDistance,
                    ref storedCount,
                    nearestNeighbors
                );
            }
        }

        private static void SortByRightHandTurnIndices(
            List<int> neighborIndices,
            List<Vector2> points,
            Vector2 currentPoint,
            float previousAngle
        )
        {
            int count = neighborIndices.Count;
            if (count <= 1)
            {
                return;
            }

            using PooledArray<float> angleBufferResource = SystemArrayPool<float>.Get(
                count,
                out float[] angles
            );
            for (int i = 0; i < count; ++i)
            {
                Vector2 candidatePoint = points[neighborIndices[i]];
                float candidateAngle = CalculateAngle(currentPoint, candidatePoint);
                angles[i] = -AngleDifference(previousAngle, candidateAngle);
            }

            SelectionSort(neighborIndices, angles, count);
        }

        private static bool RemainingPointsInside(
            List<Vector2> points,
            bool[] availability,
            List<Vector2> hull
        )
        {
            for (int i = 0; i < points.Count; ++i)
            {
                if (!availability[i])
                {
                    continue;
                }

                if (!IsPositionInside(hull, points[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static int ResetAvailabilityFlags(
            bool[] availability,
            int totalPoints,
            int skipIndex
        )
        {
            if (availability == null)
            {
                return 0;
            }

            int availableCount = 0;
            for (int i = 0; i < totalPoints; ++i)
            {
                bool available = i != skipIndex;
                availability[i] = available;
                if (available)
                {
                    ++availableCount;
                }
            }

            return availableCount;
        }

        private static void InsertNeighborCandidate(
            List<int> neighborIndices,
            float[] neighborDistances,
            int candidateIndex,
            float candidateDistance,
            ref int storedCount,
            int maximumCount
        )
        {
            if (maximumCount <= 0)
            {
                return;
            }

            if (neighborIndices == null || neighborDistances == null)
            {
                return;
            }

            if (neighborDistances.Length < maximumCount)
            {
                throw new ArgumentException(
                    "Neighbor distance buffer must be at least as large as maximumCount.",
                    nameof(neighborDistances)
                );
            }

            if (storedCount < maximumCount)
            {
                neighborIndices.Add(candidateIndex);
                neighborDistances[storedCount] = candidateDistance;
                int insertPosition = storedCount;
                while (
                    0 < insertPosition && candidateDistance < neighborDistances[insertPosition - 1]
                )
                {
                    neighborDistances[insertPosition] = neighborDistances[insertPosition - 1];
                    neighborIndices[insertPosition] = neighborIndices[insertPosition - 1];
                    --insertPosition;
                }

                neighborDistances[insertPosition] = candidateDistance;
                neighborIndices[insertPosition] = candidateIndex;
                ++storedCount;
                return;
            }

            if (neighborDistances[storedCount - 1] <= candidateDistance)
            {
                return;
            }

            int replacePosition = storedCount - 1;
            while (
                0 < replacePosition && candidateDistance < neighborDistances[replacePosition - 1]
            )
            {
                neighborDistances[replacePosition] = neighborDistances[replacePosition - 1];
                neighborIndices[replacePosition] = neighborIndices[replacePosition - 1];
                --replacePosition;
            }

            neighborDistances[replacePosition] = candidateDistance;
            neighborIndices[replacePosition] = candidateIndex;
        }

        private static void PopulateVectorBuffers(
            IEnumerable<FastVector3Int> source,
            List<Vector2> vectorPoints,
            Dictionary<Vector2, FastVector3Int> mapping,
            out int fallbackZ
        )
        {
            if (vectorPoints == null)
            {
                throw new ArgumentNullException(nameof(vectorPoints));
            }

            if (mapping == null)
            {
                throw new ArgumentNullException(nameof(mapping));
            }

            vectorPoints.Clear();
            mapping.Clear();
            int firstZ = 0;
            bool fallbackAssigned = false;

            if (source is ICollection<FastVector3Int> collection)
            {
                int collectionCount = collection.Count;
                if (vectorPoints.Capacity < collectionCount)
                {
                    vectorPoints.Capacity = collectionCount;
                }
            }

            foreach (FastVector3Int point in source.AsValueEnumerableRequired())
            {
                Vector2 vectorPoint = new(point.x, point.y);
                vectorPoints.Add(vectorPoint);
                mapping.TryAdd(vectorPoint, point);

                if (fallbackAssigned)
                {
                    continue;
                }

                firstZ = point.z;
                fallbackAssigned = true;
            }

            fallbackZ = firstZ;
        }

        private static List<FastVector3Int> ConvertVector2HullToFastVector3(
            IList<Vector2> vectorHull,
            Dictionary<Vector2, FastVector3Int> mapping,
            int fallbackZ
        )
        {
            if (vectorHull == null)
            {
                return new List<FastVector3Int>();
            }

            List<FastVector3Int> converted = new(vectorHull.Count);
            for (int i = 0; i < vectorHull.Count; ++i)
            {
                Vector2 vertex = vectorHull[i];
                if (!mapping.TryGetValue(vertex, out FastVector3Int point))
                {
                    Vector2 rounded = new(Mathf.Round(vertex.x), Mathf.Round(vertex.y));
                    if (!mapping.TryGetValue(rounded, out point))
                    {
                        point = new FastVector3Int(
                            Mathf.RoundToInt(vertex.x),
                            Mathf.RoundToInt(vertex.y),
                            fallbackZ
                        );
                    }
                }

                converted.Add(point);
            }

            return converted;
        }

        public enum ConvexHullAlgorithm
        {
            [Obsolete("Do not use default value; specify an algorithm explicitly.")]
            Unknown = 0,
            MonotoneChain = 1,
            Jarvis = 2,
        }
    }
}
