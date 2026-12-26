// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Finds the convex hull of 2D positions and returns it as indices into those positions.
    /// </summary>
    /// <remarks>
    /// The corners come from the sign of a cross product that is exact for whole numbers up to 2^24. Otherwise, a
    /// position that is closer to its finished edge than about one millionth of the largest coordinate counts as
    /// part of that edge. This covers rotated and rounded input, but it can also leave out a real corner of a
    /// small shape that is far away from the origin.
    /// </remarks>
    internal static class Vector2ConvexHull
    {
        /* About 8 to 16 float steps of the largest coordinate. Whole numbers need no tolerance. */
        private const double EdgeTolerance = 1d / (1L << 20);
        private const double ArithmeticTolerance = 1d / (1L << 51);

        /* Each corner on an edge is checked again when the edge grows, so an edge without a limit costs the square
           of its corners. Rounding leaves far fewer corners than this on a straight edge. */
        private const int MaxStraightCornersPerEdge = 256;

        private static readonly Comparison<(int edge, double distance, int index)> EdgePointOrder =
            (lhs, rhs) =>
            {
                int order = lhs.edge.CompareTo(rhs.edge);
                return order != 0 ? order : lhs.distance.CompareTo(rhs.distance);
            };

        /// <summary>
        /// Builds the hull counterclockwise with the monotone chain algorithm, from the first position.
        /// </summary>
        /// <param name="positions">Positions without duplicates, sorted by x and then by y.</param>
        /// <param name="count">The number of positions to use.</param>
        /// <param name="includeColinearPoints">
        /// When true, keeps the positions on the edges. When false, corners that are straight except for
        /// rounding remain; see <see cref="RemoveStraightCorners"/>.
        /// </param>
        /// <param name="hull">Receives the indices of the hull.</param>
        internal static void BuildMonotoneChain(
            Vector2[] positions,
            int count,
            bool includeColinearPoints,
            List<int> hull
        )
        {
            hull.Clear();
            double tolerance = FindTolerance(positions, count);
            if (TryBuildLine(positions, count, 0, tolerance, includeColinearPoints, hull))
            {
                return;
            }

            bool isExact = tolerance == 0d;
            bool keepsStraight = includeColinearPoints && isExact;
            for (int i = 0; i < count; ++i)
            {
                AppendToChain(positions, hull, 0, i, keepsStraight);
            }

            int upperStart = hull.Count - 1;
            for (int i = count - 2; 0 <= i; --i)
            {
                AppendToChain(positions, hull, upperStart, i, keepsStraight);
            }

            // The upper chain ends at the first position again.
            hull.RemoveAt(hull.Count - 1);
            if (includeColinearPoints && !isExact)
            {
                InsertEdgePoints(positions, count, tolerance, hull);
            }
        }

        /// <summary>
        /// Builds the hull clockwise with the gift wrapping (Jarvis march) algorithm.
        /// </summary>
        /// <param name="positions">Positions without duplicates.</param>
        /// <param name="count">The number of positions to use.</param>
        /// <param name="start">The index of a position that is certainly a corner, such as the lowest one.</param>
        /// <param name="includeColinearPoints">
        /// When true, keeps the positions on the edges. When false, corners that are straight except for
        /// rounding remain; see <see cref="RemoveStraightCorners"/>.
        /// </param>
        /// <param name="hull">Receives the indices of the hull, from <paramref name="start"/>.</param>
        internal static void BuildJarvis(
            Vector2[] positions,
            int count,
            int start,
            bool includeColinearPoints,
            List<int> hull
        )
        {
            hull.Clear();
            double tolerance = FindTolerance(positions, count);
            if (TryBuildLine(positions, count, start, tolerance, includeColinearPoints, hull))
            {
                return;
            }

            int current = start;
            do
            {
                hull.Add(current);
                current = FindLeftmost(positions, count, current);
            } while (current != start && hull.Count < count);

            if (includeColinearPoints)
            {
                int cornerCount = hull.Count;
                hull.Reverse(1, cornerCount - 1);
                InsertEdgePoints(positions, count, tolerance, hull);
                int hullCount = hull.Count;
                hull.Reverse(1, hullCount - 1);
            }
        }

        /// <summary>
        /// Removes each corner that lies on the line between its neighbors, except for float rounding.
        /// </summary>
        /// <param name="polygon">The corners in either direction.</param>
        /// <param name="removeSpikes">
        /// When true, also removes corners at which the outline runs back over itself.
        /// </param>
        internal static void RemoveStraightCorners(List<Vector2> polygon, bool removeSpikes = false)
        {
            double tolerance = 0d;
            foreach (Vector2 corner in polygon)
            {
                if (!IsWhole(corner))
                {
                    tolerance = EdgeTolerance;
                    break;
                }
            }

            int cornerCount = polygon.Count;
            bool hasStraightCorner = false;
            for (int i = 0; 2 < cornerCount && i < cornerCount && !hasStraightCorner; ++i)
            {
                hasStraightCorner = IsStraight(
                    polygon[i == 0 ? cornerCount - 1 : i - 1],
                    polygon[i],
                    polygon[i == cornerCount - 1 ? 0 : i + 1]
                );
            }

            if (!hasStraightCorner)
            {
                return;
            }

            using PooledResource<List<Vector2>> originalResource = Buffers<Vector2>.List.Get(
                out List<Vector2> original
            );
            original.AddRange(polygon);
            using PooledResource<List<int>> keptResource = Buffers<int>.List.Get(
                out List<int> kept
            );
            for (int i = 0; i < cornerCount; ++i)
            {
                kept.Add(i);
            }

            int index = 0;
            int keptInARow = 0;
            while (2 < cornerCount && keptInARow < cornerCount)
            {
                int next = index == cornerCount - 1 ? 0 : index + 1;
                int previous = index == 0 ? cornerCount - 1 : index - 1;
                if (CanRemove(kept[previous], kept[index], kept[next]))
                {
                    kept.RemoveAt(index);
                    --cornerCount;
                    keptInARow = 0;
                    // The corner before this one has a new neighbor.
                    index = index == 0 ? cornerCount - 1 : index - 1;
                }
                else
                {
                    index = next;
                    ++keptInARow;
                }
            }

            polygon.Clear();
            foreach (int corner in kept)
            {
                polygon.Add(original[corner]);
            }

            bool IsStraight(Vector2 from, Vector2 corner, Vector2 to)
            {
                return (removeSpikes || IsBetween(from, to, corner, out _))
                    && IsOnLine(from, to, corner, tolerance);
            }

            bool CanRemove(int previous, int corner, int next)
            {
                Vector2 from = original[previous];
                Vector2 to = original[next];
                if (!IsStraight(from, original[corner], to))
                {
                    return false;
                }

                if (tolerance <= 0d)
                {
                    return true;
                }

                int originalCount = original.Count;
                int straightCorners = next - previous - 1;
                if (straightCorners < 0)
                {
                    straightCorners += originalCount;
                }

                if (MaxStraightCornersPerEdge < straightCorners)
                {
                    return false;
                }

                /* The corners that are gone already must stay close to the longer edge as well. */
                int other = previous;
                for (int i = 0; i < straightCorners; ++i)
                {
                    other = other == originalCount - 1 ? 0 : other + 1;
                    if (!IsOnLine(from, to, original[other], tolerance))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        private static bool IsWhole(Vector2 position)
        {
            return Math.Floor(position.x) == (double)position.x
                && Math.Floor(position.y) == (double)position.y;
        }

        private static double FindTolerance(Vector2[] positions, int count)
        {
            for (int i = 0; i < count; ++i)
            {
                if (!IsWhole(positions[i]))
                {
                    return EdgeTolerance;
                }
            }

            return 0d;
        }

        private static int FindLeftmost(Vector2[] positions, int count, int current)
        {
            Vector2 origin = positions[current];
            int candidate = current == 0 ? 1 : 0;
            for (int i = candidate + 1; i < count; ++i)
            {
                if (i == current)
                {
                    continue;
                }

                int turn = Turn(origin, positions[candidate], positions[i]);
                if (
                    0 < turn
                    || (
                        turn == 0
                        && DistanceSquared(origin, positions[candidate])
                            < DistanceSquared(origin, positions[i])
                    )
                )
                {
                    candidate = i;
                }
            }

            return candidate;
        }

        private static void AppendToChain(
            Vector2[] positions,
            List<int> chain,
            int chainStart,
            int next,
            bool keepsStraight
        )
        {
            while (chainStart + 2 <= chain.Count)
            {
                int turn = Turn(positions[chain[^2]], positions[chain[^1]], positions[next]);
                if (0 < turn || (turn == 0 && keepsStraight))
                {
                    break;
                }

                chain.RemoveAt(chain.Count - 1);
            }

            chain.Add(next);
        }

        /* Handles up to two positions, and positions that all lie on one line, from the end nearest to start. */
        private static bool TryBuildLine(
            Vector2[] positions,
            int count,
            int start,
            double tolerance,
            bool includeColinearPoints,
            List<int> hull
        )
        {
            if (count <= 0)
            {
                return true;
            }

            if (count == 1)
            {
                hull.Add(0);
                return true;
            }

            int left = 0;
            int right = 0;
            int bottom = 0;
            int top = 0;
            for (int i = 1; i < count; ++i)
            {
                Vector2 position = positions[i];
                left = position.x < positions[left].x ? i : left;
                right = positions[right].x < position.x ? i : right;
                bottom = position.y < positions[bottom].y ? i : bottom;
                top = positions[top].y < position.y ? i : top;
            }

            double width = (double)positions[right].x - positions[left].x;
            double height = (double)positions[top].y - positions[bottom].y;
            bool isWide = height <= width;
            int first = isWide ? left : bottom;
            int last = isWide ? right : top;
            if (
                DistanceSquared(positions[start], positions[last])
                < DistanceSquared(positions[start], positions[first])
            )
            {
                (first, last) = (last, first);
            }

            for (int i = 0; i < count; ++i)
            {
                if (!IsOnLine(positions[first], positions[last], positions[i], tolerance))
                {
                    return false;
                }
            }

            hull.Add(first);
            if (first == last)
            {
                return true;
            }

            if (includeColinearPoints)
            {
                using PooledResource<List<(int edge, double distance, int index)>> edgePointsLease =
                    Buffers<(int edge, double distance, int index)>.List.Get(
                        out List<(int edge, double distance, int index)> edgePoints
                    );
                for (int i = 0; i < count; ++i)
                {
                    if (i != first && i != last)
                    {
                        double distance = DistanceSquared(positions[first], positions[i]);
                        edgePoints.Add((0, distance, i));
                    }
                }

                edgePoints.Sort(EdgePointOrder);
                foreach ((_, _, int index) in edgePoints)
                {
                    hull.Add(index);
                }
            }

            hull.Add(last);
            return true;
        }

        /* Expects the corners counterclockwise and adds the other positions that lie on the edges. */
        private static void InsertEdgePoints(
            Vector2[] positions,
            int count,
            double tolerance,
            List<int> hull
        )
        {
            using PooledResource<List<int>> cornersLease = Buffers<int>.List.Get(
                out List<int> corners
            );
            corners.AddRange(hull);
            using PooledResource<HashSet<int>> isCornerLease = Buffers<int>.HashSet.Get(
                out HashSet<int> isCorner
            );
            using PooledResource<List<(int edge, double distance, int index)>> edgePointsLease =
                Buffers<(int edge, double distance, int index)>.List.Get(
                    out List<(int edge, double distance, int index)> edgePoints
                );

            double sumX = 0d;
            double sumY = 0d;
            double largest = 0d;
            foreach (int corner in corners)
            {
                isCorner.Add(corner);
                Vector2 position = positions[corner];
                sumX += position.x;
                sumY += position.y;
                largest = Math.Max(largest, LargestCoordinate(position));
            }

            /* Rounding is as large near an axis as at the ends of the edge, so all positions get the same limit. */
            double limit = tolerance == 0d ? 0d : tolerance * largest;

            int cornerCount = corners.Count;
            (double x, double y) center = (sumX / cornerCount, sumY / cornerCount);
            for (int i = 0; i < count; ++i)
            {
                if (
                    !isCorner.Contains(i)
                    && TryFindEdge(
                        positions,
                        corners,
                        center,
                        positions[i],
                        limit,
                        out int edge,
                        out double distance
                    )
                )
                {
                    edgePoints.Add((edge, distance, i));
                }
            }

            int edgePointCount = edgePoints.Count;
            if (edgePointCount == 0)
            {
                return;
            }

            edgePoints.Sort(EdgePointOrder);
            hull.Clear();
            int nextEdgePoint = 0;
            int cornerIndex = 0;
            foreach (int corner in corners)
            {
                hull.Add(corner);
                while (
                    nextEdgePoint < edgePointCount && edgePoints[nextEdgePoint].edge == cornerIndex
                )
                {
                    hull.Add(edgePoints[nextEdgePoint].index);
                    ++nextEdgePoint;
                }

                ++cornerIndex;
            }
        }

        private static bool TryFindEdge(
            Vector2[] positions,
            List<int> corners,
            (double x, double y) center,
            Vector2 position,
            double limit,
            out int edge,
            out double distance
        )
        {
            /* The corners are in order around the center, so a binary search finds the edge behind the position. */
            int cornerCount = corners.Count;
            (double x, double y) reference = ToCorner(0);
            (double x, double y) direction = (position.x - center.x, position.y - center.y);
            bool isInSecondHalf = IsInSecondHalf(direction);
            int low = 0;
            int high = cornerCount;
            while (low + 1 < high)
            {
                int middle = low + (high - low) / 2;
                (double x, double y) corner = ToCorner(middle);
                bool isCornerInSecondHalf = IsInSecondHalf(corner);
                bool isCornerBefore =
                    isCornerInSecondHalf == isInSecondHalf
                        ? 0d <= corner.x * direction.y - corner.y * direction.x
                        : isInSecondHalf;
                if (isCornerBefore)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            /* A position beside a corner can belong to the edge before or after it. */
            return IsOnEdge(low, out edge, out distance)
                || IsOnEdge(low == 0 ? cornerCount - 1 : low - 1, out edge, out distance)
                || IsOnEdge(low == cornerCount - 1 ? 0 : low + 1, out edge, out distance);

            (double x, double y) ToCorner(int index)
            {
                Vector2 corner = positions[corners[index]];
                return (corner.x - center.x, corner.y - center.y);
            }

            bool IsInSecondHalf((double x, double y) vector)
            {
                double side = reference.x * vector.y - reference.y * vector.x;
                return side < 0d
                    || (side == 0d && reference.x * vector.x + reference.y * vector.y < 0d);
            }

            bool IsOnEdge(int index, out int foundEdge, out double foundDistance)
            {
                foundEdge = index;
                Vector2 from = positions[corners[index]];
                Vector2 to = positions[corners[index == cornerCount - 1 ? 0 : index + 1]];
                return IsBetween(from, to, position, out foundDistance)
                    && IsNearLine(from, to, position, limit);
            }
        }

        private static bool IsBetween(
            Vector2 from,
            Vector2 to,
            Vector2 position,
            out double distance
        )
        {
            double x = (double)to.x - from.x;
            double y = (double)to.y - from.y;
            distance = x * ((double)position.x - from.x) + y * ((double)position.y - from.y);
            return 0d < distance && distance < x * x + y * y;
        }

        private static bool IsOnLine(Vector2 from, Vector2 to, Vector2 position, double tolerance)
        {
            if (tolerance == 0d)
            {
                return IsNearLine(from, to, position, 0d);
            }

            double largest = Math.Max(
                Math.Max(LargestCoordinate(from), LargestCoordinate(to)),
                LargestCoordinate(position)
            );
            return IsNearLine(from, to, position, tolerance * largest);
        }

        private static bool IsNearLine(Vector2 from, Vector2 to, Vector2 position, double limit)
        {
            double cross = Cross(from, to, position, out double rounding);
            if (limit == 0d)
            {
                return Math.Abs(cross) <= rounding;
            }

            double length = Math.Sqrt(DistanceSquared(from, to));
            return Math.Abs(cross) <= rounding + limit * length;
        }

        private static double LargestCoordinate(Vector2 position)
        {
            return Math.Max(Math.Abs(position.x), Math.Abs(position.y));
        }

        /* 1 when position is left of the line, -1 when it is right of it, 0 when it is on it. */
        private static int Turn(Vector2 from, Vector2 to, Vector2 position)
        {
            double cross = Cross(from, to, position, out double rounding);
            if (rounding < cross)
            {
                return 1;
            }

            return cross < -rounding ? -1 : 0;
        }

        private static double Cross(Vector2 from, Vector2 to, Vector2 position, out double rounding)
        {
            double left = ((double)to.x - from.x) * ((double)position.y - from.y);
            double right = ((double)to.y - from.y) * ((double)position.x - from.x);
            rounding = (Math.Abs(left) + Math.Abs(right)) * ArithmeticTolerance;
            return left - right;
        }

        private static double DistanceSquared(Vector2 from, Vector2 to)
        {
            double x = (double)to.x - from.x;
            double y = (double)to.y - from.y;
            return x * x + y * y;
        }
    }
}
