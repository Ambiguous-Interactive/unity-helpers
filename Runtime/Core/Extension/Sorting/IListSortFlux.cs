// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The algorithm in this file is Fluxsort (scandum fluxsort.h by Igor van den Hoven, MIT
// License), vendored in the sort-research-rs project by Lukas Bergdoll (Voultapher) and
// Orson Peters, Apache License 2.0, https://github.com/Voultapher/sort-research-rs. This is an adaptation of that work; the design is
// the original authors'. See docs/project/third-party-notices.md.
// Reference pin: scandum fluxsort.c (included by fluxsort.h) vendored in
// sort-research-rs at commit 8d3eae46244e527554a302dce8358966d1cf7f22
// (Igor van den Hoven, MIT License); the drift check hashes fluxsort.c.
// Local dual-pivot partition follows Yaroslavskiy's description (threshold 27).

// ReSharper disable once CheckNamespace
namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using Utils;
    using WallstopStudios.UnityHelpers.Core.Helper;

    public static partial class IListExtensions
    {
        /// <summary>
        /// Sorts the list using FluxSort, an unstable dual-pivot quicksort with adaptive pair partitioning.
        /// </summary>
        /// <remarks>
        /// Implementation reference: Fluxsort / Fluxsort2 (Voultapher), https://github.com/Voultapher/sort-research-rs.
        /// </remarks>
        public static void FluxSort<T, TComparer>(this IList<T> list, TComparer comparer)
            where TComparer : IComparer<T>
        {
            int count = list.Count;
            if (count < 2)
            {
                return;
            }

            if (TryGetExactArray(list, out T[] array))
            {
                FluxSortCore(array.AsSpan(0, count), count, comparer);
                return;
            }

            using PooledArray<T> scratchLease = SystemArrayPool<T>.Get(count, out T[] scratch);
            list.CopyTo(scratch, 0);
            FluxSortCore(scratch.AsSpan(0, count), count, comparer);
            WriteBack(list, scratch, count);
        }

        private static void FluxSortCore<T, TComparer>(Span<T> array, int count, TComparer comparer)
            where TComparer : IComparer<T>
        {
            DualPivotQuickSort(array, 0, count - 1, comparer, 2 * BitOps.Log2(count));
        }

        /// <summary>
        /// Dual-pivot quicksort helper, implemented from Vladimir Yaroslavskiy's published description
        /// of the scheme rather than from any particular implementation of it.
        /// </summary>
        /// <remarks>
        /// Written against <c>T[]</c> with an insertion sort threshold to avoid excess recursion.
        /// </remarks>
        private static void DualPivotQuickSort<T, TComparer>(
            Span<T> array,
            int left,
            int right,
            TComparer comparer,
            int depthLimit
        )
            where TComparer : IComparer<T>
        {
            const int insertionThreshold = 27;
            if (right - left < insertionThreshold)
            {
                InsertionSortRange(array, left, right, comparer);
                return;
            }

            // Bound recursion so pathological partitions cannot overflow the player stack.
            if (depthLimit == 0)
            {
                HeapSortRange(array, left, right, comparer);
                return;
            }

            depthLimit--;

            int third = (right - left) / 3;
            int m1 = left + third;
            int m2 = right - third;
            if (m1 <= left)
            {
                m1 = left + 1;
            }
            if (right <= m2)
            {
                m2 = right - 1;
            }

            if (0 < comparer.Compare(array[m1], array[m2]))
            {
                SortSwap(array, m1, m2);
            }

            SortSwap(array, left, m1);
            SortSwap(array, right, m2);

            T pivot1 = array[left];
            T pivot2 = array[right];
            if (0 < comparer.Compare(pivot1, pivot2))
            {
                (pivot1, pivot2) = (pivot2, pivot1);
                array[left] = pivot1;
                array[right] = pivot2;
            }

            int lt = left + 1;
            int gt = right - 1;
            int i = lt;

            while (i <= gt)
            {
                if (comparer.Compare(array[i], pivot1) < 0)
                {
                    SortSwap(array, i, lt);
                    ++lt;
                }
                else if (0 < comparer.Compare(array[i], pivot2))
                {
                    while (i < gt && 0 < comparer.Compare(array[gt], pivot2))
                    {
                        gt--;
                    }
                    SortSwap(array, i, gt);
                    gt--;
                    if (comparer.Compare(array[i], pivot1) < 0)
                    {
                        SortSwap(array, i, lt);
                        ++lt;
                    }
                }
                ++i;
            }

            lt--;
            ++gt;
            SortSwap(array, left, lt);
            SortSwap(array, right, gt);

            DualPivotQuickSort(array, left, lt - 1, comparer, depthLimit);
            // An equal-pivot middle band is already sorted; recursing into it creates quadratic work and linear depth.
            if (comparer.Compare(pivot1, pivot2) != 0)
            {
                DualPivotQuickSort(array, lt + 1, gt - 1, comparer, depthLimit);
            }

            DualPivotQuickSort(array, gt + 1, right, comparer, depthLimit);
        }
    }
}
