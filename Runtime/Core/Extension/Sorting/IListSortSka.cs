// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The algorithm in this file is Ska Sort, by Malte Skarupke,
// https://probablydance.com/2016/12/27/i-wrote-a-faster-sorting-algorithm/. This is an adaptation of
// that work; the design is the original author's. The upstream header declares the Boost Software
// License 1.0. See docs/project/third-party-notices.md.
// Reference pin: https://github.com/skarupke/ska_sort at commit
// 2c14d4bf7b667032ed28a481065f721385e33849 (ska_sort.hpp, Boost Software License 1.0). See
// scripts/reference-upstreams.json for documented deviations.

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
        /// Sorts the list using Ska Sort, a branch-friendly three-way single-pivot quicksort inspired by Skarupke’s research.
        /// </summary>
        /// <remarks>
        /// Implementation reference: Ska Sort by Malte Skarupke, https://probablydance.com/2016/12/27/i-wrote-a-faster-sorting-algorithm/.
        /// This adaptation applies three-way single-pivot partitioning with five-position median-of-five pivot selection for ranges of at least 64 elements and tail recursion elimination.
        /// </remarks>
        public static void SkaSort<T, TComparer>(this IList<T> list, TComparer comparer)
            where TComparer : IComparer<T>
        {
            int count = list.Count;
            if (count < 2)
            {
                return;
            }

            if (TryGetExactArray(list, out T[] array))
            {
                SkaSortCore(array.AsSpan(0, count), count, comparer);
                return;
            }

            using PooledArray<T> scratchLease = SystemArrayPool<T>.Get(count, out T[] scratch);
            list.CopyTo(scratch, 0);
            SkaSortCore(scratch.AsSpan(0, count), count, comparer);
            WriteBack(list, scratch, count);
        }

        private static void SkaSortCore<T, TComparer>(Span<T> array, int count, TComparer comparer)
            where TComparer : IComparer<T>
        {
            SkaSortRange(array, 0, count - 1, comparer, 2 * BitOps.Log2(count));
        }

        private static void SkaSortRange<T, TComparer>(
            Span<T> array,
            int left,
            int right,
            TComparer comparer,
            int depthLimit
        )
            where TComparer : IComparer<T>
        {
            while (left < right)
            {
                int length = right - left + 1;
                if (length <= 32)
                {
                    InsertionSortRange(array, left, right, comparer);
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSortRange(array, left, right, comparer);
                    return;
                }

                depthLimit--;
                int pivotIndex = SkaSelectPivot(array, left, right, comparer);
                T pivot = array[pivotIndex];
                (int leftEnd, int rightStart) = SkaPartition(array, left, right, pivot, comparer);

                if (leftEnd - left < right - rightStart)
                {
                    if (left < leftEnd)
                    {
                        SkaSortRange(array, left, leftEnd, comparer, depthLimit);
                    }
                    left = rightStart;
                }
                else
                {
                    if (rightStart < right)
                    {
                        SkaSortRange(array, rightStart, right, comparer, depthLimit);
                    }
                    right = leftEnd;
                }
            }
        }

        private static int SkaSelectPivot<T, TComparer>(
            Span<T> array,
            int left,
            int right,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            int length = right - left + 1;
            if (length < 64)
            {
                return SelectPivotIndex(array, left, right, comparer);
            }

            int step = length / 4;
            int a = left;
            int b = left + step;
            int c = left + (step << 1);
            int d = left + step * 3;
            int e = right;
            return MedianOfFiveIndices(array, a, b, c, d, e, comparer);
        }

        private static (int leftEnd, int rightStart) SkaPartition<T, TComparer>(
            Span<T> array,
            int left,
            int right,
            T pivot,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            int lt = left;
            int i = left;
            int gt = right;

            while (i <= gt)
            {
                int compare = comparer.Compare(array[i], pivot);
                if (compare < 0)
                {
                    SortSwap(array, i, lt);
                    ++lt;
                    ++i;
                }
                else if (0 < compare)
                {
                    SortSwap(array, i, gt);
                    gt--;
                }
                else
                {
                    ++i;
                }
            }

            return (lt - 1, gt + 1);
        }
    }
}
