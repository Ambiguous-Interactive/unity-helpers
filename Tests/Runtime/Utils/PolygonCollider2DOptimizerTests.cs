// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class PolygonCollider2DOptimizerTests : CommonTestBase
    {
        private static readonly Vector2[] DetailedSquare =
        {
            new(0, 0),
            new(1, 0.01f),
            new(2, 0),
            new(2, 2),
            new(0, 2),
        };

        private static readonly Vector2[] Square = { new(0, 0), new(2, 0), new(2, 2), new(0, 2) };

        private static void Refresh(PolygonCollider2DOptimizer optimizer, double tolerance)
        {
            optimizer.tolerance = tolerance;
            optimizer.Refresh();
        }

        private static void AssertPath(PolygonCollider2D collider, int index, Vector2[] expected)
        {
            CollectionAssert.AreEqual(expected, collider.GetPath(index));
        }

        [UnityTest]
        public IEnumerator SimplifiesAndResetsPaths()
        {
            GameObject go = Track(
                new GameObject(
                    "Poly",
                    typeof(PolygonCollider2D),
                    typeof(PolygonCollider2DOptimizer)
                )
            );
            PolygonCollider2D collider = go.GetComponent<PolygonCollider2D>();
            PolygonCollider2DOptimizer optimizer = go.GetComponent<PolygonCollider2DOptimizer>();

            List<Vector2> path = new()
            {
                new(0, 0),
                new(1, 0),
                new(2, 0),
                new(2, 1),
                new(0, 1),
                new(0, 0),
            };
            collider.SetPath(0, path.ToArray());

            optimizer.tolerance = 0.5;
            optimizer.Refresh();
            yield return null;

            int simplifiedCount = collider.GetPath(0).Length;
            Assert.Less(simplifiedCount, path.Count);

            optimizer.tolerance = 0;
            optimizer.Refresh();
            yield return null;

            int resetCount = collider.GetPath(0).Length;
            Assert.AreEqual(path.Count, resetCount);
        }

        [Test]
        public void LaterEditReplacesTheStoredPaths()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);
            AssertPath(collider, 0, Square);

            Vector2[] triangle = { new(0, 0), new(5, 0), new(5, 5) };
            collider.SetPath(0, triangle);
            Refresh(optimizer, 0.1);
            AssertPath(collider, 0, triangle);

            Refresh(optimizer, 0);
            AssertPath(collider, 0, triangle);
        }

        [Test]
        public void LaterEditIsSimplifiedWithAToleranceChangedAtTheSameTime()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);

            Vector2[] edited = { new(0, 0), new(4, 0.2f), new(8, 0), new(8, 8) };
            collider.SetPath(0, edited);
            Refresh(optimizer, 0.5);
            AssertPath(collider, 0, new Vector2[] { new(0, 0), new(8, 0), new(8, 8) });

            Refresh(optimizer, 0.1);
            AssertPath(collider, 0, edited);
        }

        [Test]
        public void SmallerToleranceBringsBackDetailOfAnUneditedCollider()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);

            Refresh(optimizer, 0.1);
            Refresh(optimizer, 0.1);
            AssertPath(collider, 0, Square);
            Refresh(optimizer, 0.001);
            AssertPath(collider, 0, DetailedSquare);
            Refresh(optimizer, 0.1);
            AssertPath(collider, 0, Square);
            Refresh(optimizer, 0);
            AssertPath(collider, 0, DetailedSquare);
        }

        [Test]
        public void DeletedPointStaysDeleted()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);

            Vector2[] remaining = { Square[0], Square[1], Square[2] };
            collider.SetPath(0, remaining);
            Refresh(optimizer, 0.1);
            AssertPath(collider, 0, remaining);
            Refresh(optimizer, 0);
            AssertPath(collider, 0, remaining);
        }

        [Test]
        public void AddedAndRemovedPathsAreKept()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);

            Vector2[] hole = { new(0.5f, 0.5f), new(1, 0.5f), new(1, 1) };
            collider.pathCount = 2;
            collider.SetPath(1, hole);
            Refresh(optimizer, 0.1);
            Assert.AreEqual(2, collider.pathCount);
            AssertPath(collider, 0, Square);
            AssertPath(collider, 1, hole);

            collider.pathCount = 1;
            Refresh(optimizer, 0.1);
            Assert.AreEqual(1, collider.pathCount);
            AssertPath(collider, 0, Square);

            collider.pathCount = 0;
            Refresh(optimizer, 0.1);
            Assert.AreEqual(0, collider.pathCount);
        }

        [Test]
        public void UneditedPathsKeepTheirDetail()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            Vector2[] triangle = { new(0, 0), new(5, 0), new(5, 5) };
            Vector2[] other = { new(10, 0), new(11, 0.01f), new(12, 0), new(12, 2) };
            collider.pathCount = 2;
            collider.SetPath(0, other);
            collider.SetPath(1, DetailedSquare);
            Refresh(optimizer, 0.1);
            AssertPath(collider, 1, Square);

            collider.SetPath(0, triangle);
            Refresh(optimizer, 0.1);
            Refresh(optimizer, 0);
            AssertPath(collider, 0, triangle);
            AssertPath(collider, 1, DetailedSquare);

            Refresh(optimizer, 0.1);
            collider.pathCount = 1;
            collider.SetPath(0, Square);
            Refresh(optimizer, 0);
            Assert.AreEqual(1, collider.pathCount);
            AssertPath(collider, 0, DetailedSquare);
        }

        [Test]
        public void MovedPathKeepsItsDetailWhenAnotherPathIsAdded()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            Vector2[] triangle = { new(0, 0), new(5, 0), new(5, 5) };
            Vector2[] other = { new(10, 0), new(11, 0.01f), new(12, 0), new(12, 2) };
            collider.pathCount = 2;
            collider.SetPath(0, other);
            collider.SetPath(1, DetailedSquare);
            Refresh(optimizer, 0.1);

            collider.SetPath(0, Square);
            collider.SetPath(1, triangle);
            Refresh(optimizer, 0);
            AssertPath(collider, 0, DetailedSquare);
            AssertPath(collider, 1, triangle);
        }

        [Test]
        public void EditThatDrawsTheResultOfAnotherPathIsKept()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.pathCount = 2;
            collider.SetPath(0, new Vector2[] { new(0, 0), new(5, 0), new(5, 5) });
            collider.SetPath(1, DetailedSquare);
            Refresh(optimizer, 0.1);

            collider.SetPath(0, Square);
            Refresh(optimizer, 0);
            AssertPath(collider, 0, Square);
            AssertPath(collider, 1, DetailedSquare);
        }

        [Test]
        public void EditThatDrawsAnEarlierResultAgainIsKept()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);
            collider.SetPath(0, new Vector2[] { new(0, 0), new(5, 0), new(5, 5) });
            Refresh(optimizer, 0.1);

            collider.SetPath(0, Square);
            Refresh(optimizer, 0.1);
            Refresh(optimizer, 0);
            AssertPath(collider, 0, Square);
        }

        [Test]
        public void PathsStoredByAnOlderVersionStayUsable()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);

            PolygonCollider2D copy = CopyFromOlderVersion(collider);
            PolygonCollider2DOptimizer copyOptimizer =
                copy.GetComponent<PolygonCollider2DOptimizer>();
            Refresh(copyOptimizer, 0.1);
            AssertPath(copy, 0, Square);
            Refresh(copyOptimizer, 0.001);
            AssertPath(copy, 0, DetailedSquare);
        }

        [Test]
        public void EditOfAColliderFromAnOlderVersionIsKept()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);

            PolygonCollider2D copy = CopyFromOlderVersion(collider);
            Vector2[] moved = { new(0, 0), new(2, 0), new(3, 3), new(0, 2) };
            copy.SetPath(0, moved);
            Refresh(copy.GetComponent<PolygonCollider2DOptimizer>(), 0.1);
            AssertPath(copy, 0, moved);
        }

        [Test]
        public void EditedCopyDoesNotChangeItsSource()
        {
            PolygonCollider2D collider = CreateCollider(out PolygonCollider2DOptimizer optimizer);
            collider.SetPath(0, DetailedSquare);
            Refresh(optimizer, 0.1);

            PolygonCollider2D copy = Track(Object.Instantiate(collider.gameObject))
                .GetComponent<PolygonCollider2D>();
            PolygonCollider2DOptimizer copyOptimizer =
                copy.GetComponent<PolygonCollider2DOptimizer>();
            Vector2[] triangle = { new(0, 0), new(5, 0), new(5, 5) };
            copy.SetPath(0, triangle);
            Refresh(copyOptimizer, 0.1);
            AssertPath(copy, 0, triangle);

            Refresh(optimizer, 0);
            AssertPath(collider, 0, DetailedSquare);
            Refresh(copyOptimizer, 0);
            AssertPath(copy, 0, triangle);
        }

        private PolygonCollider2D CreateCollider(out PolygonCollider2DOptimizer optimizer)
        {
            GameObject gameObject = Track(
                new GameObject("Optimized collider", typeof(PolygonCollider2D))
            );
            optimizer = gameObject.AddComponent<PolygonCollider2DOptimizer>();
            return gameObject.GetComponent<PolygonCollider2D>();
        }

        private PolygonCollider2D CopyFromOlderVersion(PolygonCollider2D collider)
        {
            GameObject copy = Track(Object.Instantiate(collider.gameObject));
            PolygonCollider2DOptimizer optimizer = copy.GetComponent<PolygonCollider2DOptimizer>();
            optimizer._appliedPaths.Clear();
            foreach (PolygonColliderPath path in optimizer._originalPaths)
            {
                path.points.Add(path.points[0]);
            }

            return copy.GetComponent<PolygonCollider2D>();
        }
    }
}
