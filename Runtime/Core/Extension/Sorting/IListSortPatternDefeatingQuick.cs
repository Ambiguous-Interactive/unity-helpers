// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Inspired by Pattern-Defeating Quicksort (pdqsort), by Orson Peters, zlib License,
// https://github.com/orlp/pdqsort. This implementation is a median-of-three introsort and does
// not reproduce upstream pattern detection. See docs/project/third-party-notices.md.
// Reference pin: https://github.com/orlp/pdqsort at commit
// b1ef26a55cdb60d236a5cb199c4234c704f46726 (pdqsort.h, zlib License). See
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
        /// Sorts the elements in the list using a pdqsort-inspired introsort with a heapsort fallback.
        /// </summary>
        /// <remarks>
        /// Implementation reference: Pattern-Defeating Quicksort by Orson Peters, https://github.com/orlp/pdqsort (zlib License).
        /// This adaptation uses median-of-three pivots and does not implement upstream pattern-breaking heuristics.
        /// PatternDefeatingQuickSort is not stable.
        /// </remarks>
        /// <typeparam name="T">The type of elements in the list.</typeparam>
        /// <typeparam name="TComparer">The type of comparer.</typeparam>
        /// <param name="list">The list to sort.</param>
        /// <param name="comparer">The comparer to use for element comparisons.</param>
        /// <remarks>
        /// <para>Null handling: Throws NullReferenceException if array is null. Comparer behavior depends on implementation.</para>
        /// <para>Thread safety: Not thread-safe. Modifies the list in place. No Unity main thread requirement.</para>
        /// <para>Performance: O(n log n) on average with protection against quadratic worst cases via heapsort fallback.</para>
        /// <para>Allocations: A list that is already a <c>T[]</c> is sorted in place; any other <see cref="IList{T}"/> is copied through one pooled buffer of the list's length and copied back.</para>
        /// <para>Edge cases: Not a stable sort - equal elements may be reordered.</para>
        /// </remarks>
        public static void PatternDefeatingQuickSort<T, TComparer>(
            this IList<T> list,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            int count = list.Count;
            if (count < 2)
            {
                return;
            }

            if (TryGetExactArray(list, out T[] array))
            {
                PatternDefeatingQuickSortCore(array.AsSpan(0, count), count, comparer);
                return;
            }

            using PooledArray<T> scratchLease = SystemArrayPool<T>.Get(count, out T[] scratch);
            list.CopyTo(scratch, 0);
            PatternDefeatingQuickSortCore(scratch.AsSpan(0, count), count, comparer);
            WriteBack(list, scratch, count);
        }

        private static void PatternDefeatingQuickSortCore<T, TComparer>(
            Span<T> array,
            int count,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            int depthLimit = 2 * BitOps.Log2(count);
            PatternDefeatingQuickSortRange(array, 0, count - 1, comparer, depthLimit);
        }

        private static void PatternDefeatingQuickSortRange<T, TComparer>(
            Span<T> array,
            int left,
            int right,
            TComparer comparer,
            int depthLimit
        )
            where TComparer : IComparer<T>
        {
            const int insertionThreshold = 16;
            while (insertionThreshold < right - left)
            {
                if (depthLimit == 0)
                {
                    HeapSortRange(array, left, right, comparer);
                    return;
                }

                int pivotIndex = SelectPivotIndex(array, left, right, comparer);
                (int pivotStart, int pivotEnd, bool swapped) = PartitionRange(
                    array,
                    left,
                    right,
                    pivotIndex,
                    comparer
                );

                if (!swapped && IsRangeSorted(array, left, right, comparer))
                {
                    return;
                }

                depthLimit--;

                int leftSize = pivotStart - left;
                int rightSize = right - pivotEnd;

                if (leftSize < rightSize)
                {
                    if (0 < leftSize)
                    {
                        PatternDefeatingQuickSortRange(
                            array,
                            left,
                            pivotStart - 1,
                            comparer,
                            depthLimit
                        );
                    }
                    left = pivotEnd + 1;
                }
                else
                {
                    if (0 < rightSize)
                    {
                        PatternDefeatingQuickSortRange(
                            array,
                            pivotEnd + 1,
                            right,
                            comparer,
                            depthLimit
                        );
                    }
                    right = pivotStart - 1;
                }
            }

            InsertionSortRange(array, left, right, comparer);
        }

        private static (int pivotStart, int pivotEnd, bool swapped) PartitionRange<T, TComparer>(
            Span<T> array,
            int left,
            int right,
            int pivotIndex,
            TComparer comparer
        )
            where TComparer : IComparer<T>
        {
            SortSwap(array, left, pivotIndex);
            T pivot = array[left];
            int i = left + 1;
            int j = right;
            bool swapped = false;

            while (i <= j)
            {
                while (i <= j && comparer.Compare(array[i], pivot) < 0)
                {
                    ++i;
                }

                while (i <= j && 0 < comparer.Compare(array[j], pivot))
                {
                    j--;
                }

                if (j < i)
                {
                    break;
                }

                if (i < j)
                {
                    SortSwap(array, i, j);
                    swapped = true;
                }

                ++i;
                j--;
            }

            int pivotPosition = j;
            SortSwap(array, left, pivotPosition);

            int pivotStart = pivotPosition;
            int pivotEnd = pivotPosition;

            while (left < pivotStart && comparer.Compare(array[pivotStart - 1], pivot) == 0)
            {
                pivotStart--;
            }

            while (pivotEnd < right && comparer.Compare(array[pivotEnd + 1], pivot) == 0)
            {
                ++pivotEnd;
            }

            return (pivotStart, pivotEnd, swapped || pivotIndex != pivotPosition);
        }
    }
}
