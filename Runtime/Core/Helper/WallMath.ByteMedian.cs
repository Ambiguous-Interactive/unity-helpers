// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;

    public static partial class WallMath
    {
        private const int ByteValueCount = byte.MaxValue + 1;

        /// <summary>Finds the median of unsorted bytes without copying or sorting them.</summary>
        /// <remarks>Null or empty input returns false and NaN.</remarks>
        public static bool TryMedian(byte[] values, out double median)
        {
            ReadOnlySpan<byte> span = values;
            return TryMedian(span, out median);
        }

        /// <summary>Finds the median of unsorted byte values without copying or sorting them.</summary>
        /// <remarks>Uses a fixed 256-bin stack histogram in O(n + 256) time. Empty input returns false and NaN.</remarks>
        public static bool TryMedian(ReadOnlySpan<byte> values, out double median)
        {
            if (values.IsEmpty)
            {
                median = double.NaN;
                return false;
            }
            Span<int> counts = stackalloc int[ByteValueCount];
            counts.Clear();
            foreach (byte value in values)
            {
                ++counts[value];
            }
            median = ByteMedianFromCounts(counts, values.Length);
            return true;
        }

        /// <summary>Finds the median of unsorted byte values without copying or sorting them.</summary>
        /// <remarks>Uses a fixed 256-bin stack histogram in O(n + 256) time and dispatches arrays and exact lists to concrete loops. Derived lists retain interface indexing. Null or empty input returns false and NaN.</remarks>
        public static bool TryMedian(IReadOnlyList<byte> values, out double median)
        {
            if (values is byte[] array)
            {
                return TryMedian(array, out median);
            }
            if (values is List<byte> list && list.GetType() == typeof(List<byte>))
            {
                return TryMedianList(list, out median);
            }
            if (values == null)
            {
                median = double.NaN;
                return false;
            }
            int count = values.Count;
            if (count <= 0)
            {
                median = double.NaN;
                return false;
            }
            Span<int> counts = stackalloc int[ByteValueCount];
            counts.Clear();
            for (int index = 0; index < count; ++index)
            {
                ++counts[values[index]];
            }
            median = ByteMedianFromCounts(counts, count);
            return true;
        }

        /// <summary>Finds the byte at a zero-based rank of a histogram, as if its samples were sorted.</summary>
        /// <param name="counts">Exactly 256 counts. Entry <c>n</c> is how often the byte <c>n</c> occurs.</param>
        /// <param name="rank">
        /// The zero-based position in ascending order. For a population of <c>n</c> samples, <c>(n - 1) / 2</c>
        /// is the lower middle value and <c>n / 2</c> is the upper one.
        /// </param>
        /// <param name="value">Receives the byte at that rank, or zero on failure.</param>
        /// <returns>
        /// <c>false</c> when there are not exactly 256 counts, any count is negative, or the rank is outside the
        /// population. An empty population has no valid rank.
        /// </returns>
        /// <remarks>
        /// Reads every count once and does not allocate. The population may be larger than
        /// <see cref="int.MaxValue"/>. For many histograms in one array, pass a 256-entry slice of it.
        /// </remarks>
        public static bool TrySelectByte(ReadOnlySpan<int> counts, long rank, out byte value)
        {
            if (counts.Length != ByteValueCount || rank < 0)
            {
                value = 0;
                return false;
            }

            long seen = 0;
            int selected = -1;
            for (int index = 0; index < ByteValueCount; ++index)
            {
                int count = counts[index];
                if (count < 0)
                {
                    value = 0;
                    return false;
                }

                seen += count;
                if (selected < 0 && rank < seen)
                {
                    selected = index;
                }
            }

            if (selected < 0)
            {
                value = 0;
                return false;
            }

            value = (byte)selected;
            return true;
        }

        private static bool TryMedianList(List<byte> values, out double median)
        {
            if (values == null || values.Count == 0)
            {
                median = double.NaN;
                return false;
            }
            int count = values.Count;
            Span<int> counts = stackalloc int[ByteValueCount];
            counts.Clear();
            foreach (byte value in values)
            {
                ++counts[value];
            }
            median = ByteMedianFromCounts(counts, count);
            return true;
        }

        private static double ByteMedianFromCounts(ReadOnlySpan<int> counts, int count)
        {
            int lowerRank = (count - 1) / 2;
            int upperRank = count / 2;
            int seen = 0;
            int lower = 0;
            for (int value = 0; value < ByteValueCount; ++value)
            {
                int next = seen + counts[value];
                if (seen <= lowerRank && lowerRank < next)
                {
                    lower = value;
                }
                if (upperRank < next)
                {
                    return (lower + value) * 0.5d;
                }
                seen = next;
            }
            return 0d;
        }
    }
}
