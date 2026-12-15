// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The algorithm in this file is inspired by greeNsort, by Jens Oehlschlägel,
// https://www.greensort.org. The local stable top-down mergesort with ordered prefix/suffix
// trimming is an independent implementation of symmetric adaptivity, not a port of a specific
// greeNsort algorithm. The greeNsort R package's C reference code is BSD-3-Clause
// (https://github.com/greeNsort/greeNsort.R). See docs/project/third-party-notices.md.
// Upstream status: published; no single matching upstream source file is pinned. See
// scripts/reference-upstreams.json.

// ReSharper disable once CheckNamespace
namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using Utils;

    public static partial class IListExtensions
    {
        /// <summary>
        /// Sorts the list using GreenSort, a stable symmetric mergesort that trims already ordered prefixes and suffixes.
        /// </summary>
        /// <remarks>
        /// Implementation reference: greeNsort (Jens Oehlschlägel) — https://www.greensort.org.
        /// This adaptation uses symmetric trimming before merging halves to reduce data movement.
        /// </remarks>
        public static void GreenSort<T, TComparer>(this IList<T> list, TComparer comparer)
            where TComparer : IComparer<T>
        {
            int count = list.Count;
            if (count < 2)
            {
                return;
            }

            if (TryGetExactArray(list, out T[] array))
            {
                GreenSortCore(array.AsSpan(0, count), count, comparer);
                return;
            }

            using PooledArray<T> scratchLease = SystemArrayPool<T>.Get(count, out T[] scratch);
            list.CopyTo(scratch, 0);
            GreenSortCore(scratch.AsSpan(0, count), count, comparer);
            WriteBack(list, scratch, count);
        }

        private static void GreenSortCore<T, TComparer>(
            Span<T> array,
            int count,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            using PooledArray<T> bufferLease = SystemArrayPool<T>.Get(
                Math.Max(count / 2 + 1, 64),
                out T[] buffer
            );
            GreenSortRange(array, buffer, 0, count - 1, comparer);
        }

        private static void GreenSortRange<T, TComparer>(
            Span<T> array,
            Span<T> buffer,
            int left,
            int right,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            if (right <= left)
            {
                return;
            }

            int length = right - left + 1;
            if (length <= 32)
            {
                InsertionSortRange(array, left, right, comparer);
                return;
            }

            int mid = left + ((right - left) >> 1);
            GreenSortRange(array, buffer, left, mid, comparer);
            GreenSortRange(array, buffer, mid + 1, right, comparer);
            GreenSymmetricMerge(array, buffer, left, mid, right, comparer);
        }

        private static void GreenSymmetricMerge<T, TComparer>(
            Span<T> array,
            Span<T> buffer,
            int left,
            int mid,
            int right,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            if (comparer.Compare(array[mid], array[mid + 1]) <= 0)
            {
                return;
            }

            int leftTrim = left;
            while (leftTrim <= mid && comparer.Compare(array[leftTrim], array[mid + 1]) <= 0)
            {
                ++leftTrim;
            }

            int rightTrim = right;
            while (mid + 1 <= rightTrim && comparer.Compare(array[mid], array[rightTrim]) <= 0)
            {
                rightTrim--;
            }

            if (mid < leftTrim || rightTrim < mid + 1)
            {
                return;
            }

            MergeRuns(
                array,
                buffer,
                leftTrim,
                mid - leftTrim + 1,
                mid + 1,
                rightTrim - mid,
                comparer
            );
        }
    }
}
