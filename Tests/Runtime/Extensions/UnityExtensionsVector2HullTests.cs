// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR || UNITY_INCLUDE_TESTS || WALLSTOP_CONCAVE_HULL_STATS
#define ENABLE_CONCAVE_HULL_STATS
#endif

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class UnityExtensionsVector2HullTests : CommonTestBase
    {
        private static IEnumerable<TestCaseData> Vector2AxisCornerCases()
        {
            yield return new TestCaseData(
                "Vector2Staircase",
                CreateVector2List((0, 0), (0, 3), (1, 3), (1, 2), (2, 2), (2, 1), (3, 1), (3, 0)),
                4,
                8,
                200f,
                new[] { new Vector2(1, 2), new Vector2(2, 1) }
            ).SetName("ConcaveHullVector2PreservesStaircaseCorners");

            yield return new TestCaseData(
                "Vector2Horseshoe",
                CreateVector2List((0, 0), (0, 5), (1, 5), (1, 1), (4, 1), (4, 5), (5, 5), (5, 0)),
                5,
                8,
                200f,
                new[] { new Vector2(1, 1), new Vector2(4, 1) }
            ).SetName("ConcaveHullVector2PreservesHorseshoeCorners");

            yield return new TestCaseData(
                "Vector2StraightFallback",
                CreateVector2List(
                    (0, 0),
                    (0, 5),
                    (5, 5),
                    (5, 0),
                    (1, 5),
                    (4, 5),
                    (4, 0),
                    (1, 0),
                    (5, 1),
                    (0, 1),
                    (1, 1),
                    (4, 1)
                ),
                5,
                8,
                220f,
                new[] { new Vector2(1, 1), new Vector2(4, 1) }
            ).SetName("ConcaveHullVector2RecoversAxisCornersWithStraightFallback");
        }

        private static bool HasSelfIntersection(IList<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 4)
            {
                return false;
            }

            int count = polygon.Count;
            for (int i = 0; i < count; ++i)
            {
                Vector2 a1 = polygon[i];
                Vector2 a2 = polygon[(i + 1) % count];
                for (int j = i + 2; j < count; ++j)
                {
                    if (j == i || (j + 1) % count == i)
                    {
                        continue;
                    }
                    Vector2 b1 = polygon[j];
                    Vector2 b2 = polygon[(j + 1) % count];
                    if (Intersects(a1, a2, b1, b2))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool Intersects(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2)
        {
            float d = (a2.x - a1.x) * (b2.y - b1.y) - (a2.y - a1.y) * (b2.x - b1.x);
            if (Mathf.Approximately(d, 0f))
            {
                return false;
            }

            float u = ((b1.x - a1.x) * (b2.y - b1.y) - (b1.y - a1.y) * (b2.x - b1.x)) / d;
            float v = ((b1.x - a1.x) * (a2.y - a1.y) - (b1.y - a1.y) * (a2.x - a1.x)) / d;
            return 0f < u && u < 1f && 0f < v && v < 1f;
        }

        private static float ComputeSignedArea(IList<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3)
            {
                return 0f;
            }

            float area = 0f;
            for (int i = 0; i < polygon.Count; ++i)
            {
                Vector2 current = polygon[i];
                Vector2 next = polygon[(i + 1) % polygon.Count];
                area += current.x * next.y - next.x * current.y;
            }

            return area * 0.5f;
        }

        private static List<Vector2> AddJitter(IEnumerable<Vector2> points, float maxDeviation)
        {
            IRandom random = new PcgRandom(1337);
            List<Vector2> jittered = new();
            foreach (Vector2 point in points)
            {
                float deviation = (float)(random.NextDouble() - 0.5) * maxDeviation;
                jittered.Add(new Vector2(point.x, point.y + deviation));
            }

            return jittered;
        }

        private static bool ContainsApprox(
            IEnumerable<Vector2> collection,
            Vector2 target,
            float epsilon = 0.05f
        )
        {
            foreach (Vector2 candidate in collection)
            {
                if (Vector2.Distance(candidate, target) <= epsilon)
                {
                    return true;
                }
            }

            return false;
        }

        private static List<Vector2> CreateVector2List(params (int x, int y)[] coords)
        {
            List<Vector2> list = new(coords.Length);
            foreach ((int x, int y) in coords)
            {
                list.Add(new Vector2(x, y));
            }
            return list;
        }

        private static void AssertRequiredVectorCorners(
            string label,
            IEnumerable<Vector2> required,
            IReadOnlyCollection<Vector2> hull
        )
        {
            foreach (Vector2 vertex in required)
            {
                Assert.IsTrue(hull.Contains(vertex), $"{label}: hull should contain {vertex}.");
            }
        }

        /* Whole number reference: an edge is a pair of points without a point on its right side. */
        private static HashSet<(int x, int y)> FindHullReference(
            HashSet<(int x, int y)> points,
            bool includeColinearPoints
        )
        {
            HashSet<(int x, int y)> hull = new();
            foreach ((int x, int y) from in points)
            {
                foreach ((int x, int y) to in points)
                {
                    if (from == to)
                    {
                        continue;
                    }

                    bool isEdge = true;
                    List<(int x, int y)> onEdge = new();
                    foreach ((int x, int y) point in points)
                    {
                        long cross = Cross(from, to, point);
                        isEdge = isEdge && 0 <= cross;
                        if (cross == 0)
                        {
                            onEdge.Add(point);
                        }
                    }

                    if (!isEdge)
                    {
                        continue;
                    }

                    if (includeColinearPoints)
                    {
                        hull.UnionWith(onEdge);
                        continue;
                    }

                    onEdge.Sort();
                    _ = hull.Add(onEdge[0]);
                    _ = hull.Add(onEdge[^1]);
                }
            }

            return hull;
        }

        private static long Cross((int x, int y) from, (int x, int y) to, (int x, int y) point)
        {
            return ((long)to.x - from.x) * ((long)point.y - from.y)
                - ((long)to.y - from.y) * ((long)point.x - from.x);
        }

        /// <summary>
        /// Finds how far the furthest position is outside of a counterclockwise convex hull.
        /// </summary>
        private static double FindFurthestOutside(List<Vector2> hull, List<Vector2> positions)
        {
            double furthest = 0d;
            Vector2 from = hull[^1];
            foreach (Vector2 to in hull)
            {
                double x = (double)to.x - from.x;
                double y = (double)to.y - from.y;
                double length = System.Math.Sqrt(x * x + y * y);
                foreach (Vector2 position in positions)
                {
                    double cross =
                        x * ((double)position.y - from.y) - y * ((double)position.x - from.x);
                    furthest = System.Math.Max(furthest, -cross / length);
                }

                from = to;
            }

            return furthest;
        }

        private static List<FastVector3Int> ConvertVector2CollectionToFast(
            IEnumerable<Vector2> points
        )
        {
            return points
                .Select(point => new FastVector3Int(
                    (int)Mathf.Round(point.x),
                    (int)Mathf.Round(point.y),
                    0
                ))
                .ToList();
        }

        [Test]
        public void BuildConvexHullVector2IncludesColinearPointsWhenRequested()
        {
            List<Vector2> points = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 2),
                new Vector2(2, 2),
                new Vector2(2, 0),
                new Vector2(1, 0),
            };

            List<Vector2> hull = points.BuildConvexHull(includeColinearPoints: true);
            CollectionAssert.AreEquivalent(
                points,
                hull,
                "Convex hull should include colinear edge points when requested."
            );
            Assert.AreEqual(
                new Vector2(0, 0),
                hull[0],
                "Hull should start at the lexicographically smallest point."
            );
        }

        [Test]
        public void BuildConvexHullVector2ExcludesColinearPointsWhenDisabled()
        {
            List<Vector2> points = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 2),
                new Vector2(2, 2),
                new Vector2(2, 0),
                new Vector2(1, 0),
            };

            List<Vector2> hull = points.BuildConvexHull(includeColinearPoints: false);
            CollectionAssert.AreEquivalent(
                new[]
                {
                    new Vector2(0, 0),
                    new Vector2(0, 2),
                    new Vector2(2, 2),
                    new Vector2(2, 0),
                },
                hull,
                "Convex hull should exclude colinear interior points when disabled."
            );
        }

        [Test]
        public void BuildConvexHullVector2DeduplicatesRepeatedPoints()
        {
            List<Vector2> points = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 0),
                new Vector2(0, 2),
                new Vector2(2, 2),
                new Vector2(2, 0),
                new Vector2(2, 0),
            };

            List<Vector2> hull = points.BuildConvexHull(includeColinearPoints: true);

            CollectionAssert.AreEquivalent(
                new[]
                {
                    new Vector2(0, 0),
                    new Vector2(0, 2),
                    new Vector2(2, 2),
                    new Vector2(2, 0),
                },
                hull,
                "Duplicate vertices should be removed before hull construction."
            );
        }

        [Test]
        public void BuildConvexHullVector2TreatsNearColinearPointsAsColinear()
        {
            const float epsilon = 1e-6f;
            List<Vector2> points = new()
            {
                new Vector2(0f, 0f),
                new Vector2(2f, 0f),
                new Vector2(2f, 2f),
                new Vector2(0f, 2f),
                new Vector2(1f, epsilon),
            };
            Vector2 nearlyColinear = new(1f, epsilon);

            List<Vector2> hull = points.BuildConvexHull(includeColinearPoints: false);

            CollectionAssert.DoesNotContain(
                hull,
                nearlyColinear,
                "Near-colinear edge points should be pruned by tolerance."
            );
            CollectionAssert.AreEquivalent(
                new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(2f, 0f),
                    new Vector2(2f, 2f),
                    new Vector2(0f, 2f),
                },
                hull,
                "Hull should consist only of the square's corners."
            );
        }

        [Test]
        public void ConvexHullVector2PermutationInvariance()
        {
            List<Vector2> points = new()
            {
                new Vector2(0, 0),
                new Vector2(3, 0),
                new Vector2(3, 3),
                new Vector2(0, 3),
                new Vector2(1, 1),
            };
            List<Vector2> expected = new()
            {
                new Vector2(0, 0),
                new Vector2(3, 0),
                new Vector2(3, 3),
                new Vector2(0, 3),
            };

            List<Vector2> hullA = points.BuildConvexHull(includeColinearPoints: false);
            points.Reverse();
            List<Vector2> hullB = points.BuildConvexHull(includeColinearPoints: false);
            CollectionAssert.AreEquivalent(
                expected,
                hullA,
                "Hull should be invariant under input permutation (A)."
            );
            CollectionAssert.AreEquivalent(
                expected,
                hullB,
                "Hull should be invariant under input permutation (B)."
            );
        }

        [Test]
        public void IsPointInsideConvexHullVector2DetectsContainment()
        {
            List<Vector2> hull = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 4),
                new Vector2(4, 4),
                new Vector2(4, 0),
            };
            Assert.IsTrue(
                hull.IsConvexHullInsideConvexHull(new List<Vector2> { new(1, 1) }),
                "Point inside square should be reported as inside."
            );
            Assert.IsFalse(
                hull.IsConvexHullInsideConvexHull(new List<Vector2> { new(5, 5) }),
                "Point outside square should be reported as outside."
            );
        }

        [Test]
        public void IsConvexHullInsideConvexHullVector2ValidatesInteriorPoints()
        {
            List<Vector2> outer = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 4),
                new Vector2(4, 4),
                new Vector2(4, 0),
            };
            List<Vector2> inner = new() { new Vector2(1, 1), new Vector2(2, 2), new Vector2(3, 1) };
            Assert.IsTrue(
                outer.IsConvexHullInsideConvexHull(inner),
                "Inner triangle should be inside outer square."
            );
            inner.Add(new Vector2(-1, 0));
            Assert.IsFalse(
                outer.IsConvexHullInsideConvexHull(inner),
                "Adding a point outside should invalidate inside condition."
            );
        }

        [TestCaseSource(nameof(Vector2AxisCornerCases))]
        public void ConcaveHullVector2PreservesAxisCorners(
            string label,
            List<Vector2> points,
            int nearestNeighbors,
            int bucketSize,
            float angleThreshold,
            Vector2[] requiredCorners
        )
        {
            List<Vector2> edgeSplit = points.BuildConcaveHullEdgeSplit(
                bucketSize: bucketSize,
                angleThreshold: angleThreshold
            );
            List<Vector2> knn = points.BuildConcaveHullKnn(nearestNeighbors);

            AssertRequiredVectorCorners($"{label} edge-split", requiredCorners, edgeSplit);
            AssertRequiredVectorCorners($"{label} knn", requiredCorners, knn);
        }

        [TestCaseSource(nameof(Vector2AxisCornerCases))]
        public void ConcaveHullVector2AxisCornerDiagnostics(
            string label,
            List<Vector2> points,
            int nearestNeighbors,
            int bucketSize,
            float angleThreshold,
            Vector2[] requiredCorners
        )
        {
            List<Vector2> edgeSplit = points.BuildConcaveHullEdgeSplit(
                bucketSize: bucketSize,
                angleThreshold: angleThreshold
            );

            foreach (Vector2 required in requiredCorners)
            {
                if (!edgeSplit.Contains(required))
                {
                    Debug.LogError(
                        $"[GridlessAxisCornerDiagnostics] {label} missing {required}. Hull vertices:\n{string.Join(", ", edgeSplit)}"
                    );
                }
            }

            List<Vector2> knn = points.BuildConcaveHullKnn(nearestNeighbors);
            AssertRequiredVectorCorners($"{label} knn", requiredCorners, knn);
        }

        [Test]
        public void ConcaveHullVector2RepairIsIdempotentAfterAxisCornersInserted()
        {
#if !ENABLE_CONCAVE_HULL_STATS
            Assert.Ignore("ENABLE_CONCAVE_HULL_STATS is not defined for this build.");
#else
            List<Vector2> samples = CreateVector2List(
                (0, 0),
                (0, 3),
                (1, 3),
                (1, 2),
                (2, 2),
                (2, 1),
                (3, 1),
                (3, 0)
            );

            UnityExtensions.ConcaveHullOptions options = UnityExtensions
                .ConcaveHullOptions.Default.WithStrategy(
                    UnityExtensions.ConcaveHullStrategy.EdgeSplit
                )
                .WithBucketSize(8)
                .WithAngleThreshold(220f);

            List<Vector2> repairedHull = samples.BuildConcaveHull(options);
            List<FastVector3Int> fastHull = ConvertVector2CollectionToFast(repairedHull);
            List<FastVector3Int> fastSamples = ConvertVector2CollectionToFast(samples);
            UnityExtensions.ConcaveHullRepairStats stats = UnityExtensions.ProfileConcaveHullRepair(
                fastHull,
                fastSamples,
                options.Strategy,
                options.AngleThreshold
            );

            Assert.AreEqual(
                0,
                stats.AxisCornerInsertions + stats.AxisPathInsertions,
                "Vector2 repair should be a no-op once axis corners already exist."
            );
            Assert.AreEqual(
                0,
                stats.DuplicateRemovals,
                "Vector2 repair must not emit duplicates once the hull is repaired."
            );
#endif
        }

        [Test]
        public void ConcaveHullVector2HandlesPermutedLShapes()
        {
            List<Vector2> basePoints = CreateVector2List(
                (0, 0),
                (0, 4),
                (1, 4),
                (1, 3),
                (2, 3),
                (2, 2),
                (3, 2),
                (3, 1),
                (4, 1),
                (4, 0)
            );
            Vector2[] required = { new Vector2(1, 3), new Vector2(2, 2), new Vector2(3, 1) };
            IRandom random = new PcgRandom(0xBEEF);
            for (int iteration = 0; iteration < 24; ++iteration)
            {
                List<Vector2> permuted = basePoints.OrderBy(_ => random.Next()).ToList();
                List<Vector2> hull = permuted.BuildConcaveHullEdgeSplit(
                    bucketSize: 8,
                    angleThreshold: 220f
                );
                AssertRequiredVectorCorners(
                    $"Vector2 permuted L iteration {iteration}",
                    required,
                    hull
                );
            }
        }

        [Test]
        public void ConcaveHullVector2VariantsMatchConvexHullRectangle()
        {
            List<Vector2> points = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 3),
                new Vector2(3, 3),
                new Vector2(3, 0),
            };
            List<Vector2> convex = points.BuildConvexHull(includeColinearPoints: false);
            List<Vector2> concaveEdgeSplit = points.BuildConcaveHullEdgeSplit();
            List<Vector2> concaveKnn = points.BuildConcaveHullKnn();
            List<Vector2> concave = points.BuildConcaveHull(
                UnityExtensions.ConcaveHullOptions.Default.WithStrategy(
                    UnityExtensions.ConcaveHullStrategy.EdgeSplit
                )
            );

            CollectionAssert.AreEquivalent(
                convex,
                concaveEdgeSplit,
                "Edge-split concave hull should reduce to convex hull for rectangle."
            );
            CollectionAssert.AreEquivalent(
                convex,
                concaveKnn,
                "k-NN concave hull should reduce to convex hull for rectangle."
            );
            CollectionAssert.AreEquivalent(
                convex,
                concave,
                "Unified concave hull should reduce to convex hull for rectangle."
            );
        }

        [Test]
        public void ConcaveHullVector2VariantsMatchConvexHullTriangle()
        {
            List<Vector2> points = new()
            {
                new Vector2(0, 0),
                new Vector2(0, 3),
                new Vector2(3, 3),
                new Vector2(3, 0),
            };
            List<Vector2> convex = points.BuildConvexHull(includeColinearPoints: false);
            List<Vector2> concaveEdgeSplit = points.BuildConcaveHullEdgeSplit();
            List<Vector2> concaveKnn = points.BuildConcaveHullKnn();
            List<Vector2> concave = points.BuildConcaveHull(
                UnityExtensions.ConcaveHullOptions.Default.WithStrategy(
                    UnityExtensions.ConcaveHullStrategy.EdgeSplit
                )
            );

            CollectionAssert.AreEquivalent(
                convex,
                concaveEdgeSplit,
                "Edge-split concave hull should reduce to convex hull for rectangle/triangle set."
            );
            CollectionAssert.AreEquivalent(
                convex,
                concaveKnn,
                "k-NN concave hull should reduce to convex hull for rectangle/triangle set."
            );
            CollectionAssert.AreEquivalent(
                convex,
                concave,
                "Unified concave hull should reduce to convex hull for rectangle/triangle set."
            );
        }

        [Test]
        public void ConcaveHullVector2RandomSetsRespectInvariants()
        {
            IRandom rng = new PcgRandom(7);
            for (int t = 0; t < 10; ++t)
            {
                int count = rng.Next(6, 20);
                List<Vector2> points = new(count);
                for (int i = 0; i < count; ++i)
                {
                    points.Add(new Vector2(rng.Next(-10, 11), rng.Next(-10, 11)));
                }

                List<Vector2> convex = points.BuildConvexHull(includeColinearPoints: false);
                List<Vector2> concaveEdgeSplit = points.BuildConcaveHullEdgeSplit();
                List<Vector2> concaveKnn = points.BuildConcaveHullKnn();
                List<Vector2> concave = points.BuildConcaveHull(
                    UnityExtensions.ConcaveHullOptions.Default.WithStrategy(
                        UnityExtensions.ConcaveHullStrategy.EdgeSplit
                    )
                );

                Assert.AreEqual(
                    convex.Distinct().Count(),
                    convex.Count,
                    "Convex hull should contain unique vertices."
                );
                Assert.AreEqual(
                    concaveEdgeSplit.Distinct().Count(),
                    concaveEdgeSplit.Count,
                    "Edge-split concave hull should contain unique vertices."
                );
                Assert.AreEqual(
                    concaveKnn.Distinct().Count(),
                    concaveKnn.Count,
                    "k-NN concave hull should contain unique vertices."
                );
                Assert.AreEqual(
                    concave.Distinct().Count(),
                    concave.Count,
                    "Unified concave hull should contain unique vertices."
                );

                HashSet<Vector2> inputSet = new(points);
                Assert.IsTrue(
                    convex.All(inputSet.Contains),
                    "All convex hull vertices should be from the input set."
                );
                Assert.IsTrue(
                    concaveEdgeSplit.All(inputSet.Contains),
                    "All edge-split concave hull vertices should be from the input set."
                );
                Assert.IsTrue(
                    concaveKnn.All(inputSet.Contains),
                    "All k-NN concave hull vertices should be from the input set."
                );
                Assert.IsTrue(
                    concave.All(inputSet.Contains),
                    "All unified concave hull vertices should be from the input set."
                );

                Assert.IsTrue(
                    convex.IsConvexHullInsideConvexHull(concaveEdgeSplit),
                    "Edge-split concave hull must lie inside convex hull."
                );
                Assert.IsTrue(
                    convex.IsConvexHullInsideConvexHull(concaveKnn),
                    "k-NN concave hull must lie inside convex hull."
                );
                Assert.IsTrue(
                    convex.IsConvexHullInsideConvexHull(concave),
                    "Unified concave hull must lie inside convex hull."
                );
            }
        }

        // Keep PR coverage representative; the excluded Performance suite covers 128x128 clouds.
        [Test]
        [Timeout(300000)]
        public void ConcaveHullVector2RepresentativePointCloudAllocationsStayBounded()
        {
            const int width = 32;
            const int height = 32;
            List<Vector2> points = new(width * height);
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    points.Add(new Vector2(x, y));
                }
            }

            long allocated = GCAssert.MeasureAllocatedBytes(
                () =>
                {
                    List<Vector2> hull = points.BuildConcaveHullKnn(nearestNeighbors: 12);
                    Assert.IsTrue(hull != null);
                    Assert.GreaterOrEqual(hull.Count, 4);
                },
                warmupIterations: 2,
                measuredIterations: 1
            );

            Assert.LessOrEqual(
                allocated,
                16_384,
                $"Vector2 concave hull should allocate no more than the hull list (measured {allocated} bytes)."
            );
        }

        [Test]
        public void ConvexHullVector2HandlesNearColinearNoise()
        {
            List<Vector2> baseLine = new();
            for (int i = 0; i <= 20; ++i)
            {
                baseLine.Add(new Vector2(i, 0f));
            }

            List<Vector2> noisyLine = AddJitter(baseLine, 0.02f);
            noisyLine.Add(new Vector2(5f, 10f));
            noisyLine.Add(new Vector2(10f, -10f));

            List<Vector2> hull = noisyLine.BuildConvexHull(includeColinearPoints: false);

            Assert.IsTrue(
                ContainsApprox(hull, new Vector2(0f, 0f)),
                "Hull should include leftmost point."
            );
            Assert.IsTrue(
                ContainsApprox(hull, new Vector2(10f, -10f)),
                "Hull should include bottom-right point."
            );
            Assert.IsTrue(
                ContainsApprox(hull, new Vector2(5f, 10f)),
                "Hull should include top point."
            );
        }

        [Test]
        public void ConvexHullVector2HandlesNearColinearNoiseRandomSeeds()
        {
            float[] seeds = { 2f, 11f, 42f, 137f };
            foreach (float seed in seeds)
            {
                List<Vector2> line = new();
                for (int i = 0; i <= 30; ++i)
                {
                    line.Add(new Vector2(i, 0f));
                }

                List<Vector2> jittered = AddJitter(line, 0.05f + seed * 0.0001f);
                jittered.Add(new Vector2(0f, -5f));
                jittered.Add(new Vector2(15f, 7f));

                List<Vector2> hull = jittered.BuildConvexHull(includeColinearPoints: false);

                Assert.IsTrue(
                    ContainsApprox(hull, new Vector2(0f, -5f)),
                    $"Hull should contain extreme lower point for seed {seed}."
                );
                Assert.IsTrue(
                    ContainsApprox(hull, new Vector2(15f, 7f)),
                    $"Hull should contain extreme upper point for seed {seed}."
                );
            }
        }

        [Test]
        public void ConcaveHullVector2RejectsSelfIntersection()
        {
            List<Vector2> sShape = new()
            {
                new Vector2(-4f, -1f),
                new Vector2(-2f, 1.5f),
                new Vector2(0f, -1f),
                new Vector2(2f, 1.5f),
                new Vector2(4f, -1f),
                new Vector2(2f, -3f),
                new Vector2(0f, -0.5f),
                new Vector2(-2f, -3f),
            };

            List<Vector2> hull = sShape.BuildConcaveHullKnn(nearestNeighbors: 6);
            Assert.IsFalse(HasSelfIntersection(hull), "Concave hull should not self-intersect.");
        }

        [Test]
        public void ConvexHullVector2MaintainsCounterClockwiseWinding()
        {
            List<Vector2> circle = new();
            const int count = 32;
            for (int i = 0; i < count; ++i)
            {
                float angle = (float)(2 * System.Math.PI * i / count);
                circle.Add(new Vector2(System.MathF.Cos(angle), System.MathF.Sin(angle)));
            }

            List<Vector2> hull = circle.BuildConvexHull(includeColinearPoints: false);
            float area = ComputeSignedArea(hull);
            Assert.Greater(area, 0f, "Convex hull should use counter-clockwise winding.");
        }

        [Test]
        public void ConvexHullKeepsTheCornersOfASquareAwayFromTheOrigin(
            [Values(0f, 700f, -5000f, 100000f)] float offset,
            [Values(true, false)] bool includeColinearPoints,
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            Vector2[] square =
            {
                new(offset, offset),
                new(offset + 2f, offset),
                new(offset + 2f, offset + 2f),
                new(offset, offset + 2f),
            };

            List<Vector2> hull = square.BuildConvexHull(includeColinearPoints, algorithm);

            Assert.That(hull, Is.EquivalentTo(square));
        }

        [Test]
        public void ConvexHullKeepsEveryCornerOfARoundShapeAwayFromTheOrigin(
            [Values(0f, 300f, -4000f, 50000f)] float offset,
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            const int sides = 32;
            List<Vector2> circle = new();
            for (int i = 0; i < sides; ++i)
            {
                double angle = 2d * System.Math.PI * i / sides;
                circle.Add(
                    new Vector2(
                        (float)(offset + 10d * System.Math.Cos(angle)),
                        (float)(offset + 10d * System.Math.Sin(angle))
                    )
                );
            }

            List<Vector2> hull = circle.BuildConvexHull(includeColinearPoints: false, algorithm);

            Assert.That(hull, Is.EquivalentTo(circle));
        }

        [Test]
        public void ConvexHullMatchesAWholeNumberReferenceAnywhere(
            [Values(true, false)] bool includeColinearPoints,
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            PcgRandom random = new(1692);
            foreach (int round in Enumerable.Range(0, 400))
            {
                // Quarter units check fractions; every position is exact as a float.
                bool useQuarters = round % 2 == 1;
                float scale = useQuarters ? 0.25f : 1f;
                int furthest = useQuarters ? 4_000 : 1_000_000;
                int offsetX = random.Next(-furthest, furthest);
                int offsetY = random.Next(-furthest, furthest);
                int size = random.Next(1, 12);
                HashSet<(int x, int y)> cells = new();
                List<Vector2> positions = new();
                int pointCount = random.Next(1, 24);
                for (int i = 0; i < pointCount; ++i)
                {
                    int x = random.Next(0, size + 1);
                    int y = random.Next(0, size + 1);
                    (int x, int y) cell = (offsetX + x, offsetY + y);
                    _ = cells.Add(cell);
                    // Some positions come twice.
                    int copies = random.Next(1, 3);
                    for (int copy = 0; copy < copies; ++copy)
                    {
                        positions.Add(new Vector2(cell.x * scale, cell.y * scale));
                    }
                }

                List<Vector2> hull = positions.BuildConvexHull(includeColinearPoints, algorithm);

                HashSet<(int x, int y)> expected = FindHullReference(cells, includeColinearPoints);
                if (cells.Count == 1)
                {
                    expected.UnionWith(cells);
                }

                string context =
                    $"round {round}: {string.Join(" ", cells)} gave {string.Join(" ", hull)}";
                IEnumerable<Vector2> expectedPositions = expected.Select(cell => new Vector2(
                    cell.x * scale,
                    cell.y * scale
                ));
                Assert.That(hull, Is.EquivalentTo(expectedPositions), context);
                for (int i = 0; i < hull.Count; ++i)
                {
                    Vector2 from = hull[i] / scale;
                    Vector2 middle = hull[(i + 1) % hull.Count] / scale;
                    Vector2 to = hull[(i + 2) % hull.Count] / scale;
                    long turn = Cross(
                        ((int)from.x, (int)from.y),
                        ((int)middle.x, (int)middle.y),
                        ((int)to.x, (int)to.y)
                    );
                    // The Jarvis march goes clockwise.
                    bool isClockwise = algorithm == UnityExtensions.ConvexHullAlgorithm.Jarvis;
                    Assert.LessOrEqual(0, isClockwise ? -turn : turn, context);
                }
            }
        }

        [Test]
        public void ConvexHullOfWholeCellsMatchesTheReferenceAnywhere(
            [Values(true, false)] bool includeColinearPoints,
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            PcgRandom random = new(1693);
            foreach (int round in Enumerable.Range(0, 300))
            {
                int offsetX = random.Next(-1_000_000_000, 1_000_000_000);
                int offsetY = random.Next(-1_000_000_000, 1_000_000_000);
                int size = random.Next(1, 12);
                int pointCount = random.Next(3, 24);
                List<FastVector3Int> positions = new();
                for (int i = 0; i < pointCount; ++i)
                {
                    int x = random.Next(0, size + 1);
                    int y = random.Next(0, size + 1);
                    positions.Add(new FastVector3Int(offsetX + x, offsetY + y, 0));
                }

                HashSet<(int x, int y)> cells = positions
                    .Select(cell => (cell.x, cell.y))
                    .ToHashSet();
                if (cells.Count < 2)
                {
                    continue;
                }

                List<FastVector3Int> hull =
                    algorithm == UnityExtensions.ConvexHullAlgorithm.Jarvis
                        ? positions.BuildConvexHull(includeColinearPoints, algorithm)
                        : positions.BuildConvexHull(includeColinearPoints);

                Assert.That(
                    hull.Select(cell => (cell.x, cell.y)),
                    Is.EquivalentTo(FindHullReference(cells, includeColinearPoints)),
                    $"round {round}: {string.Join(" ", positions)}"
                );
            }
        }

        [Test]
        public void ConvexHullOfOnePositionThatIsNotFiniteIsThatPosition(
            [Values(float.NaN, float.PositiveInfinity, float.NegativeInfinity)] float x,
            [Values(1, 3)] int copies,
            [Values(true, false)] bool includeColinearPoints,
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            Vector2 position = new(x, 1f);
            List<Vector2> hull = Enumerable
                .Repeat(position, copies)
                .BuildConvexHull(includeColinearPoints, algorithm);

            Assert.AreEqual(1, hull.Count);
            Assert.AreEqual(position.x, hull[0].x);
            Assert.AreEqual(position.y, hull[0].y);
        }

        [Test]
        public void ConvexHullLeavesNoPositionOfARoundShapeOutside(
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            const int sides = 2000;
            const double center = 300d;
            const double radius = 10d;
            const double tolerance = (center + radius) / (1 << 20);
            List<Vector2> circle = new();
            for (int i = 0; i < sides; ++i)
            {
                double angle = 2d * System.Math.PI * i / sides;
                circle.Add(
                    new Vector2(
                        (float)(center + radius * System.Math.Cos(angle)),
                        (float)(center + radius * System.Math.Sin(angle))
                    )
                );
            }

            List<Vector2> hull = circle.BuildConvexHull(includeColinearPoints: false, algorithm);
            if (algorithm == UnityExtensions.ConvexHullAlgorithm.Jarvis)
            {
                // The Jarvis march goes clockwise.
                hull.Reverse();
            }

            Assert.LessOrEqual(FindFurthestOutside(hull, circle), tolerance);
        }

        [TestCase(UnityExtensions.ConvexHullAlgorithm.MonotoneChain, 16000)]
        [TestCase(UnityExtensions.ConvexHullAlgorithm.Jarvis, 2000)]
        public void ConvexHullOfALongEdgeThatIsAlmostStraightIsValid(
            UnityExtensions.ConvexHullAlgorithm algorithm,
            int steps
        )
        {
            const double largestCoordinate = 1d;
            const double tolerance = largestCoordinate / (1 << 20);
            Vector2 top = new(0.5f, 1f);
            List<Vector2> positions = new() { top };
            for (int i = 0; i <= steps; ++i)
            {
                double x = (double)i / steps;
                double fromMiddle = x - 0.5d;
                positions.Add(new Vector2((float)x, (float)(3.2e-6d * fromMiddle * fromMiddle)));
            }

            List<Vector2> hull = positions.BuildConvexHull(includeColinearPoints: false, algorithm);
            if (algorithm == UnityExtensions.ConvexHullAlgorithm.Jarvis)
            {
                // The Jarvis march goes clockwise.
                hull.Reverse();
            }

            int hullCount = hull.Count;
            Assert.LessOrEqual(hullCount, steps / 100);
            Assert.AreEqual(hullCount, hull.Distinct().Count());
            Assert.That(hull, Is.SubsetOf(positions));
            Assert.That(hull, Has.Member(top));
            Assert.That(hull, Has.Member(positions[1]));
            Assert.That(hull, Has.Member(positions[^1]));
            Assert.LessOrEqual(FindFurthestOutside(hull, positions), tolerance);
        }

        [Test]
        public void ConvexHullKeepsARoundedPositionWhereALongEdgeCrossesAnAxis(
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            // The coordinates near the axis are small, but the edge is as inexact there as at its ends.
            Vector2[] positions =
            {
                new(-1000.5f, 0.001f),
                new(-0.5f, 0f),
                new(0.5f, 0.0005f),
                new(1.5f, 0f),
                new(1000.5f, 0.001f),
                new(0.5f, 1000f),
            };

            List<Vector2> hull = positions.BuildConvexHull(includeColinearPoints: true, algorithm);

            Assert.That(hull, Is.EquivalentTo(positions));
        }

        [Test]
        public void ARoundedEdgePositionDoesNotCutOffTheInsideOfAConvexHull(
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            // The hull keeps the third position, which makes a short steep edge to the fourth one.
            Vector2[] positions =
            {
                new(-1000.5f, 0f),
                new(1000.5f, 0f),
                new(0f, 0.0005f),
                new(0.000001f, 0f),
                new(0f, 1000f),
            };
            List<Vector2> hull = positions.BuildConvexHull(includeColinearPoints: true, algorithm);
            Assert.That(hull, Is.EquivalentTo(positions));

            Assert.IsTrue(hull.IsConvexHullInsideConvexHull(new List<Vector2> { new(-500f, 1f) }));
            Assert.IsTrue(hull.IsConvexHullInsideConvexHull(new List<Vector2> { new(500f, 1f) }));
            Assert.IsFalse(
                hull.IsConvexHullInsideConvexHull(new List<Vector2> { new(-500f, -1f) })
            );
            Assert.IsFalse(hull.IsConvexHullInsideConvexHull(new List<Vector2> { new(500f, -1f) }));
            Assert.That(hull, Is.EquivalentTo(positions), "The test does not change the hull.");
        }

        [Test]
        public void ConcaveHullKnnDoesNotRunBackOverItself()
        {
            Vector2[] positions = { new(1, 0), new(0, 0), new(3, 1), new(0, 2), new(0, 3) };

            List<Vector2> hull = positions.BuildConcaveHullKnn(nearestNeighbors: 3);

            Assert.That(
                hull,
                Is.EqualTo(CreateVector2List((0, 2), (0, 0), (1, 0), (3, 1), (0, 3)))
            );
        }

        [TestCase(1f, 0f)]
        [TestCase(2f, 0f)]
        [TestCase(0f, 3f)]
        [TestCase(1.5f, 1.5f)]
        public void ConcaveHullKnnOfPositionsOnALineIsTheTwoEnds(float stepX, float stepY)
        {
            List<Vector2> positions = Enumerable
                .Range(0, 7)
                .Select(step => new Vector2(step * stepX, step * stepY))
                .ToList();

            List<Vector2> hull = positions.BuildConcaveHullKnn(nearestNeighbors: 3);

            Assert.That(hull, Is.EqualTo(new[] { positions[0], positions[^1] }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void JarvisHullOfTwoCellsKeepsTheirOrder(bool includeColinearPoints)
        {
            FastVector3Int[] cells = { new(5, 3, 0), new(1, 1, 0) };

            List<FastVector3Int> hull = cells.BuildConvexHull(
                includeColinearPoints,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            );

            Assert.That(hull, Is.EqualTo(cells));
        }

        [Test]
        public void ConvexHullOfCellsOverTheWholeIntRangeIsExact(
            [Values(true, false)] bool useGrid,
            [Values(true, false)] bool includeColinearPoints,
            [Values(
                UnityExtensions.ConvexHullAlgorithm.MonotoneChain,
                UnityExtensions.ConvexHullAlgorithm.Jarvis
            )]
                UnityExtensions.ConvexHullAlgorithm algorithm
        )
        {
            const int low = int.MinValue;
            const int high = int.MaxValue;
            FastVector3Int[] corners =
            {
                new(low, low, 0),
                new(high, low, 0),
                new(high, high, 0),
                new(low, high, 0),
            };
            List<FastVector3Int> cells = new(corners)
            {
                new FastVector3Int(0, 0, 0),
                new FastVector3Int(low + 1, high - 1, 0),
                new FastVector3Int(high - 1, high - 1, 0),
            };
            FastVector3Int onEdge = new(low, 7, 0);
            cells.Add(onEdge);
            Grid grid = Track(new GameObject("Hull grid")).AddComponent<Grid>();

            List<FastVector3Int> hull = useGrid
                ? cells.BuildConvexHull(grid, includeColinearPoints, algorithm)
                : cells.BuildConvexHull(includeColinearPoints, algorithm);

            IEnumerable<FastVector3Int> expected = includeColinearPoints
                ? corners.Append(onEdge)
                : corners;
            Assert.That(hull, Is.EquivalentTo(expected));
        }
    }
}
