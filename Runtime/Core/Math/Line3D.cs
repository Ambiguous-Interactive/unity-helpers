// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using DataStructure;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// Represents a line segment defined by two endpoints in 3D space.
    /// </summary>
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    public readonly partial struct Line3D : IEquatable<Line3D>
    {
        /* The squared sine of the angle below which float rounding decides the direction. */
        private const double ParallelTolerance = 1e-13d;

        /// <summary>
        /// Equality operator.
        /// </summary>
        public static bool operator ==(Line3D left, Line3D right)
        {
            return left.Equals(right);
        }

        /// <summary>
        /// Inequality operator.
        /// </summary>
        public static bool operator !=(Line3D left, Line3D right)
        {
            return !left.Equals(right);
        }

        /// <summary>
        /// Gets the length of the line segment.
        /// </summary>
        public float Length => Vector3.Distance(from, to);

        /// <summary>
        /// Gets the squared length of the line segment (more performant than Length).
        /// </summary>
        public float LengthSquared
        {
            get
            {
                float dx = to.x - from.x;
                float dy = to.y - from.y;
                float dz = to.z - from.z;
                return dx * dx + dy * dy + dz * dz;
            }
        }

        /// <summary>
        /// Gets the direction vector from 'from' to 'to' (unnormalized).
        /// </summary>
        public Vector3 Direction => to - from;

        /// <summary>
        /// Gets the normalized direction vector from 'from' to 'to'.
        /// </summary>
        public Vector3 NormalizedDirection => (to - from).normalized;

        /// <summary>
        /// The starting point of the line segment.
        /// </summary>
        [DataMember]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [WProtoMember(1)]
        [JsonInclude]
        public readonly Vector3 from;

        /// <summary>
        /// The ending point of the line segment.
        /// </summary>
        [DataMember]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [WProtoMember(2)]
        [JsonInclude]
        public readonly Vector3 to;

        /// <summary>
        /// Constructs a line segment from two points.
        /// </summary>
        /// <param name="from">The starting point.</param>
        /// <param name="to">The ending point.</param>
        [JsonConstructor]
        public Line3D(Vector3 from, Vector3 to)
        {
            this.from = from;
            this.to = to;
        }

        private static double Clamp01(double value)
        {
            if (value < 0d)
            {
                return 0d;
            }

            return 1d < value ? 1d : value;
        }

        private static Vector3 ClampToBounds(Vector3 p, BoundingBox3D bounds)
        {
            return new Vector3(
                Mathf.Clamp(p.x, bounds.min.x, bounds.max.x),
                Mathf.Clamp(p.y, bounds.min.y, bounds.max.y),
                Mathf.Clamp(p.z, bounds.min.z, bounds.max.z)
            );
        }

        /// <summary>
        /// Checks if this line segment intersects with a sphere.
        /// </summary>
        /// <param name="sphere">The sphere to test for intersection.</param>
        /// <returns>True if the line segment intersects or touches the sphere.</returns>
        public bool Intersects(Sphere sphere)
        {
            float distanceSquared = DistanceSquaredToPoint(sphere.center);
            float radiusSquared = sphere.radius * sphere.radius;
            return distanceSquared <= radiusSquared;
        }

        /// <summary>
        /// Checks if this line segment intersects with a bounding box.
        /// </summary>
        /// <param name="bounds">The bounding box to test for intersection.</param>
        /// <returns>True if the line segment intersects the bounding box.</returns>
        public bool Intersects(BoundingBox3D bounds)
        {
            if (bounds.IsEmpty)
            {
                return false;
            }

            return TryClipSegmentAABB(bounds, out _, out _);
        }

        /// <summary>
        /// Finds the closest points between this line segment and another line segment.
        /// For skew lines (lines that don't intersect and aren't parallel), this finds the unique closest pair.
        /// </summary>
        /// <param name="other">The other line segment.</param>
        /// <param name="thisClosest">The closest point on this line segment.</param>
        /// <param name="otherClosest">The closest point on the other line segment.</param>
        /// <returns>
        /// True if the segments are not parallel, false if they are parallel or nearly parallel.
        /// </returns>
        /// <remarks>
        /// Both closest points are written on both paths. A <c>false</c> result reports that the
        /// segments are parallel, so the written pair is one of the infinitely many closest pairs
        /// that arrangement admits rather than the unique one -- it does not mean nothing was written.
        /// </remarks>
        public bool TryGetClosestPoints(
            Line3D other,
            out Vector3 thisClosest,
            out Vector3 otherClosest
        )
        {
            return ComputeClosestPoints(other, out thisClosest, out otherClosest);
        }

        /// <summary>
        /// Calculates the shortest distance between this line segment and another line segment.
        /// </summary>
        /// <param name="other">The other line segment.</param>
        /// <returns>The shortest distance between the two line segments.</returns>
        public float DistanceToLine(Line3D other)
        {
            ComputeClosestPoints(other, out Vector3 thisClosest, out Vector3 otherClosest);
            return Vector3.Distance(thisClosest, otherClosest);
        }

        /// <summary>
        /// Calculates the shortest distance from a point to this line segment.
        /// </summary>
        /// <param name="point">The point to measure distance from.</param>
        /// <returns>The shortest distance from the point to the line segment.</returns>
        public float DistanceToPoint(Vector3 point)
        {
            Vector3 closestPoint = ClosestPointOnLine(point);
            return Vector3.Distance(point, closestPoint);
        }

        /// <summary>
        /// Calculates the squared distance from a point to this line segment.
        /// More performant than DistanceToPoint when only comparing distances.
        /// </summary>
        /// <param name="point">The point to measure distance from.</param>
        /// <returns>The squared distance from the point to the line segment.</returns>
        public float DistanceSquaredToPoint(Vector3 point)
        {
            Vector3 closestPoint = ClosestPointOnLine(point);
            return (point - closestPoint).sqrMagnitude;
        }

        /// <summary>
        /// Calculates the shortest distance from a sphere to this line segment.
        /// Returns 0 if the line intersects the sphere.
        /// </summary>
        /// <param name="sphere">The sphere to measure distance from.</param>
        /// <returns>The shortest distance from the sphere's surface to the line segment.</returns>
        public float DistanceToSphere(Sphere sphere)
        {
            float distanceToCenter = DistanceToPoint(sphere.center);
            return Mathf.Max(0f, distanceToCenter - sphere.radius);
        }

        /// <summary>
        /// Calculates the shortest distance from a bounding box to this line segment.
        /// Returns 0 if the line intersects the bounding box.
        /// </summary>
        /// <param name="bounds">The bounding box to measure distance from.</param>
        /// <returns>The shortest distance from the bounding box to the line segment.</returns>
        public float DistanceToBounds(BoundingBox3D bounds)
        {
            if (bounds.IsEmpty)
            {
                return float.PositiveInfinity;
            }

            Vector3 closestOnLine = ClosestPointOnBounds(bounds);
            Vector3 closestOnBounds = ClampToBounds(closestOnLine, bounds);
            return Vector3.Distance(closestOnLine, closestOnBounds);
        }

        /// <summary>
        /// Finds the closest point on this line segment to the given point.
        /// </summary>
        /// <param name="point">The point to project onto the line.</param>
        /// <returns>The closest point on the line segment.</returns>
        public Vector3 ClosestPointOnLine(Vector3 point)
        {
            Vector3 dir = to - from;
            float lengthSq = dir.sqrMagnitude;

            if (Mathf.Approximately(lengthSq, 0))
            {
                return from;
            }

            float t = Vector3.Dot(point - from, dir) / lengthSq;
            t = Mathf.Clamp01(t);

            return from + t * dir;
        }

        /// <summary>
        /// Finds the closest point on this line segment to a bounding box.
        /// </summary>
        /// <param name="bounds">The bounding box.</param>
        /// <returns>The closest point on the line segment to the bounding box.</returns>
        public Vector3 ClosestPointOnBounds(BoundingBox3D bounds)
        {
            if (bounds.IsEmpty)
            {
                return from;
            }

            if (TryClipSegmentAABB(bounds, out float tEnter, out _))
            {
                float tHit = Mathf.Clamp01(tEnter);
                return from + (to - from) * tHit;
            }

            // Minimize squared distance along the segment; it is convex on the closed parameter interval.
            Vector3 d = to - from;
            float lenSq = d.sqrMagnitude;
            if (lenSq <= 1e-20f)
            {
                return from;
            }

            Vector3 localFrom = from;

            float g0 = G(0f);
            float g1 = G(1f);
            if (0f <= g0)
            {
                return from;
            }
            if (g1 <= 0f)
            {
                return to;
            }

            float a = 0f;
            float b = 1f;
            for (int i = 0; i < 50; ++i)
            {
                float m = 0.5f * (a + b);
                float gm = G(m);
                if (0f < gm)
                {
                    b = m;
                }
                else
                {
                    a = m;
                }
            }
            float tStar = 0.5f * (a + b);
            return from + d * tStar;

            float G(float t)
            {
                Vector3 p = localFrom + d * t;
                Vector3 c = ClampToBounds(p, bounds);
                Vector3 diff = p - c;
                return diff.x * d.x + diff.y * d.y + diff.z * d.z;
            }
        }

        /// <summary>
        /// Checks if a point lies on this line segment (within a specified tolerance).
        /// </summary>
        /// <param name="point">The point to check.</param>
        /// <param name="tolerance">The maximum distance from the line to consider the point as contained.</param>
        /// <returns>True if the point lies on the line segment within the tolerance, false otherwise.</returns>
        public bool Contains(Vector3 point, float tolerance = 0.0001f)
        {
            Vector3 closestPoint = ClosestPointOnLine(point);
            return Vector3.Distance(point, closestPoint) <= tolerance;
        }

        /// <summary>
        /// Checks if this line is equal to another line.
        /// Two lines are equal when their endpoints match exactly, in the same order. Unity's
        /// <c>Vector3</c> <c>==</c> is an approximate comparison and its hash is not, so exact
        /// comparison is what keeps equal lines in the same hash bucket.
        /// </summary>
        public bool Equals(Line3D other)
        {
            return from.Equals(other.from) && to.Equals(other.to);
        }

        /// <summary>
        /// Checks whether both endpoints sit within <paramref name="tolerance"/> of another line's,
        /// in the same order.
        /// </summary>
        /// <param name="other">The other line to compare.</param>
        /// <param name="tolerance">Maximum permitted per-component difference, and the whole of it: nothing relative to the magnitudes is added. Must be finite and non-negative.</param>
        /// <returns>
        /// True when both endpoints agree within <paramref name="tolerance"/>; false when
        /// <paramref name="tolerance"/> is negative, infinite, or not a number. A non-finite
        /// coordinate compares exactly, so two identical infinite endpoints are approximately equal
        /// and this stays reflexive for every line.
        /// </returns>
        public bool ApproximatelyEquals(Line3D other, float tolerance)
        {
            if (float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance < 0f)
            {
                return false;
            }

            return WallMath.WithinTolerance(from, other.from, tolerance)
                && WallMath.WithinTolerance(to, other.to, tolerance);
        }

        /// <summary>
        /// Checks if this line is equal to another object. Only another <see cref="Line3D"/> can be
        /// equal to a line.
        /// </summary>
        public override bool Equals(object obj)
        {
            return obj is Line3D other && Equals(other);
        }

        /// <summary>
        /// Gets the hash code for this line, derived from exactly the members
        /// <see cref="Equals(Line3D)"/> compares.
        /// </summary>
        public override int GetHashCode()
        {
            return Objects.HashCode(from, to);
        }

        /// <summary>
        /// Returns a string representation of this line.
        /// </summary>
        public override string ToString()
        {
            return $"Line3D(from: {from}, to: {to})";
        }

        private bool ComputeClosestPoints(
            Line3D other,
            out Vector3 thisClosest,
            out Vector3 otherClosest
        )
        {
            double x1 = (double)to.x - from.x;
            double y1 = (double)to.y - from.y;
            double z1 = (double)to.z - from.z;
            double x2 = (double)other.to.x - other.from.x;
            double y2 = (double)other.to.y - other.from.y;
            double z2 = (double)other.to.z - other.from.z;
            double x = (double)from.x - other.from.x;
            double y = (double)from.y - other.from.y;
            double z = (double)from.z - other.from.z;

            double a = x1 * x1 + y1 * y1 + z1 * z1;
            double b = x1 * x2 + y1 * y2 + z1 * z2;
            double c = x1 * x + y1 * y + z1 * z;
            double e = x2 * x2 + y2 * y2 + z2 * z2;
            double f = x2 * x + y2 * y + z2 * z;
            /* The length of the cross product keeps the digits that a * e - b * b loses for a small angle. */
            double crossX = y1 * z2 - z1 * y2;
            double crossY = z1 * x2 - x1 * z2;
            double crossZ = x1 * y2 - y1 * x2;
            double denominator = crossX * crossX + crossY * crossY + crossZ * crossZ;
            bool isParallel = denominator <= ParallelTolerance * a * e;

            /*
               The best point on this segment for the whole other line, then the best point on the other segment
               for that one. When the other segment ends before it, that end decides the point on this segment.
            */
            double numerator =
                crossX * (y2 * z - z2 * y)
                + crossY * (z2 * x - x2 * z)
                + crossZ * (x2 * y - y2 * x);
            double s = isParallel ? 0d : Clamp01(numerator / denominator);
            double t = e == 0d ? 0d : (b * s + f) / e;
            if (t < 0d || 1d < t || e == 0d)
            {
                t = Clamp01(t);
                s = a == 0d ? 0d : Clamp01((b * t - c) / a);
            }

            thisClosest = new Vector3(
                (float)(from.x + s * x1),
                (float)(from.y + s * y1),
                (float)(from.z + s * z1)
            );
            otherClosest = new Vector3(
                (float)(other.from.x + t * x2),
                (float)(other.from.y + t * y2),
                (float)(other.from.z + t * z2)
            );
            return !isParallel;
        }

        private bool TryClipSegmentAABB(BoundingBox3D bounds, out float tEnter, out float tExit)
        {
            Vector3 d = to - from;

            float enter = 0f;
            float exit = 1f;

            if (Mathf.Abs(d.x) < 1e-8f)
            {
                if (from.x < bounds.min.x || bounds.max.x < from.x)
                {
                    tEnter = enter;
                    tExit = exit;
                    return false;
                }
            }
            else
            {
                float inv = 1f / d.x;
                float t1 = (bounds.min.x - from.x) * inv;
                float t2 = (bounds.max.x - from.x) * inv;
                if (t2 < t1)
                {
                    (t1, t2) = (t2, t1);
                }
                enter = Mathf.Max(enter, t1);
                exit = Mathf.Min(exit, t2);
                if (exit < enter)
                {
                    tEnter = enter;
                    tExit = exit;
                    return false;
                }
            }

            if (Mathf.Abs(d.y) < 1e-8f)
            {
                if (from.y < bounds.min.y || bounds.max.y < from.y)
                {
                    tEnter = enter;
                    tExit = exit;
                    return false;
                }
            }
            else
            {
                float inv = 1f / d.y;
                float t1 = (bounds.min.y - from.y) * inv;
                float t2 = (bounds.max.y - from.y) * inv;
                if (t2 < t1)
                {
                    (t1, t2) = (t2, t1);
                }
                enter = Mathf.Max(enter, t1);
                exit = Mathf.Min(exit, t2);
                if (exit < enter)
                {
                    tEnter = enter;
                    tExit = exit;
                    return false;
                }
            }

            if (Mathf.Abs(d.z) < 1e-8f)
            {
                if (from.z < bounds.min.z || bounds.max.z < from.z)
                {
                    tEnter = enter;
                    tExit = exit;
                    return false;
                }
            }
            else
            {
                float inv = 1f / d.z;
                float t1 = (bounds.min.z - from.z) * inv;
                float t2 = (bounds.max.z - from.z) * inv;
                if (t2 < t1)
                {
                    (t1, t2) = (t2, t1);
                }
                enter = Mathf.Max(enter, t1);
                exit = Mathf.Min(exit, t2);
                if (exit < enter)
                {
                    tEnter = enter;
                    tExit = exit;
                    return false;
                }
            }

            tEnter = enter;
            tExit = exit;
            return 0f <= exit && enter <= 1f && enter <= exit;
        }
    }
}
