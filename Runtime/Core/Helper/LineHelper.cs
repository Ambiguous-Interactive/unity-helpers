// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The polyline simplification in this file is the Ramer-Douglas-Peucker algorithm, by way of the C#
// implementation by Craig Selbert,
// https://www.codeproject.com/Articles/18936/A-Csharp-Implementation-of-Douglas-Peucker-Line-Ap.
// This is an adaptation of that work; the design is the original author's. The upstream license is
// not recorded in this repository. See docs/project/third-party-notices.md.

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Polyline simplification and distance helpers.
    /// </summary>
    public static class LineHelper
    {
        /*
            c# implementation of the Ramer-Douglas-Peucker-Algorithm by Craig Selbert slightly adapted for Unity Vector Types
            https://www.codeproject.com/Articles/18936/A-Csharp-Implementation-of-Douglas-Peucker-Line-Ap
        */
        /// <summary>
        /// Douglas–Peucker simplification that preserves extreme points with high precision (double tolerance).
        /// </summary>
        /// <remarks>
        /// Between the first and last point, points with a <c>NaN</c> or infinite coordinate are left out.
        /// </remarks>
        /// <param name="points">Input polyline points.</param>
        /// <param name="tolerance">Maximum allowable deviation.</param>
        /// <param name="buffer">Optional destination list; the input list may also be used as the destination.</param>
        /// <returns>Output simplified points in the supplied buffer, or the original short input when no buffer is supplied.</returns>
        /// <example>
        /// <code>
        /// // Keep tighter shape fidelity
        /// var precise = LineHelper.SimplifyPrecise(rawPoints, tolerance: 0.01);
        /// </code>
        /// </example>
        public static List<Vector2> SimplifyPrecise(
            List<Vector2> points,
            double tolerance,
            List<Vector2> buffer = null
        )
        {
            if (points == null || points.Count < 3)
            {
                if (buffer == null)
                {
                    return points;
                }

                if (!ReferenceEquals(points, buffer))
                {
                    buffer.Clear();
                    if (points != null)
                    {
                        buffer.AddRange(points);
                    }
                }

                return buffer;
            }

            int firstPoint = 0;
            int lastPoint = points.Count - 1;

            while (firstPoint < lastPoint && points[firstPoint] == points[lastPoint])
            {
                lastPoint--;
            }

            if (lastPoint <= firstPoint)
            {
                Vector2 first = points[firstPoint];
                buffer ??= new List<Vector2>(1);
                buffer.Clear();
                buffer.Add(first);
                return buffer;
            }

            using PooledResource<List<int>> keepersLease = Buffers<int>.List.Get(
                out List<int> pointIndexesToKeep
            );
            using PooledResource<List<int>> pendingLease = Buffers<int>.List.Get(
                out List<int> pendingLastPoints
            );
            pointIndexesToKeep.Add(firstPoint);
            pendingLastPoints.Add(lastPoint);

            /*
                A farthest point is always strictly between the ends of its span, so every step either
                shortens the span or finishes it.
            */
            while (0 < pendingLastPoints.Count)
            {
                int pendingIndex = pendingLastPoints.Count - 1;
                int spanEnd = pendingLastPoints[pendingIndex];
                int farthestPoint = IndexOfFarthestPoint(points, firstPoint, spanEnd, tolerance);
                if (firstPoint < farthestPoint)
                {
                    pendingLastPoints.Add(farthestPoint);
                    continue;
                }

                pendingLastPoints.RemoveAt(pendingIndex);
                pointIndexesToKeep.Add(spanEnd);
                firstPoint = spanEnd;
            }

            buffer ??= new List<Vector2>(pointIndexesToKeep.Count);
            if (ReferenceEquals(points, buffer))
            {
                int destination = 0;
                foreach (int pointIndex in pointIndexesToKeep)
                {
                    buffer[destination++] = points[pointIndex];
                }

                buffer.RemoveRange(destination, buffer.Count - destination);
                return buffer;
            }

            buffer.Clear();
            foreach (int pointIndex in pointIndexesToKeep)
            {
                buffer.Add(points[pointIndex]);
            }
            return buffer;
        }

        /// <summary>
        /// Fast Douglas–Peucker simplification using float epsilon.
        /// </summary>
        /// <param name="points">Input polyline points.</param>
        /// <param name="epsilon">Maximum allowable deviation.</param>
        /// <param name="buffer">Optional destination list; the input list may also be used as the destination.</param>
        /// <returns>Output simplified points (in buffer if provided).</returns>
        /// <example>
        /// <code>
        /// // Faster, good for on-frame simplification
        /// var simplified = LineHelper.Simplify(rawPoints, epsilon: 0.1f);
        /// </code>
        /// </example>
        public static List<Vector2> Simplify(
            List<Vector2> points,
            float epsilon,
            List<Vector2> buffer = null
        )
        {
            int pointCount = points?.Count ?? 0;
            buffer ??= new List<Vector2>(pointCount);
            if (ReferenceEquals(points, buffer))
            {
                if (pointCount < 3 || epsilon <= 0)
                {
                    return buffer;
                }

                using PooledResource<List<Vector2>> sourceLease = Buffers<Vector2>.List.Get(
                    out List<Vector2> source
                );
                source.AddRange(points);
                return Simplify(source, epsilon, buffer);
            }

            buffer.Clear();
            if (0 < pointCount && buffer.Capacity < pointCount)
            {
                buffer.Capacity = pointCount;
            }
            if (points == null)
            {
                return buffer;
            }

            if (pointCount < 3 || epsilon <= 0)
            {
                buffer.AddRange(points);
                return buffer;
            }

            SimplifyRecursive(points, 0, pointCount - 1, epsilon, buffer);
            buffer.Add(points[pointCount - 1]);
            return buffer;
        }

        private static float PerpendicularDistance(
            Vector2 point,
            Vector2 lineStart,
            Vector2 lineEnd
        )
        {
            float xDistance = lineEnd.x - lineStart.x;
            float yDistance = lineEnd.y - lineStart.y;

            if (Mathf.Approximately(xDistance, 0) && Mathf.Approximately(yDistance, 0))
            {
                return Vector2.Distance(point, lineStart);
            }

            float t =
                ((point.x - lineStart.x) * xDistance + (point.y - lineStart.y) * yDistance)
                / (xDistance * xDistance + yDistance * yDistance);

            Vector2 closestPoint = t switch
            {
                < 0 => lineStart,
                > 1 => lineEnd,
                _ => new Vector2(lineStart.x + t * xDistance, lineStart.y + t * yDistance),
            };

            return Vector2.Distance(point, closestPoint);
        }

        private static int IndexOfFarthestPoint(
            List<Vector2> points,
            int firstPoint,
            int lastPoint,
            double tolerance
        )
        {
            Vector2 lineStart = points[firstPoint];
            Vector2 lineEnd = points[lastPoint];

            /*
                Floats lose the area of a small triangle far from the origin, so coordinates are taken
                relative to the first point in double precision.
            */
            double lineX = (double)lineEnd.x - lineStart.x;
            double lineY = (double)lineEnd.y - lineStart.y;
            double length = System.Math.Sqrt(lineX * lineX + lineY * lineY);

            double maxDistance = 0;
            int farthestPoint = firstPoint;
            for (int index = firstPoint + 1; index < lastPoint; ++index)
            {
                Vector2 point = points[index];
                double pointX = (double)point.x - lineStart.x;
                double pointY = (double)point.y - lineStart.y;
                double distance = System.Math.Abs(lineX * pointY - lineY * pointX) / length;
                if (maxDistance < distance && distance < double.PositiveInfinity)
                {
                    maxDistance = distance;
                    farthestPoint = index;
                }
            }

            return tolerance < maxDistance ? farthestPoint : firstPoint;
        }

        private static void SimplifyRecursive(
            List<Vector2> points,
            int startIndex,
            int endIndex,
            float epsilon,
            List<Vector2> buffer
        )
        {
            if (endIndex <= startIndex + 1)
            {
                buffer.Add(points[startIndex]);
                return;
            }

            float maxDistance = 0;
            int maxIndex = startIndex;

            for (int i = startIndex + 1; i < endIndex; ++i)
            {
                float distance = PerpendicularDistance(
                    points[i],
                    points[startIndex],
                    points[endIndex]
                );
                if (maxDistance < distance)
                {
                    maxIndex = i;
                    maxDistance = distance;
                }
            }

            if (epsilon < maxDistance)
            {
                SimplifyRecursive(points, startIndex, maxIndex, epsilon, buffer);
                SimplifyRecursive(points, maxIndex, endIndex, epsilon, buffer);
            }
            else
            {
                buffer.Add(points[startIndex]);
            }
        }
    }
}
