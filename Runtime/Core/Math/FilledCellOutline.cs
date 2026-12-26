// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Traces the outline of grid cells that form one filled area without holes.
    /// </summary>
    internal static class FilledCellOutline
    {
        private const int DirectionCount = 4;
        private const int South = 3;

        /* The strategies start the hull of so few cells at the leftmost cell. */
        private const int LargestAreaFromTheLeft = 4;

        /// <summary>
        /// Attempts to trace the outline counterclockwise, from the lowest cell and then the leftmost one. An area
        /// of up to four cells starts at the leftmost cell and then the lowest one.
        /// </summary>
        /// <param name="points">The cells. Only the first one of each x and y counts.</param>
        /// <param name="outline">Receives each cell on the outline once, or cells without meaning on failure.</param>
        /// <returns>
        /// <c>true</c> when the cells are connected through their sides, enclose no empty cell and have an
        /// outline that does not touch itself. A straight row of cells gives its two ends.
        /// </returns>
        internal static bool TryTrace(List<FastVector3Int> points, List<FastVector3Int> outline)
        {
            outline.Clear();
            if (!CanBeOneArea(points))
            {
                return false;
            }

            using PooledResource<Dictionary<FastVector3Int, FastVector3Int>> cellsResource =
                DictionaryBuffer<FastVector3Int, FastVector3Int>.Dictionary.Get(
                    out Dictionary<FastVector3Int, FastVector3Int> cells
                );
            foreach (FastVector3Int point in points)
            {
                _ = cells.TryAdd(new FastVector3Int(point.x, point.y, 0), point);
            }

            if (!IsOneFilledArea(cells, out FastVector3Int start))
            {
                return false;
            }

            int stepsAlongRow = cells.Count - 1;
            FastVector3Int rowEnd = new(start.x + stepsAlongRow, start.y, 0);
            FastVector3Int columnEnd = new(start.x, start.y + stepsAlongRow, 0);
            if (0 < stepsAlongRow && (cells.ContainsKey(rowEnd) || cells.ContainsKey(columnEnd)))
            {
                outline.Add(start);
                outline.Add(cells.ContainsKey(rowEnd) ? rowEnd : columnEnd);
                RestorePoints(cells, outline);
                return true;
            }

            TraceSides(cells, start, outline);
            if (!TryVisitEachCellOnce(outline))
            {
                return false;
            }

            LeaveOutSurroundedCells(cells, outline);
            RestorePoints(cells, outline);
            return 3 <= outline.Count;
        }

        /*
           The smallest area that reaches from one side of its extent to the other is an L, so scattered cells need
           no lookup. A larger extent also covers the steps that wrap around, which only reach a cell when there are
           cells at both integer limits.
        */
        private static bool CanBeOneArea(List<FastVector3Int> points)
        {
            int left = int.MaxValue;
            int right = int.MinValue;
            int bottom = int.MaxValue;
            int top = int.MinValue;
            foreach (FastVector3Int point in points)
            {
                left = Math.Min(left, point.x);
                right = Math.Max(right, point.x);
                bottom = Math.Min(bottom, point.y);
                top = Math.Max(top, point.y);
            }

            return (long)right - left + top - bottom < points.Count;
        }

        /* The trace works on flat cells. The result has the z of the points. */
        private static void RestorePoints(
            Dictionary<FastVector3Int, FastVector3Int> cells,
            List<FastVector3Int> outline
        )
        {
            int outlineCount = outline.Count;
            for (int i = 0; i < outlineCount; ++i)
            {
                if (cells.TryGetValue(outline[i], out FastVector3Int point))
                {
                    outline[i] = point;
                }
            }
        }

        private static FastVector3Int Step(FastVector3Int cell, int direction)
        {
            return direction switch
            {
                0 => new FastVector3Int(cell.x + 1, cell.y, 0),
                1 => new FastVector3Int(cell.x, cell.y + 1, 0),
                2 => new FastVector3Int(cell.x - 1, cell.y, 0),
                _ => new FastVector3Int(cell.x, cell.y - 1, 0),
            };
        }

        private static bool IsOneFilledArea(
            Dictionary<FastVector3Int, FastVector3Int> cells,
            out FastVector3Int start
        )
        {
            FastVector3Int startCell = default;
            bool hasStart = false;
            int cellCount = cells.Count;
            bool startsFromTheLeft = cellCount <= LargestAreaFromTheLeft;
            /* Cells minus sides plus full 2x2 squares is the number of areas minus the number of holes. */
            long areasMinusHoles = cellCount;
            foreach (FastVector3Int cell in cells.Keys)
            {
                bool isEarlier = startsFromTheLeft
                    ? cell.x < startCell.x || (cell.x == startCell.x && cell.y < startCell.y)
                    : cell.y < startCell.y || (cell.y == startCell.y && cell.x < startCell.x);
                if (!hasStart || isEarlier)
                {
                    startCell = cell;
                    hasStart = true;
                }

                FastVector3Int right = Step(cell, 0);
                bool hasRight = cells.ContainsKey(right);
                bool hasUpper = cells.ContainsKey(Step(cell, 1));
                areasMinusHoles -= hasRight ? 1 : 0;
                areasMinusHoles -= hasUpper ? 1 : 0;
                areasMinusHoles +=
                    hasRight && hasUpper && cells.ContainsKey(Step(right, 1)) ? 1 : 0;
            }

            if (areasMinusHoles != 1)
            {
                start = default;
                return false;
            }

            using PooledResource<HashSet<FastVector3Int>> reachedResource =
                Buffers<FastVector3Int>.HashSet.Get(out HashSet<FastVector3Int> reached);
            using PooledResource<Queue<FastVector3Int>> pendingResource =
                Buffers<FastVector3Int>.Queue.Get(out Queue<FastVector3Int> pending);
            _ = reached.Add(startCell);
            pending.Enqueue(startCell);
            while (pending.TryDequeue(out FastVector3Int cell))
            {
                for (int direction = 0; direction < DirectionCount; ++direction)
                {
                    FastVector3Int neighbor = Step(cell, direction);
                    if (cells.ContainsKey(neighbor) && reached.Add(neighbor))
                    {
                        pending.Enqueue(neighbor);
                    }
                }
            }

            start = startCell;
            return reached.Count == cellCount;
        }

        /* Walks along the sides with the outside on the right, so narrow parts are visited on both sides. */
        private static void TraceSides(
            Dictionary<FastVector3Int, FastVector3Int> cells,
            FastVector3Int start,
            List<FastVector3Int> outline
        )
        {
            if (cells.Count < 2)
            {
                return;
            }

            int firstDirection = FindNextDirection(start, South);
            FastVector3Int current = start;
            int direction = firstDirection;
            do
            {
                outline.Add(current);
                current = Step(current, direction);
                direction = FindNextDirection(current, direction);
            } while (current != start || direction != firstDirection);

            int FindNextDirection(FastVector3Int cell, int arrivedInDirection)
            {
                int next = arrivedInDirection + South;
                while (!cells.ContainsKey(Step(cell, next % DirectionCount)))
                {
                    ++next;
                }

                return next % DirectionCount;
            }
        }

        /*
           A cell that the walk visits more than once can be left out where the outline bends inwards, because the
           shortcut then runs through empty cells. A shortcut must not touch another part of the outline.
        */
        private static bool TryVisitEachCellOnce(List<FastVector3Int> outline)
        {
            using PooledResource<Dictionary<FastVector3Int, int>> visitsResource = DictionaryBuffer<
                FastVector3Int,
                int
            >.Dictionary.Get(out Dictionary<FastVector3Int, int> visits);
            int extraVisits = 0;
            foreach (FastVector3Int cell in outline)
            {
                int seen = visits.GetValueOrDefault(cell);
                visits[cell] = seen + 1;
                extraVisits += seen == 0 ? 0 : 1;
            }

            bool isShortened = true;
            while (0 < extraVisits && isShortened)
            {
                isShortened = false;
                int index = 0;
                while (index < outline.Count && 0 < extraVisits)
                {
                    FastVector3Int cell = outline[index];
                    if (
                        visits.TryGetValue(cell, out int count)
                        && 1 < count
                        && CanLeaveOut(outline, index)
                    )
                    {
                        outline.RemoveAt(index);
                        visits[cell] = count - 1;
                        --extraVisits;
                        isShortened = true;
                    }
                    else
                    {
                        ++index;
                    }
                }
            }

            return extraVisits == 0;
        }

        /* A cell with cells on all four sides is inside of the area, unless it is the corner of one inner bend. */
        private static void LeaveOutSurroundedCells(
            Dictionary<FastVector3Int, FastVector3Int> cells,
            List<FastVector3Int> outline
        )
        {
            int index = 0;
            while (index < outline.Count)
            {
                if (IsSurrounded(outline[index]) && CanLeaveOut(outline, index))
                {
                    outline.RemoveAt(index);
                }
                else
                {
                    ++index;
                }
            }

            bool IsSurrounded(FastVector3Int cell)
            {
                int emptyDiagonals = 0;
                for (int direction = 0; direction < DirectionCount; ++direction)
                {
                    FastVector3Int side = Step(cell, direction);
                    if (!cells.ContainsKey(side))
                    {
                        return false;
                    }

                    FastVector3Int diagonal = Step(side, (direction + 1) % DirectionCount);
                    emptyDiagonals += cells.ContainsKey(diagonal) ? 0 : 1;
                }

                return 1 < emptyDiagonals;
            }
        }

        private static bool CanLeaveOut(List<FastVector3Int> outline, int index)
        {
            int outlineCount = outline.Count;
            FastVector3Int cell = outline[index];
            FastVector3Int previous = outline[index == 0 ? outlineCount - 1 : index - 1];
            FastVector3Int next = outline[index == outlineCount - 1 ? 0 : index + 1];
            if (0 <= Cross(previous, cell, next))
            {
                return false;
            }

            foreach (FastVector3Int other in outline)
            {
                if (
                    Cross(previous, cell, other) < 0
                    && Cross(cell, next, other) < 0
                    && Cross(next, previous, other) <= 0
                )
                {
                    return false;
                }
            }

            return true;
        }

        private static long Cross(FastVector3Int from, FastVector3Int to, FastVector3Int point)
        {
            long toX = (long)to.x - from.x;
            long toY = (long)to.y - from.y;
            long pointX = (long)point.x - from.x;
            long pointY = (long)point.y - from.y;
            return toX * pointY - toY * pointX;
        }
    }
}
