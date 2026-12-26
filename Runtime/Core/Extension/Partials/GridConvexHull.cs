// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// ReSharper disable once CheckNamespace
namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using DataStructure.Adapters;
    using Helper;
    using UnityEngine;
    using Utils;

    public static partial class UnityExtensions
    {
        public static List<Vector3Int> BuildConvexHull(
            this IEnumerable<Vector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints = true
        )
        {
            return BuildConvexHullMonotoneChain(pointsSet, grid, includeColinearPoints);
        }

        /// <summary>
        /// Builds a convex hull from a set of FastVector3Int grid positions using the Gift Wrapping (Jarvis March) algorithm.
        /// </summary>
        /// <param name="pointsSet">The collection of FastVector3Int grid positions to build the hull from.</param>
        /// <param name="grid">The Grid used to convert cell positions to world coordinates.</param>
        /// <param name="includeColinearPoints">
        /// If true, includes points that lie on the hull edges. If false, only includes corner points. Default is false.
        /// </param>
        /// <returns>
        /// A list of FastVector3Int positions forming the convex hull in counterclockwise order.
        /// </returns>
        /// <remarks>
        /// Thread Safety: Must be called from Unity main thread (uses Grid).
        /// Null Handling: Throws if pointsSet or grid is null.
        /// Performance: O(nh) where n is input size and h is hull size. Uses pooled buffers.
        /// Allocations: Allocates return list and uses pooled temporary buffers.
        /// Unity Behavior: Uses grid.CellToWorld for spatial calculations.
        /// Edge Cases: Collections with 3 or fewer points return all points.
        /// Algorithm: Gift Wrapping (Jarvis March). See https://www.habrador.com/tutorials/math/8-convex-hull/
        /// </remarks>
        public static List<FastVector3Int> BuildConvexHull(
            this IEnumerable<FastVector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints = false
        )
        {
            return BuildConvexHullMonotoneChain(pointsSet, grid, includeColinearPoints);
        }

        public static List<FastVector3Int> BuildConvexHull(
            this IEnumerable<FastVector3Int> pointsSet,
            bool includeColinearPoints = false
        )
        {
            if (pointsSet == null)
            {
                throw new ArgumentNullException(nameof(pointsSet));
            }

            using PooledResource<List<FastVector3Int>> uniquePointsResource =
                Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> uniquePoints);
            CollectUniqueCells(pointsSet, uniquePoints);
            return BuildConvexHullMonotoneChain(uniquePoints, null, includeColinearPoints);
        }

        // Disambiguation overload to ensure List<FastVector3Int> resolves here (not via implicit Vector3Int)
        public static List<FastVector3Int> BuildConvexHull(
            this List<FastVector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints = false
        )
        {
            return BuildConvexHullMonotoneChain(pointsSet, grid, includeColinearPoints);
        }

        public static List<FastVector3Int> BuildConvexHull(
            this IEnumerable<FastVector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints,
            ConvexHullAlgorithm algorithm
        )
        {
            switch (algorithm)
            {
                case ConvexHullAlgorithm.MonotoneChain:
                    return BuildConvexHullMonotoneChain(pointsSet, grid, includeColinearPoints);
                case ConvexHullAlgorithm.Jarvis:
                    return BuildConvexHullJarvis(pointsSet, grid, includeColinearPoints);
                default:
                    throw new InvalidEnumArgumentException(
                        nameof(algorithm),
                        (int)algorithm,
                        typeof(ConvexHullAlgorithm)
                    );
            }
        }

        public static List<FastVector3Int> BuildConvexHull(
            this IEnumerable<FastVector3Int> pointsSet,
            bool includeColinearPoints,
            ConvexHullAlgorithm algorithm
        )
        {
            switch (algorithm)
            {
                case ConvexHullAlgorithm.MonotoneChain:
                    return pointsSet.BuildConvexHull(includeColinearPoints);
                case ConvexHullAlgorithm.Jarvis:
                    return BuildFastVectorJarvisHull(pointsSet, includeColinearPoints);
                default:
                    throw new InvalidEnumArgumentException(
                        nameof(algorithm),
                        (int)algorithm,
                        typeof(ConvexHullAlgorithm)
                    );
            }
        }

        public static List<Vector3Int> BuildConvexHull(
            this IEnumerable<Vector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints,
            ConvexHullAlgorithm algorithm
        )
        {
            switch (algorithm)
            {
                case ConvexHullAlgorithm.MonotoneChain:
                    return BuildConvexHullMonotoneChain(pointsSet, grid, includeColinearPoints);
                case ConvexHullAlgorithm.Jarvis:
                {
                    using PooledResource<List<FastVector3Int>> fastLease =
                        Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> fast);
                    foreach (Vector3Int point in pointsSet.AsValueEnumerableRequired())
                    {
                        fast.Add(new FastVector3Int(point.x, point.y, point.z));
                    }

                    List<FastVector3Int> hullFast = BuildConvexHullJarvis(
                        fast,
                        grid,
                        includeColinearPoints
                    );
                    return hullFast.ConvertAll(p => (Vector3Int)p);
                }
                default:
                    throw new InvalidEnumArgumentException(
                        nameof(algorithm),
                        (int)algorithm,
                        typeof(ConvexHullAlgorithm)
                    );
            }
        }

        private static List<Vector3Int> BuildConvexHullMonotoneChain(
            IEnumerable<Vector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints,
            List<Vector3Int> resultBuffer = null
        )
        {
            using PooledResource<List<Vector3Int>> pointsResource = Buffers<Vector3Int>.List.Get(
                out List<Vector3Int> points
            );
            points.AddRange(pointsSet);

            points.Sort(
                (lhs, rhs) =>
                {
                    int cmp = lhs.x.CompareTo(rhs.x);
                    return cmp != 0 ? cmp : lhs.y.CompareTo(rhs.y);
                }
            );
            DeduplicateSortedVector3Int(points);
            if (points.Count <= 1)
            {
                return CopyHullResult(resultBuffer, points);
            }

            if (2 <= points.Count)
            {
                Vector3Int first = points[0];
                Vector3Int last = points[^1];
                bool allColinear = true;
                int pointsCount = points.Count;
                for (int i = 1; i < pointsCount - 1; ++i)
                {
                    long cross = Cross(first, last, points[i]);
                    if (cross != 0)
                    {
                        allColinear = false;
                        break;
                    }
                }
                if (allColinear)
                {
                    if (includeColinearPoints)
                    {
                        return CopyHullResult(resultBuffer, points);
                    }
                    else
                    {
                        return CopyHullPair(resultBuffer, points[0], points[^1]);
                    }
                }
            }

            using PooledResource<List<Vector3Int>> lowerRes = Buffers<Vector3Int>.List.Get(
                out List<Vector3Int> lower
            );
            using PooledResource<List<Vector3Int>> upperRes = Buffers<Vector3Int>.List.Get(
                out List<Vector3Int> upper
            );

            foreach (Vector3Int p in points)
            {
                while (2 <= lower.Count)
                {
                    long cross = Cross(lower[^2], lower[^1], p);
                    bool isRightTurn = cross < 0;
                    bool isColinear = cross == 0;
                    if (isRightTurn || (!includeColinearPoints && isColinear))
                    {
                        lower.RemoveAt(lower.Count - 1);
                        continue;
                    }
                    break;
                }
                lower.Add(p);
            }

            for (int i = points.Count - 1; 0 <= i; --i)
            {
                Vector3Int p = points[i];
                while (2 <= upper.Count)
                {
                    long cross = Cross(upper[^2], upper[^1], p);
                    bool isRightTurn = cross < 0;
                    bool isColinear = cross == 0;
                    if (isRightTurn || (!includeColinearPoints && isColinear))
                    {
                        upper.RemoveAt(upper.Count - 1);
                        continue;
                    }
                    break;
                }
                upper.Add(p);
            }

            List<Vector3Int> hull = PrepareHullResult(resultBuffer, lower.Count + upper.Count - 2);
            foreach (Vector3Int lowerPoint in lower)
            {
                hull.Add(lowerPoint);
            }
            int upperCount = upper.Count;
            for (int i = 1; i < upperCount - 1; ++i)
            {
                hull.Add(upper[i]);
            }
            if (!includeColinearPoints && 2 < hull.Count)
            {
                PruneColinearOnHull(hull);
            }
            return hull;
        }

        private static List<FastVector3Int> BuildConvexHullMonotoneChain(
            IEnumerable<FastVector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints,
            List<FastVector3Int> resultBuffer = null
        )
        {
            using PooledResource<List<FastVector3Int>> pointsResource =
                Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> points);
            points.AddRange(pointsSet);

            points.Sort(
                (lhs, rhs) =>
                {
                    int cmp = lhs.x.CompareTo(rhs.x);
                    return cmp != 0 ? cmp : lhs.y.CompareTo(rhs.y);
                }
            );
            DeduplicateSortedFastVector3Int(points);
            if (points.Count <= 1)
            {
                return CopyHullResult(resultBuffer, points);
            }

            if (2 <= points.Count)
            {
                FastVector3Int first = points[0];
                FastVector3Int last = points[^1];
                bool allColinear = true;
                int pointsCount = points.Count;
                for (int i = 1; i < pointsCount - 1; ++i)
                {
                    long cross = Cross(first, last, points[i]);
                    if (cross != 0)
                    {
                        allColinear = false;
                        break;
                    }
                }
                if (allColinear)
                {
                    if (includeColinearPoints)
                    {
                        return CopyHullResult(resultBuffer, points);
                    }
                    else
                    {
                        return CopyHullPair(resultBuffer, points[0], points[^1]);
                    }
                }
            }

            using PooledResource<List<FastVector3Int>> lowerRes = Buffers<FastVector3Int>.List.Get(
                out List<FastVector3Int> lower
            );
            using PooledResource<List<FastVector3Int>> upperRes = Buffers<FastVector3Int>.List.Get(
                out List<FastVector3Int> upper
            );

            foreach (FastVector3Int p in points)
            {
                while (2 <= lower.Count)
                {
                    long cross = Cross(lower[^2], lower[^1], p);
                    bool isRightTurn = cross < 0;
                    bool isColinear = cross == 0;
                    if (isRightTurn || (!includeColinearPoints && isColinear))
                    {
                        lower.RemoveAt(lower.Count - 1);
                        continue;
                    }
                    break;
                }
                lower.Add(p);
            }

            for (int i = points.Count - 1; 0 <= i; --i)
            {
                FastVector3Int p = points[i];
                while (2 <= upper.Count)
                {
                    long cross = Cross(upper[^2], upper[^1], p);
                    bool isRightTurn = cross < 0;
                    bool isColinear = cross == 0;
                    if (isRightTurn || (!includeColinearPoints && isColinear))
                    {
                        upper.RemoveAt(upper.Count - 1);
                        continue;
                    }
                    break;
                }
                upper.Add(p);
            }

            List<FastVector3Int> hull = PrepareHullResult(
                resultBuffer,
                lower.Count + upper.Count - 2
            );
            foreach (FastVector3Int lowerPoint in lower)
            {
                hull.Add(lowerPoint);
            }
            int upperCount = upper.Count;
            for (int i = 1; i < upperCount - 1; ++i)
            {
                hull.Add(upper[i]);
            }
            if (!includeColinearPoints && 2 < hull.Count)
            {
                PruneColinearOnHull(hull);
            }
            return hull;
        }

        private static List<FastVector3Int> BuildConvexHullJarvis(
            IEnumerable<FastVector3Int> pointsSet,
            Grid grid,
            bool includeColinearPoints,
            List<FastVector3Int> resultBuffer = null
        )
        {
            using PooledResource<List<FastVector3Int>> ptsRes = Buffers<FastVector3Int>.List.Get(
                out List<FastVector3Int> points
            );
            points.AddRange(pointsSet);
            if (points.Count == 0)
            {
                return PrepareHullResult(resultBuffer, 0);
            }

            points.Sort(
                (lhs, rhs) =>
                {
                    int cmp = lhs.x.CompareTo(rhs.x);
                    return cmp != 0 ? cmp : lhs.y.CompareTo(rhs.y);
                }
            );
            DeduplicateSortedFastVector3Int(points);
            if (points.Count == 0)
            {
                return PrepareHullResult(resultBuffer, 0);
            }
            if (points.Count == 1)
            {
                return CopyHullResult(resultBuffer, points);
            }

            FastVector3Int start = points[0];
            int pointsCount = points.Count;
            for (int i = 1; i < pointsCount; ++i)
            {
                FastVector3Int w = points[i];
                if (w.x < start.x || (w.x == start.x && w.y < start.y))
                {
                    start = w;
                }
            }

            bool allColinear = true;
            FastVector3Int anyOther = start;
            foreach (FastVector3Int point in points)
            {
                if (point != start)
                {
                    anyOther = point;
                    break;
                }
            }
            foreach (FastVector3Int p in points)
            {
                if (p == start || p == anyOther)
                {
                    continue;
                }
                if (Cross(start, anyOther, p) != 0)
                {
                    allColinear = false;
                    break;
                }
            }
            if (allColinear)
            {
                if (includeColinearPoints)
                {
                    points.Sort(
                        (a, b) =>
                        {
                            int cmp = a.x.CompareTo(b.x);
                            return cmp != 0 ? cmp : a.y.CompareTo(b.y);
                        }
                    );
                    return CopyHullResult(resultBuffer, points);
                }
                else
                {
                    FastVector3Int min = start;
                    FastVector3Int max = start;
                    foreach (FastVector3Int w in points)
                    {
                        if (w.x < min.x || (w.x == min.x && w.y < min.y))
                        {
                            min = w;
                        }
                        if (max.x < w.x || (w.x == max.x && max.y < w.y))
                        {
                            max = w;
                        }
                    }
                    return CopyHullPair(resultBuffer, min, max);
                }
            }

            List<FastVector3Int> hull = PrepareHullResult(resultBuffer, points.Count + 1);
            FastVector3Int current = start;
            int guard = 0;
            int guardMax = Math.Max(8, points.Count * 8);
            do
            {
                hull.Add(current);
                if (!includeColinearPoints)
                {
                    TrimTailColinear(hull);
                }

                FastVector3Int candidate =
                    points[0] == current && 1 < points.Count ? points[1] : points[0];
                foreach (FastVector3Int p in points)
                {
                    if (p == current)
                    {
                        continue;
                    }
                    long rel = Cross(current, candidate, p);
                    if (0 < rel)
                    {
                        candidate = p;
                    }
                    else if (rel == 0)
                    {
                        double distCandidate = DistanceSquared(current, candidate);
                        double distP = DistanceSquared(current, p);
                        if (distCandidate < distP)
                        {
                            candidate = p;
                        }
                    }
                }

                if (includeColinearPoints)
                {
                    using PooledResource<List<FastVector3Int>> colinearRes =
                        Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> colinear);

                    foreach (FastVector3Int p in points)
                    {
                        if (p == current || p == candidate)
                        {
                            continue;
                        }
                        long rel = Cross(current, candidate, p);
                        if (rel == 0)
                        {
                            colinear.Add(p);
                        }
                    }

                    if (0 < colinear.Count)
                    {
                        /* All points are sorted by x and then y, so these are in order along the edge. */
                        if (
                            candidate.x < current.x
                            || (candidate.x == current.x && candidate.y < current.y)
                        )
                        {
                            colinear.Reverse();
                        }

                        using PooledResource<HashSet<FastVector3Int>> hullSetRes =
                            Buffers<FastVector3Int>.HashSet.Get(
                                out HashSet<FastVector3Int> hullSet
                            );
                        foreach (FastVector3Int h in hull)
                        {
                            hullSet.Add(h);
                        }
                        foreach (FastVector3Int p in colinear)
                        {
                            if (!hullSet.Contains(p))
                            {
                                hull.Add(p);
                            }
                        }
                        // The candidate is excluded from the collinear list, so its last entry is not the next vertex.
                        current = candidate;
                    }
                    else
                    {
                        current = candidate;
                    }
                }
                else
                {
                    current = candidate;
                }

                if (guardMax < ++guard)
                {
                    break;
                }
            } while (current != start);

            if (1 < hull.Count && hull[0] == hull[^1])
            {
                hull.RemoveAt(hull.Count - 1);
            }

            if (!includeColinearPoints && 2 < hull.Count)
            {
                PruneColinearOnHull(hull);
            }
            return hull;
        }

        private static List<FastVector3Int> BuildFastVectorJarvisHull(
            IEnumerable<FastVector3Int> pointsSet,
            bool includeColinearPoints
        )
        {
            using PooledResource<List<FastVector3Int>> uniquePointsResource =
                Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> uniquePoints);
            CollectUniqueCells(pointsSet, uniquePoints);
            if (uniquePoints.Count <= 2)
            {
                return new List<FastVector3Int>(uniquePoints);
            }

            using PooledResource<List<FastVector3Int>> hullResource =
                Buffers<FastVector3Int>.List.Get(out List<FastVector3Int> hull);
            BuildConvexHullJarvis(uniquePoints, null, includeColinearPoints, hull);
            StartAtLowestCell(hull);
            return new List<FastVector3Int>(hull);
        }

        /* Keeps the first point of each x and y, because the hull is flat. */
        private static void CollectUniqueCells(
            IEnumerable<FastVector3Int> pointsSet,
            List<FastVector3Int> uniquePoints
        )
        {
            using PooledResource<HashSet<FastVector3Int>> cellsResource =
                Buffers<FastVector3Int>.HashSet.Get(out HashSet<FastVector3Int> cells);
            foreach (FastVector3Int point in pointsSet.AsValueEnumerableRequired())
            {
                if (cells.Add(new FastVector3Int(point.x, point.y, 0)))
                {
                    uniquePoints.Add(point);
                }
            }
        }

        private static void StartAtLowestCell(List<FastVector3Int> hull)
        {
            int hullCount = hull.Count;
            int lowestIndex = 0;
            bool isLine = true;
            for (int i = 1; i < hullCount; ++i)
            {
                FastVector3Int point = hull[i];
                FastVector3Int lowest = hull[lowestIndex];
                if (point.y < lowest.y || (point.y == lowest.y && point.x < lowest.x))
                {
                    lowestIndex = i;
                }

                isLine = isLine && Cross(hull[0], hull[hullCount - 1], point) == 0;
            }

            if (lowestIndex == 0)
            {
                return;
            }

            if (isLine)
            {
                hull.Reverse();
                return;
            }

            /* Three reversals rotate the list in place. */
            hull.Reverse(0, lowestIndex);
            hull.Reverse(lowestIndex, hullCount - lowestIndex);
            hull.Reverse();
        }

        private static void PruneColinearOnHull(List<Vector3Int> hull, Grid grid = null)
        {
            if (hull == null || hull.Count <= 2)
            {
                return;
            }

            bool removed;
            do
            {
                removed = false;
                int hullCount = hull.Count;
                for (int i = 0; 2 < hullCount && i < hullCount; ++i)
                {
                    int prevIndex = (i - 1 + hullCount) % hullCount;
                    int nextIndex = (i + 1) % hullCount;
                    Vector3Int prevPoint = hull[prevIndex];
                    Vector3Int currentPoint = hull[i];
                    Vector3Int nextPoint = hull[nextIndex];

                    if (
                        IsColinear(prevPoint, currentPoint, nextPoint)
                        || (
                            grid != null
                            && AreWorldColinear(grid, prevPoint, currentPoint, nextPoint)
                        )
                    )
                    {
                        hull.RemoveAt(i);
                        removed = true;
                        break;
                    }
                }
            } while (removed);
        }

        private static void PruneColinearOnHull(List<FastVector3Int> hull, Grid grid = null)
        {
            if (hull == null || hull.Count <= 2)
            {
                return;
            }

            bool removed;
            do
            {
                removed = false;
                int hullCount = hull.Count;
                for (int i = 0; 2 < hullCount && i < hullCount; ++i)
                {
                    int prevIndex = (i - 1 + hullCount) % hullCount;
                    int nextIndex = (i + 1) % hullCount;
                    FastVector3Int prevPoint = hull[prevIndex];
                    FastVector3Int currentPoint = hull[i];
                    FastVector3Int nextPoint = hull[nextIndex];

                    if (
                        IsColinear(prevPoint, currentPoint, nextPoint)
                        || (
                            grid != null
                            && AreWorldColinear(grid, prevPoint, currentPoint, nextPoint)
                        )
                    )
                    {
                        hull.RemoveAt(i);
                        removed = true;
                        break;
                    }
                }
            } while (removed);
        }

        private static long Cross(Vector3Int origin, Vector3Int first, Vector3Int second)
        {
            long firstX = (long)first.x - origin.x;
            long firstY = (long)first.y - origin.y;
            long secondX = (long)second.x - origin.x;
            long secondY = (long)second.y - origin.y;
            return Cross(firstX, firstY, secondX, secondY);
        }

        private static long Cross(
            FastVector3Int origin,
            FastVector3Int first,
            FastVector3Int second
        )
        {
            long firstX = (long)first.x - origin.x;
            long firstY = (long)first.y - origin.y;
            long secondX = (long)second.x - origin.x;
            long secondY = (long)second.y - origin.y;
            return Cross(firstX, firstY, secondX, secondY);
        }

        /* The sign is exact for all cells. Only the value is limited, because it can need more than 64 bits. */
        private static long Cross(long firstX, long firstY, long secondX, long secondY)
        {
            const double limit = 1L << 62;
            /* Zero when each value fits in an int, and then nothing can overflow. */
            long upperBits =
                (firstX - int.MinValue)
                | (firstY - int.MinValue)
                | (secondX - int.MinValue)
                | (secondY - int.MinValue);
            if (upperBits >> 32 != 0)
            {
                double estimate = (double)firstX * secondY - (double)firstY * secondX;
                if (limit <= Math.Abs(estimate))
                {
                    return estimate < 0d ? long.MinValue : long.MaxValue;
                }
            }

            /* Each product can overflow, but their difference fits, so the overflows cancel out. */
            return unchecked(firstX * secondY - firstY * secondX);
        }

        private static List<T> PrepareHullResult<T>(List<T> buffer, int capacityHint)
        {
            int targetCapacity = Math.Max(0, capacityHint);
            if (buffer == null)
            {
                return new List<T>(targetCapacity);
            }

            buffer.Clear();
            if (buffer.Capacity < targetCapacity)
            {
                buffer.Capacity = targetCapacity;
            }
            return buffer;
        }

        private static List<T> CopyHullResult<T>(List<T> buffer, IReadOnlyList<T> source)
        {
            List<T> result = PrepareHullResult(buffer, source?.Count ?? 0);
            if (source == null)
            {
                return result;
            }

            for (int i = 0; i < source.Count; ++i)
            {
                result.Add(source[i]);
            }
            return result;
        }

        private static List<T> CopyHullPair<T>(List<T> buffer, T first, T second)
        {
            List<T> result = PrepareHullResult(buffer, 2);
            result.Add(first);
            result.Add(second);
            return result;
        }

        private static Vector2 ToWorld2D(Grid grid, Vector3Int cell)
        {
            Vector3 world = grid.CellToWorld(cell);
            return new Vector2(world.x, world.y);
        }

        private static Vector2 ToWorld2D(Grid grid, FastVector3Int cell)
        {
            Vector3 world = grid.CellToWorld(cell);
            return new Vector2(world.x, world.y);
        }

        private static double DistanceSquared(FastVector3Int a, FastVector3Int b)
        {
            double dx = (double)b.x - a.x;
            double dy = (double)b.y - a.y;
            return dx * dx + dy * dy;
        }

        private static bool IsPointOnSegment(Vector3Int start, Vector3Int end, Vector3Int point)
        {
            return Cross(start, end, point) == 0
                && Math.Min(start.x, end.x) <= point.x
                && point.x <= Math.Max(start.x, end.x)
                && Math.Min(start.y, end.y) <= point.y
                && point.y <= Math.Max(start.y, end.y);
        }

        private static bool IsPointOnSegment(
            FastVector3Int start,
            FastVector3Int end,
            FastVector3Int point
        )
        {
            return Cross(start, end, point) == 0
                && Math.Min(start.x, end.x) <= point.x
                && point.x <= Math.Max(start.x, end.x)
                && Math.Min(start.y, end.y) <= point.y
                && point.y <= Math.Max(start.y, end.y);
        }

        private static bool AreAllPointsOnHullEdges(
            IEnumerable<FastVector3Int> points,
            List<FastVector3Int> convexHull
        )
        {
            if (points == null)
            {
                return true;
            }

            int hullCount = convexHull?.Count ?? 0;
            if (hullCount < 2)
            {
                return true;
            }

            foreach (FastVector3Int point in points.AsValueEnumerableRequired())
            {
                bool isCorner = convexHull.Contains(point);
                if (isCorner)
                {
                    continue;
                }

                bool onEdge = false;
                for (int i = 0; i < hullCount; ++i)
                {
                    FastVector3Int start = convexHull[i];
                    FastVector3Int end = convexHull[(i + 1) % hullCount];
                    if (IsPointOnSegment(start, end, point))
                    {
                        onEdge = true;
                        break;
                    }
                }

                if (!onEdge)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsColinear(Vector3Int prev, Vector3Int current, Vector3Int next)
        {
            return Cross(prev, current, next) == 0;
        }

        private static bool IsColinear(
            FastVector3Int prev,
            FastVector3Int current,
            FastVector3Int next
        )
        {
            return Cross(prev, current, next) == 0;
        }

        private static bool AreWorldColinear(
            Grid grid,
            Vector3Int prev,
            Vector3Int current,
            Vector3Int next
        )
        {
            if (grid == null)
            {
                return false;
            }

            Vector2 prevWorld = ToWorld2D(grid, prev);
            Vector2 currentWorld = ToWorld2D(grid, current);
            Vector2 nextWorld = ToWorld2D(grid, next);
            float cross = Geometry.IsAPointLeftOfVectorOrOnTheLine(
                prevWorld,
                currentWorld,
                nextWorld
            );
            return Mathf.Abs(cross) <= ConvexHullRelationEpsilon;
        }

        private static bool AreWorldColinear(
            Grid grid,
            FastVector3Int prev,
            FastVector3Int current,
            FastVector3Int next
        )
        {
            if (grid == null)
            {
                return false;
            }

            Vector2 prevWorld = ToWorld2D(grid, prev);
            Vector2 currentWorld = ToWorld2D(grid, current);
            Vector2 nextWorld = ToWorld2D(grid, next);
            float cross = Geometry.IsAPointLeftOfVectorOrOnTheLine(
                prevWorld,
                currentWorld,
                nextWorld
            );
            return Mathf.Abs(cross) <= ConvexHullRelationEpsilon;
        }
    }
}
