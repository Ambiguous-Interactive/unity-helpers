// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure
{
    using System;
    using System.Runtime.CompilerServices;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>
    /// Overflow-safe bounds, distance, and grid arithmetic shared by spatial trees and hashes.
    /// </summary>
    internal static class SpatialQueryMath
    {
        /// <summary>
        /// The widest cell radius a query can need. The whole signed-int cell grid is this many
        /// cells across, so clamping here can never exclude an occupied cell.
        /// </summary>
        internal const long MaximumCellRadius = uint.MaxValue;

        internal static Bounds CreateConservativeBounds(
            Vector3 minimum,
            Vector3 maximum,
            float minimumSize = 0f
        )
        {
            GetConservativeAxis(
                minimum.x,
                maximum.x,
                minimumSize,
                out float centerX,
                out float extentX
            );
            GetConservativeAxis(
                minimum.y,
                maximum.y,
                minimumSize,
                out float centerY,
                out float extentY
            );
            GetConservativeAxis(
                minimum.z,
                maximum.z,
                minimumSize,
                out float centerZ,
                out float extentZ
            );
            Bounds bounds = new(new Vector3(centerX, centerY, centerZ), Vector3.zero);
            bounds.extents = new Vector3(extentX, extentY, extentZ);
            return bounds;
        }

        internal static Bounds Union(Bounds left, Bounds right, float minimumSize = 0f)
        {
            return CreateConservativeBounds(
                Vector3.Min(left.min, right.min),
                Vector3.Max(left.max, right.max),
                minimumSize
            );
        }

        internal static Vector3 Midpoint(Vector3 minimum, Vector3 maximum)
        {
            return new Vector3(
                Midpoint(minimum.x, maximum.x),
                Midpoint(minimum.y, maximum.y),
                Midpoint(minimum.z, maximum.z)
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsFinite(Vector2 value)
        {
            return WallMath.IsFinite(value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsFinite(Vector3 value)
        {
            return WallMath.IsFinite(value);
        }

        /// <summary>
        /// True when any component is NaN. Infinite components are allowed: they clamp onto the
        /// ends of the cell grid and describe a query volume that covers everything.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaN(Vector2 value)
        {
            return float.IsNaN(value.x) || float.IsNaN(value.y);
        }

        /// <summary>
        /// True when any component is NaN. Infinite components are allowed: they clamp onto the
        /// ends of the cell grid and describe a query volume that covers everything.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaN(Vector3 value)
        {
            return float.IsNaN(value.x) || float.IsNaN(value.y) || float.IsNaN(value.z);
        }

        /// <summary>
        /// True when a query box cannot describe a region at all: a NaN edge, or a negative size
        /// that leaves its max below its min. A zero-size box is valid and matches points on it.
        /// </summary>
        internal static bool IsInvalidQueryBounds(in Bounds bounds)
        {
            // Copy Bounds once; property reads through an in parameter otherwise make defensive copies.
            Bounds self = bounds;
            Vector3 minimum = self.min;
            Vector3 maximum = self.max;
            if (IsNaN(minimum) || IsNaN(maximum))
            {
                return true;
            }

            return maximum.x < minimum.x || maximum.y < minimum.y || maximum.z < minimum.z;
        }

        /// <summary>
        /// Maximum squared distance from a point to a box.
        /// </summary>
        /// <remarks>Use the same precision for a whole subtree as for one point on the sphere.</remarks>
        internal static double FarthestCornerDistanceSquared(
            Vector3 minimum,
            Vector3 maximum,
            Vector3 point
        )
        {
            double x = Math.Max(
                Math.Abs((double)minimum.x - point.x),
                Math.Abs((double)maximum.x - point.x)
            );
            double y = Math.Max(
                Math.Abs((double)minimum.y - point.y),
                Math.Abs((double)maximum.y - point.y)
            );
            double z = Math.Max(
                Math.Abs((double)minimum.z - point.z),
                Math.Abs((double)maximum.z - point.z)
            );
            return (x * x) + (y * y) + (z * z);
        }

        /// <summary>
        /// Squared distance between two points.
        /// </summary>
        /// <remarks>Double preserves the range of squared float inputs.</remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double DistanceSquared(Vector2 left, Vector2 right)
        {
            double deltaX = (double)left.x - right.x;
            double deltaY = (double)left.y - right.y;
            return (deltaX * deltaX) + (deltaY * deltaY);
        }

        /// <summary>
        /// Squared distance between two points, in double. The 3D half of
        /// <see cref="DistanceSquared(Vector2, Vector2)"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double DistanceSquared(Vector3 left, Vector3 right)
        {
            double deltaX = (double)left.x - right.x;
            double deltaY = (double)left.y - right.y;
            double deltaZ = (double)left.z - right.z;
            return (deltaX * deltaX) + (deltaY * deltaY) + (deltaZ * deltaZ);
        }

        /// <summary>
        /// Squared distance from a point to the nearest point of a box, in double, ignoring z.
        /// Zero when the point is inside the box.
        /// </summary>
        internal static double DistanceSquaredToBox2D(
            Vector3 minimum,
            Vector3 maximum,
            Vector2 point
        )
        {
            double deltaX = AxisDistance(minimum.x, maximum.x, point.x);
            double deltaY = AxisDistance(minimum.y, maximum.y, point.y);
            return (deltaX * deltaX) + (deltaY * deltaY);
        }

        /// <summary>
        /// Squared distance from a point to the nearest point of a box, in double. The 3D half of
        /// <see cref="DistanceSquaredToBox2D"/>.
        /// </summary>
        internal static double DistanceSquaredToBox(Vector3 minimum, Vector3 maximum, Vector3 point)
        {
            double deltaX = AxisDistance(minimum.x, maximum.x, point.x);
            double deltaY = AxisDistance(minimum.y, maximum.y, point.y);
            double deltaZ = AxisDistance(minimum.z, maximum.z, point.z);
            return (deltaX * deltaX) + (deltaY * deltaY) + (deltaZ * deltaZ);
        }

        /// <summary>
        /// Maps a world coordinate onto its cell index, saturating at the ends of the int range.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int ToCellCoordinate(float coordinate, float cellSize)
        {
            // Clamp in double before FloorToInt; out-of-range integer conversion is platform-dependent.
            double cell = Math.Floor((double)coordinate / cellSize);
            if (double.IsNaN(cell))
            {
                // NaN fails all range comparisons and must not reach the cast.
                return 0;
            }

            if (cell <= int.MinValue)
            {
                return int.MinValue;
            }

            if (int.MaxValue <= cell)
            {
                return int.MaxValue;
            }

            return (int)cell;
        }

        /// <summary>
        /// Converts a query radius into a cell radius, saturating at <see cref="MaximumCellRadius"/>.
        /// </summary>
        internal static long CellRadiusFor(float radius, float cellSize)
        {
            double cells = Math.Ceiling((double)radius / cellSize);
            if (double.IsNaN(cells) || cells <= 0d)
            {
                return 0L;
            }

            if (MaximumCellRadius <= cells)
            {
                return MaximumCellRadius;
            }

            return (long)cells;
        }

        /// <summary>
        /// Number of cells a query spans along one axis, given an inclusive cell radius.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static long SpanForRadius(long cellRadius)
        {
            return (2L * cellRadius) + 1L;
        }

        /// <summary>
        /// Number of cells an inclusive cell range spans along one axis.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static long SpanForRange(int minimumCell, int maximumCell)
        {
            return ((long)maximumCell - minimumCell) + 1L;
        }

        /// <summary>
        /// Answers whether walking every cell of a 2D query volume is cheaper than walking every
        /// occupied bucket. A dense walk costs the volume whatever the hash holds, so a huge radius
        /// has to take the bucket scan or the query never returns.
        /// </summary>
        internal static bool DenseScanIsCheaper(long spanX, long spanY, int occupiedCells)
        {
            return MultiplySaturating(spanX, spanY) <= occupiedCells;
        }

        /// <summary>
        /// Answers whether walking every cell of a 3D query volume is cheaper than walking every
        /// occupied bucket.
        /// </summary>
        internal static bool DenseScanIsCheaper(
            long spanX,
            long spanY,
            long spanZ,
            int occupiedCells
        )
        {
            return MultiplySaturating(MultiplySaturating(spanX, spanY), spanZ) <= occupiedCells;
        }

        private static float Midpoint(float minimum, float maximum)
        {
            return (float)(((double)minimum + maximum) * 0.5d);
        }

        private static void GetConservativeAxis(
            float minimum,
            float maximum,
            float minimumSize,
            out float center,
            out float extent
        )
        {
            if (float.IsInfinity(minimum) || float.IsInfinity(maximum))
            {
                center = 0f;
                extent = float.PositiveInfinity;
                return;
            }

            float midpoint = Midpoint(minimum, maximum);
            double requiredExtent = Math.Max(
                Math.Max((double)midpoint - minimum, (double)maximum - midpoint),
                (double)minimumSize * 0.5d
            );
            float conservativeExtent = (float)requiredExtent;
            if (
                conservativeExtent < requiredExtent
                || minimum < midpoint - conservativeExtent
                || midpoint + conservativeExtent < maximum
            )
            {
                conservativeExtent = BitConverter.Int32BitsToSingle(
                    BitConverter.SingleToInt32Bits(conservativeExtent) + 1
                );
            }
            center = midpoint;
            extent = conservativeExtent;
            return;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double AxisDistance(float minimum, float maximum, float coordinate)
        {
            if (coordinate < minimum)
            {
                return (double)minimum - coordinate;
            }

            if (maximum < coordinate)
            {
                return (double)coordinate - maximum;
            }

            return 0d;
        }

        private static long MultiplySaturating(long left, long right)
        {
            if (left <= 0L || right <= 0L)
            {
                return 0L;
            }

            if (long.MaxValue / left < right)
            {
                return long.MaxValue;
            }

            return left * right;
        }
    }
}
