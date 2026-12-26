// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Math
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Math;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class FilledCellOutlineTests
    {
        private static bool TryTrace(List<FastVector3Int> cells, out List<FastVector3Int> outline)
        {
            outline = new List<FastVector3Int>();
            return FilledCellOutline.TryTrace(cells, outline);
        }

        [Test]
        public void CellsAtOppositeIntegerLimitsAreNotNeighbors([Values] bool isVertical)
        {
            Assert.IsFalse(TryTrace(Block(int.MinValue, 1, int.MaxValue, 1), out _));
            Assert.IsFalse(TryTrace(Block(int.MinValue, 2, int.MaxValue, 2), out _));

            List<FastVector3Int> Block(int first, int firstWidth, int second, int secondWidth)
            {
                List<FastVector3Int> cells = new();
                for (int step = 0; step < 2; ++step)
                {
                    for (int width = 0; width < firstWidth; ++width)
                    {
                        cells.Add(Cell(first + width, step));
                    }

                    for (int width = 0; width < secondWidth; ++width)
                    {
                        cells.Add(Cell(second - width, step));
                    }
                }

                return cells;
            }

            FastVector3Int Cell(int along, int across)
            {
                return isVertical ? new(across, along, 0) : new(along, across, 0);
            }
        }

        [TestCase(int.MinValue, int.MinValue)]
        [TestCase(int.MaxValue - 1, int.MaxValue - 1)]
        [TestCase(int.MinValue, int.MaxValue - 1)]
        [TestCase(0, 0)]
        public void AdjacentCellsBesideAnIntegerLimitStayConnected(int x, int y)
        {
            List<FastVector3Int> square = new()
            {
                new(x, y, 0),
                new(x + 1, y, 0),
                new(x, y + 1, 0),
                new(x + 1, y + 1, 0),
            };

            Assert.IsTrue(TryTrace(square, out List<FastVector3Int> outline));
            CollectionAssert.AreEqual(
                new FastVector3Int[]
                {
                    new(x, y, 0),
                    new(x + 1, y, 0),
                    new(x + 1, y + 1, 0),
                    new(x, y + 1, 0),
                },
                outline
            );
            square.RemoveRange(2, 2);
            Assert.IsTrue(TryTrace(square, out outline));
            CollectionAssert.AreEqual(square, outline);
        }
    }
}
