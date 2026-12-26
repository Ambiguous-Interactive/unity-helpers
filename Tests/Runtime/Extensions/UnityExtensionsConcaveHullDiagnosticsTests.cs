// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Random;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class UnityExtensionsConcaveHullDiagnosticsTests : GridTestBase
    {
        [Test]
        public void IsPositionInsideVector2DetectsInteriorAndExterior()
        {
            List<Vector2> squareHull = new()
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 4f),
                new Vector2(4f, 4f),
                new Vector2(4f, 0f),
            };

            Assert.IsTrue(
                UnityExtensions.IsPositionInside(squareHull, new Vector2(1f, 1f)),
                "Point inside the square should be detected as inside."
            );
            Assert.IsFalse(
                UnityExtensions.IsPositionInside(squareHull, new Vector2(5f, 1f)),
                "Point outside the square should be reported as outside."
            );
        }

        [Test]
        public void IsPositionInsideGridUsesGridCoordinates()
        {
            Grid grid = CreateGrid(out GameObject owner);
            Track(owner);

            List<FastVector3Int> squareHull = new()
            {
                new FastVector3Int(0, 0, 0),
                new FastVector3Int(0, 4, 0),
                new FastVector3Int(4, 4, 0),
                new FastVector3Int(4, 0, 0),
            };

            Assert.IsTrue(
                UnityExtensions.IsPositionInside(squareHull, new FastVector3Int(1, 1, 0), grid),
                "Grid-based helper should treat interior cells as inside the hull."
            );
            Assert.IsFalse(
                UnityExtensions.IsPositionInside(squareHull, new FastVector3Int(6, 1, 0), grid),
                "Grid-based helper should reject cells outside the hull bounds."
            );
        }

        [Test]
        public void IsPositionInsideKeepsTheFractionOfACornerHeight()
        {
            List<Vector2> rectangle = new()
            {
                new Vector2(0f, 0.9f),
                new Vector2(4f, 0.9f),
                new Vector2(4f, 2.9f),
                new Vector2(0f, 2.9f),
            };

            Assert.IsFalse(UnityExtensions.IsPositionInside(rectangle, new Vector2(2f, 0.5f)));
            Assert.IsTrue(UnityExtensions.IsPositionInside(rectangle, new Vector2(2f, 1f)));
            Assert.IsTrue(UnityExtensions.IsPositionInside(rectangle, new Vector2(2f, 2.8f)));
            Assert.IsFalse(UnityExtensions.IsPositionInside(rectangle, new Vector2(2f, 3f)));
        }

        [Test]
        public void IsPositionInsideMatchesAWholeNumberReference([Values(true, false)] bool useGrid)
        {
            Grid grid = CreateGrid(out GameObject _);
            grid.cellSize = new Vector3(0.25f, 0.25f, 1f);
            PcgRandom random = new(1692);
            int checkedPositions = 0;
            for (int round = 0; round < 2_000; ++round)
            {
                List<FastVector3Int> polygon = new();
                int cornerCount = random.Next(3, 8);
                for (int i = 0; i < cornerCount; ++i)
                {
                    polygon.Add(new FastVector3Int(random.Next(-20, 20), random.Next(-20, 20), 0));
                }

                // The reference looks to the right, the tested code looks up.
                FastVector3Int cell = new(random.Next(-20, 20), random.Next(-20, 20), 0);
                bool isOnEdge = false;
                bool expected = false;
                for (int i = 0; i < cornerCount; ++i)
                {
                    FastVector3Int from = polygon[i];
                    FastVector3Int to = polygon[(i + 1) % cornerCount];
                    int cross =
                        (to.x - from.x) * (cell.y - from.y) - (to.y - from.y) * (cell.x - from.x);
                    bool isOnThisEdge =
                        cross == 0
                        && Mathf.Min(from.x, to.x) <= cell.x
                        && cell.x <= Mathf.Max(from.x, to.x)
                        && Mathf.Min(from.y, to.y) <= cell.y
                        && cell.y <= Mathf.Max(from.y, to.y);
                    isOnEdge = isOnEdge || isOnThisEdge;
                    if (from.y <= cell.y != to.y <= cell.y)
                    {
                        expected = expected != ((from.y < to.y) == (0 < cross));
                    }
                }

                if (isOnEdge)
                {
                    continue;
                }

                bool actual = useGrid
                    ? UnityExtensions.IsPositionInside(polygon, cell, grid)
                    : UnityExtensions.IsPositionInside(
                        polygon.ConvertAll(corner => new Vector2(corner.x, corner.y) * 0.25f),
                        new Vector2(cell.x, cell.y) * 0.25f
                    );
                Assert.AreEqual(
                    expected,
                    actual,
                    $"round {round}: {cell} in {string.Join(" ", polygon)}"
                );
                ++checkedPositions;
            }

            Assert.Less(1_000, checkedPositions);
        }
    }
}
