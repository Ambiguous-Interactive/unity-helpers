// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Visuals
{
    using System.Collections;
    using System.IO;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;
    using UnityEngine.TestTools.Constraints;
    using WallstopStudios.UnityHelpers.Core.Animation;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Visuals;
    using AllocationIs = UnityEngine.TestTools.Constraints.Is;
    using Is = NUnit.Framework.Is;

    [TestFixture]
    public sealed class BendableLineTests : CommonTestBase
    {
        private static readonly Vector2?[] ClearingEndpoints =
        {
            null,
            new Vector2(float.NaN, 1f),
            new Vector2(1f, float.PositiveInfinity),
            new Vector2(float.NegativeInfinity, 1f),
        };

        private static Vector2 DrawnEnd(Mesh mesh)
        {
            Vector3[] vertices = mesh.vertices;
            Assert.That(vertices.Length, Is.GreaterThanOrEqualTo(4));
            return (vertices[vertices.Length - 2] + vertices[vertices.Length - 1]) * 0.5f;
        }

        private static void AssertNear(Vector2 expected, Vector2 actual)
        {
            Assert.That(
                Vector2.Distance(expected, actual),
                Is.LessThan(0.0001f),
                $"Expected {expected} but was {actual}."
            );
        }

        [Test]
        public void BuildsCurveWithExpectedEndpointsControlWidthAndTexture()
        {
            BendableLine line = CreateLine();
            line.Start = new Vector2(3f, 4f);
            line.End = new Vector2(7f, 4f);
            line.Control = new Vector2(2f, 4f);
            line.Thickness = 0.5f;
            line.Segments = 2;
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Assert.AreEqual(6, vertices.Length);
            Assert.AreEqual(12, mesh.triangles.Length);
            Assert.That(
                Vector3.Distance(Vector3.zero, (vertices[0] + vertices[1]) * 0.5f),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Vector3.Distance(new Vector3(2f, 2f), (vertices[2] + vertices[3]) * 0.5f),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Vector3.Distance(new Vector3(4f, 0f), (vertices[4] + vertices[5]) * 0.5f),
                Is.LessThan(0.0001f)
            );
            Assert.That(
                Vector3.Distance(vertices[2], vertices[3]),
                Is.EqualTo(0.5f).Within(0.0001f)
            );
            if (Application.isEditor || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                Assert.That(
                    line.GetComponent<MeshRenderer>().sharedMaterial.mainTexture,
                    Is.SameAs(line.Sprite.texture)
                );
            }
        }

        [Test]
        public void ZeroBendProducesStraightLineAndProgressStopsAtCurveFraction()
        {
            BendableLine line = CreateLine();
            line.Control = new Vector2(100f, 100f);
            line.CurveIntensity = 0f;
            line.Progress = 0.25f;
            line.Segments = 2;
            Assert.IsTrue(line.TryRefresh());
            Vector3[] vertices = line.GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.That(
                Vector3.Distance(new Vector3(1f, 0f), (vertices[4] + vertices[5]) * 0.5f),
                Is.LessThan(0.0001f)
            );
            Assert.That(vertices[4].y, Is.EqualTo(-0.05f).Within(0.0001f));
            Assert.That(vertices[5].y, Is.EqualTo(0.05f).Within(0.0001f));
        }

        [Test]
        public void WorldEndpointsHonorRotatedScaledParent()
        {
            BendableLine line = CreateLine();
            GameObject parent = Track(
                new GameObject(nameof(WorldEndpointsHonorRotatedScaledParent))
            );
            parent.transform.rotation = Quaternion.Euler(0, 0, 90);
            parent.transform.localScale = new Vector3(2, 3, 1);
            line.transform.SetParent(parent.transform, false);
            line.Start = new Vector2(3, 4);
            line.End = new Vector2(7, 8);
            line.CurveIntensity = 0f;
            Assert.IsTrue(line.TryRefresh());
            Vector3[] vertices = line.GetComponent<MeshFilter>().sharedMesh.vertices;
            Vector3 start = line.transform.TransformPoint((vertices[0] + vertices[1]) * 0.5f);
            int last = vertices.Length - 2;
            Vector3 end = line.transform.TransformPoint(
                (vertices[last] + vertices[last + 1]) * 0.5f
            );
            Assert.That(Vector3.Distance(new Vector3(3, 4), start), Is.LessThan(0.0001f));
            Assert.That(Vector3.Distance(new Vector3(7, 8), end), Is.LessThan(0.0001f));
        }

        [Test]
        public void UnreadableSubrectangleUsesOwnUvsWithoutTextureCopies()
        {
            BendableLine line = CreateLine();
            Texture2D texture = Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
            Sprite sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(4, 2, 8, 4),
                    Vector2.zero,
                    1f,
                    0,
                    SpriteMeshType.FullRect
                )
            );
            texture.Apply(false, true);
            Assert.IsFalse(texture.isReadable);
            line.Sprite = sprite;
            line.Segments = 1;
            Assert.IsTrue(line.TryRefresh());
            Vector2[] uv = line.GetComponent<MeshFilter>().sharedMesh.uv;
            Assert.AreEqual(new Vector2(0.25f, 0.125f), uv[0]);
            Assert.AreEqual(new Vector2(0.75f, 0.125f), uv[1]);
            Assert.AreEqual(new Vector2(0.25f, 0.375f), uv[2]);
            Assert.AreEqual(new Vector2(0.75f, 0.375f), uv[3]);
            if (Application.isEditor || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                Assert.That(
                    line.GetComponent<MeshRenderer>().sharedMaterial.mainTexture,
                    Is.SameAs(texture)
                );
            }
            Assert.IsFalse(texture.isReadable);
        }

        [TestCase(int.MinValue, 1)]
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        [TestCase(7, 7)]
        [TestCase(int.MaxValue, BendableLine.MaximumSegments)]
        public void BoundsCallerDrivenMeshAllocations(int requested, int expected)
        {
            BendableLine line = CreateLine();
            line.Segments = requested;
            Assert.AreEqual(expected, line.Segments);
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreEqual((expected + 1) * 2, mesh.vertexCount);
            Assert.AreEqual(expected * 6, mesh.triangles.Length);
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(-1f)]
        public void InvalidScalarInputsRemainFiniteAndBounded(float invalid)
        {
            BendableLine line = CreateLine();
            line.Thickness = invalid;
            line.CurveIntensity = invalid;
            line.AnimationDuration = invalid;
            line.Progress = invalid;
            Assert.AreEqual(0f, line.Thickness);
            Assert.AreEqual(0f, line.CurveIntensity);
            Assert.AreEqual(0f, line.AnimationDuration);
            Assert.AreEqual(0f, line.Progress);
            Assert.IsTrue(line.TryRefresh());
            foreach (Vector3 vertex in line.GetComponent<MeshFilter>().sharedMesh.vertices)
            {
                Assert.IsTrue(float.IsFinite(vertex.x) && float.IsFinite(vertex.y));
            }
        }

        [Test]
        public void MissingSpriteOrEndpointClearsPreviouslyBuiltGeometry()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            line.End = null;
            Assert.IsFalse(line.TryRefresh());
            Assert.AreEqual(0, mesh.vertexCount);
            Assert.IsTrue(line.CurrentEnd == null);
            line.End = new Vector2(4, 0);
            line.Sprite = null;
            Assert.IsFalse(line.TryRefresh());
            Assert.AreEqual(0, mesh.vertexCount);
        }

        [Test]
        public void InvalidEndpointsAndOverflowClearGeometry()
        {
            BendableLine line = CreateLine();
            line.Start = new Vector2(float.NaN, 0f);
            line.End = new Vector2(float.PositiveInfinity, 1f);
            Assert.IsTrue(line.Start == null);
            Assert.IsTrue(line.End == null);
            Assert.IsFalse(line.TryRefresh());
            line.End = new Vector2(float.MaxValue, float.MaxValue);
            line.Control = new Vector2(float.MaxValue, float.MaxValue);
            line.CurveIntensity = 5f;
            Assert.IsFalse(line.TryRefresh());
            Assert.AreEqual(0, line.GetComponent<MeshFilter>().sharedMesh.vertexCount);
        }

        [Test]
        public void UnpackedPolygonKeepsTheAuthoredRectangle()
        {
            BendableLine line = CreateLine();
            const int spriteSize = 64;
            Texture2D texture = Track(
                new Texture2D(spriteSize, spriteSize, TextureFormat.RGBA32, false)
            );
            Color32[] pixels = new Color32[spriteSize * spriteSize];
            for (int index = 0; index < pixels.Length; ++index)
            {
                pixels[index] = new Color32(255, 255, 255, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            line.Sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(0, 0, spriteSize, spriteSize),
                    Vector2.zero,
                    1f,
                    0,
                    SpriteMeshType.Tight
                )
            );
            line.Sprite.OverrideGeometry(
                new[] { Vector2.zero, new Vector2(spriteSize, 0), new Vector2(0, spriteSize) },
                new ushort[] { 0, 1, 2 }
            );
            Assert.AreEqual(3, line.Sprite.vertices.Length);
            Assert.AreEqual(3, line.Sprite.triangles.Length);
            Assert.IsTrue(line.TryRefresh());
            Vector2[] uv = line.GetComponent<MeshFilter>().sharedMesh.uv;
            Assert.AreEqual(Vector2.zero, uv[0]);
            Assert.AreEqual(Vector2.one, uv[uv.Length - 1]);
        }

        [TestCase(0.00000001f)]
        [TestCase(100000000000000000000f)]
        public void StraightLineRetainsWidthForSmallAndLargeTangents(float length)
        {
            BendableLine line = CreateLine();
            line.End = new Vector2(length, 0f);
            line.CurveIntensity = 0f;
            line.Segments = 2;
            Assert.IsTrue(line.TryRefresh());
            Vector3[] vertices = line.GetComponent<MeshFilter>().sharedMesh.vertices;
            Assert.That(vertices[0].y, Is.EqualTo(-0.05f).Within(0.0001f));
            Assert.That(vertices[1].y, Is.EqualTo(0.05f).Within(0.0001f));
            Assert.That(vertices[2].y, Is.EqualTo(-0.05f).Within(0.0001f));
            Assert.That(vertices[3].y, Is.EqualTo(0.05f).Within(0.0001f));
        }

        [Test]
        public void SingularTransformsRefuseGeometryAndRecoverAfterScaleRestoration()
        {
            BendableLine line = CreateLine();
            line.transform.localScale = new Vector3(0f, 1f, 1f);
            Assert.IsFalse(line.TryRefresh());
            Assert.AreEqual(0, line.GetComponent<MeshFilter>().sharedMesh.vertexCount);
            line.transform.localScale = Vector3.one;
            Assert.IsTrue(line.TryRefresh());
        }

        [TestCase(45f, 0f, false)]
        [TestCase(0f, 45f, false)]
        [TestCase(0.01f, 0f, false)]
        [TestCase(0f, 0.01f, false)]
        [TestCase(180f, 0f, true)]
        [TestCase(0f, 180f, true)]
        [TestCase(0f, 0f, true)]
        public void TransformPlaneValidationAcceptsHalfTurnsAndRefusesTilts(
            float xRotation,
            float yRotation,
            bool expected
        )
        {
            BendableLine line = CreateLine();
            GameObject parent = Track(
                new GameObject(nameof(TransformPlaneValidationAcceptsHalfTurnsAndRefusesTilts))
            );
            line.transform.SetParent(parent.transform, false);
            parent.transform.rotation = Quaternion.Euler(xRotation, yRotation, 0f);
            parent.transform.localScale = new Vector3(2f, 3f, 1f);
            Assert.AreEqual(expected, line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            if (expected)
            {
                Assert.That(mesh.vertexCount, Is.GreaterThan(0));
                Vector3[] vertices = mesh.vertices;
                Vector3 localEnd =
                    (vertices[vertices.Length - 2] + vertices[vertices.Length - 1]) * 0.5f;
                Vector3 worldEnd = line.transform.TransformPoint(localEnd);
                Assert.That(worldEnd.x, Is.EqualTo(line.End.Value.x).Within(0.0001f));
                Assert.That(worldEnd.y, Is.EqualTo(line.End.Value.y).Within(0.0001f));
            }
            else
            {
                Assert.AreEqual(0, mesh.vertexCount);
            }
            parent.transform.rotation = Quaternion.identity;
            Assert.IsTrue(line.TryRefresh());
        }

        [UnityTest]
        public IEnumerator DestroyedSpritesClearCachedGeometry()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(line.Sprite); // UNH-SUPPRESS: Sprite destruction is the lifecycle transition under test.
            yield return null;
            yield return null;
            Assert.AreEqual(0, mesh.vertexCount);
            Assert.IsFalse(line.TryRefresh());
        }

        [Test]
        public void ImmediateAnimationSettlesForwardAndBackward()
        {
            BendableLine line = CreateLine();
            line.AnimationDuration = 0f;
            line.AnimateLine(true, true);
            Assert.AreEqual(1f, line.Progress);
            line.AnimateLine(false);
            Assert.AreEqual(0f, line.Progress);
            line.End = new Vector2(2, 3);
            Assert.IsTrue(line.TryRefresh());
            Assert.AreEqual(new Vector2(2, 3), line.CurrentEnd);
        }

        [UnityTest]
        public IEnumerator LateUpdateRefreshesPropertiesAndDisableClearsGeometry()
        {
            BendableLine line = CreateLine();
            yield return null;
            yield return null;
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Assert.IsTrue(mesh != null);
            Assert.That(mesh.vertexCount, Is.GreaterThan(0));
            line.enabled = false;
            Assert.AreEqual(0, mesh.vertexCount);
            Assert.AreEqual(0f, line.Progress);
            line.enabled = true;
            line.Progress = 1f;
            yield return null;
            yield return null;
            Assert.That(mesh.vertexCount, Is.GreaterThan(0));
        }

        [UnityTest]
        public IEnumerator AnimationsAdvanceAndCanBeSettledWithoutWaitingARealInterval()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            line.AnimationDuration = 1000f;
            line.End = new Vector2(8, 0);
            line.AnimateLine(true, true);
            Assert.IsTrue(line.TryRefresh());
            Assert.That(line.CurrentEnd.Value.x, Is.LessThan(8f));
            Assert.That(line.Progress, Is.LessThan(1f));
            yield return null;
            yield return null;
            Assert.That(line.CurrentEnd.Value.x, Is.GreaterThanOrEqualTo(4f));
            Assert.That(line.Progress, Is.GreaterThanOrEqualTo(0f));
            line.AnimationDuration = 0f;
            Assert.IsTrue(line.TryRefresh());
            Assert.AreEqual(new Vector2(8, 0), line.CurrentEnd);
            Assert.AreEqual(1f, line.Progress);
        }

        [UnityTest]
        public IEnumerator PositiveDurationChangePreservesRunningDrawAndEndpoint()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            line.AnimationDuration = 1000f;
            line.End = new Vector2(8f, 0f);
            line.AnimateLine(true, true);
            double startedAt = Time.timeAsDouble;
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            double elapsed = Time.timeAsDouble - startedAt;
            Assert.That(elapsed, Is.GreaterThan(0d));
            float progress = line.Progress;
            Vector2 endpoint = line.CurrentEnd.Value;
            Assert.That(progress, Is.Positive.And.LessThan(1f));

            line.AnimationDuration = (float)(elapsed * 0.5d);
            Assert.IsTrue(line.TryRefresh());
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.000001f));
            Assert.That(line.CurrentEnd.Value.x, Is.EqualTo(endpoint.x).Within(0.000001f));

            line.AnimationDuration = 1000f;
            Assert.IsTrue(line.TryRefresh());
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.000001f));
            Assert.That(line.CurrentEnd.Value.x, Is.EqualTo(endpoint.x).Within(0.000001f));

            float beforeShortDuration = line.Progress;
            line.AnimationDuration = 1e-20f;
            Assert.IsTrue(line.TryRefresh());
            Assert.That(line.Progress, Is.EqualTo(beforeShortDuration));
        }

        [UnityTest]
        public IEnumerator QuadraticOutEasesDrawAndEndpointWithTheSameFraction()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Assert.That(line.AnimationEase, Is.EqualTo(MotionCurve.Linear));
            line.AnimationEase = MotionCurve.QuadraticOut;
            line.AnimationDuration = 1000f;
            line.End = new Vector2(8f, 0f);
            line.AnimateLine(true, true);
            double startedAt = Time.timeAsDouble;
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            float linear = (float)((Time.timeAsDouble - startedAt) / line.AnimationDuration);
            Assert.That(linear, Is.Positive.And.LessThan(1f));
            double remaining = 1d - linear;
            float eased = (float)(1d - remaining * remaining);
            Assert.That(line.Progress, Is.GreaterThan(linear));
            Assert.That(line.Progress, Is.EqualTo(eased).Within(0.000001f));
            Assert.That(line.CurrentEnd.Value.x, Is.EqualTo(4f + 4f * eased).Within(0.00001f));
        }

        [UnityTest]
        public IEnumerator ImmediateEndpointMovesAtOnceHalfwayThroughAReveal(
            [Values(true, false)] bool forward
        )
        {
            const float frameSeconds = 0.125f;
            const double toleranceSeconds = 0.000001d;
            BendableLine line = CreateSpeechLine();
            line.AnimationDuration = frameSeconds * 4f;
            Assert.IsTrue(line.TryRefresh());
            float previousCaptureDeltaTime = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = frameSeconds;
                yield return null;
                yield return null;
                line.AnimateLine(forward, true);
                double startedAt = Time.timeAsDouble;
                double halfwayAt = startedAt + frameSeconds * 2d;
                while (Time.timeAsDouble < halfwayAt - toleranceSeconds)
                {
                    yield return null;
                }
                Assert.That(Time.timeAsDouble, Is.EqualTo(halfwayAt).Within(toleranceSeconds));

                line.SetEndImmediate(new Vector2(7f, 7f));
                Assert.IsTrue(line.TryRefresh());
                AssertNear(new Vector2(6f, 7f), line.CurrentEnd.Value);
                Assert.That(line.Progress, Is.EqualTo(forward ? 0.75f : 0.25f).Within(0.00001f));

                double endsAt = startedAt + frameSeconds * 4d;
                while (Time.timeAsDouble < endsAt - toleranceSeconds)
                {
                    yield return null;
                    line.SetEndImmediate(new Vector2(-3f, 2f));
                    Assert.IsTrue(line.TryRefresh());
                    AssertNear(new Vector2(-4f, 2f), line.CurrentEnd.Value);
                }
                Assert.That(line.Progress, Is.EqualTo(forward ? 1f : 0f).Within(0.00001f));
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDeltaTime;
            }
        }

        [UnityTest]
        public IEnumerator ImmediateMovesEveryFrameNeverShiftTheReveal()
        {
            BendableLine moved = CreateSpeechLine();
            BendableLine still = CreateSpeechLine();
            Assert.IsTrue(moved.TryRefresh());
            Assert.IsTrue(still.TryRefresh());
            moved.AnimationDuration = 1000f;
            still.AnimationDuration = 1000f;
            moved.AnimateLine(true, true);
            still.AnimateLine(true, true);
            for (int step = 1; step <= 5; ++step)
            {
                yield return null;
                moved.SetEndImmediate(new Vector2(6f + step, 5f - step));
                Assert.IsTrue(moved.TryRefresh());
                Assert.IsTrue(still.TryRefresh());
                Assert.That(still.Progress, Is.Positive.And.LessThan(1f));
                Assert.That(moved.Progress, Is.EqualTo(still.Progress));
                AssertNear(new Vector2(5f + step, 5f - step), moved.CurrentEnd.Value);
            }
        }

        [UnityTest]
        public IEnumerator ImmediateEndpointStopsARunningEndpointAnimation()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            // Two uncapped player frames can move the endpoint by less than half a float step.
            const float frameSeconds = 0.125f;
            float previousCaptureDeltaTime = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = frameSeconds;
                yield return null;
                yield return null;
                line.AnimationDuration = 8f * frameSeconds;
                line.End = new Vector2(8f, 0f);
                line.AnimateLine(true, true);
                double startedAt = Time.timeAsDouble;
                yield return null;
                yield return null;
                Assert.IsTrue(line.TryRefresh());
                Assert.That(line.CurrentEnd.Value.x, Is.GreaterThan(4f).And.LessThan(8f));

                float fraction = (float)((Time.timeAsDouble - startedAt) / line.AnimationDuration);
                Assert.That(
                    line.CurrentEnd.Value.x,
                    Is.EqualTo(4f + 4f * fraction).Within(0.00001f)
                );

                line.SetEndImmediate(new Vector2(8f, 0f));
                Assert.IsTrue(line.TryRefresh());
                Assert.AreEqual(new Vector2(8f, 0f), line.End);
                AssertNear(new Vector2(8f, 0f), line.CurrentEnd.Value);
                Assert.That(line.Progress, Is.EqualTo(fraction).Within(0.000001f));

                yield return null;
                yield return null;
                Assert.IsTrue(line.TryRefresh());
                AssertNear(new Vector2(8f, 0f), line.CurrentEnd.Value);
                Assert.That(line.Progress, Is.GreaterThan(fraction).And.LessThan(1f));
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDeltaTime;
            }
        }

        [UnityTest]
        public IEnumerator ImmediateEndpointStaysInPlaceWhenTheStartMoves()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            line.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
            line.transform.localScale = new Vector3(2f, 4f, 1f);
            line.AnimationDuration = 1000f;
            line.AnimateLine(true, true);
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            float progress = line.Progress;
            line.Start = new Vector2(-2f, 3f);
            line.SetEndImmediate(new Vector2(7f, 7f));
            Vector2 beforeRefresh = line.CurrentEnd.Value;
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(2f, -2.25f), line.CurrentEnd.Value);
            AssertNear(beforeRefresh, line.CurrentEnd.Value);
            AssertNear(new Vector2(7f, 7f), line.transform.TransformPoint(line.CurrentEnd.Value));
            Assert.That(line.Progress, Is.EqualTo(progress));
        }

        [UnityTest]
        public IEnumerator ImmediateNullOrNonFiniteEndpointPausesTheReveal(
            [ValueSource(nameof(ClearingEndpoints))] Vector2? cleared
        )
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            line.AnimationDuration = 1000f;
            line.AnimateLine(true, true);
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            float progress = line.Progress;
            Assert.That(progress, Is.Positive.And.LessThan(1f));

            line.SetEndImmediate(cleared);
            Assert.IsTrue(line.End == null);
            Assert.IsTrue(line.CurrentEnd == null);
            Assert.IsFalse(line.TryRefresh());
            Assert.AreEqual(0, mesh.vertexCount);
            yield return null;
            yield return null;

            line.SetEndImmediate(new Vector2(7f, 7f));
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(6f, 7f), line.CurrentEnd.Value);
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.00000001f));
        }

        [UnityTest]
        public IEnumerator DurationChangesKeepTheRevealAcrossAnImmediateMove()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            line.AnimationDuration = 1000f;
            line.End = new Vector2(9f, 9f);
            line.AnimateLine(true, true);
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            float progress = line.Progress;
            Assert.That(progress, Is.Positive.And.LessThan(1f));

            line.SetEndImmediate(new Vector2(7f, 7f));
            line.AnimationDuration = 10f;
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(6f, 7f), line.CurrentEnd.Value);
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.000001f));

            line.AnimationDuration = 500f;
            line.SetEndImmediate(new Vector2(8f, 8f));
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(7f, 8f), line.CurrentEnd.Value);
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.000001f));
        }

        [UnityTest]
        public IEnumerator UndrawableLineResumesItsRevealAtAnImmediateEndpoint()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            Sprite sprite = line.Sprite;
            line.AnimationDuration = 1000f;
            line.AnimateLine(true, true);
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            float progress = line.Progress;
            line.Sprite = null;
            Assert.IsFalse(line.TryRefresh());
            yield return null;
            line.SetEndImmediate(new Vector2(7f, 7f));
            yield return null;
            line.Sprite = sprite;
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(6f, 7f), line.CurrentEnd.Value);
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.00000001f));
        }

        [UnityTest]
        public IEnumerator InactiveLineDrawsAtItsImmediateEndpointAfterActivation()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            line.AnimationDuration = 1000f;
            line.End = new Vector2(9f, 9f);
            line.AnimateLine(true, true);
            yield return null;
            line.gameObject.SetActive(false);
            line.SetEndImmediate(new Vector2(7f, 7f));
            Assert.That(line.Progress, Is.EqualTo(0f));
            yield return null;
            line.gameObject.SetActive(true);
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(6f, 7f), line.CurrentEnd.Value);
            Assert.That(line.Progress, Is.EqualTo(0f));
        }

        [Test]
        public void AnimatedChangeStartsFromAnUndrawnImmediateEndpoint()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            line.AnimationDuration = 1000f;
            line.SetEndImmediate(new Vector2(7f, 7f));
            line.End = new Vector2(20f, 20f);
            Assert.IsTrue(line.TryRefresh());
            Assert.That(
                Vector2.Distance(new Vector2(6f, 7f), line.CurrentEnd.Value),
                Is.LessThan(0.01f)
            );
        }

        [UnityTest]
        public IEnumerator SameImmediateEndpointReplacesAnInterruptedAnimation(
            [Values(true, false)] bool interruptByDisabling
        )
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Vector2 end = new(8f, 0f);
            const float frameSeconds = 0.125f;
            float previousCaptureDeltaTime = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = frameSeconds;
                yield return null;
                yield return null;
                line.AnimationDuration = 8f * frameSeconds;
                line.End = end;
                yield return null;
                yield return null;
                Assert.IsTrue(line.TryRefresh());
                Assert.That(line.CurrentEnd.Value.x, Is.GreaterThan(4f).And.LessThan(8f));
                if (interruptByDisabling)
                {
                    line.gameObject.SetActive(false);
                }
                else
                {
                    line.AnimationDuration = 0f;
                }

                line.SetEndImmediate(end);
                AssertNear(end, line.CurrentEnd.Value);

                line.gameObject.SetActive(true);
                line.AnimationDuration = 8f * frameSeconds;
                line.End = new Vector2(20f, 0f);
                Assert.IsTrue(line.TryRefresh());
                AssertNear(end, line.CurrentEnd.Value);
                yield return null;
                yield return null;
                Assert.IsTrue(line.TryRefresh());
                Assert.That(line.CurrentEnd.Value.x, Is.GreaterThan(8f).And.LessThan(20f));
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDeltaTime;
            }
        }

        [Test]
        public void SameImmediateEndpointFollowsAStartMovedAfterArrival()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(5f, 5f), line.CurrentEnd.Value);
            line.AnimationDuration = 1000f;
            line.Start = new Vector2(-2f, 3f);
            line.SetEndImmediate(new Vector2(6f, 5f));
            AssertNear(new Vector2(8f, 2f), line.CurrentEnd.Value);
            line.End = new Vector2(20f, 20f);
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(8f, 2f), line.CurrentEnd.Value);
        }

        [UnityTest]
        public IEnumerator ImmediateMoveRedrawsAnIdleLine()
        {
            BendableLine line = CreateSpeechLine();
            yield return null;
            yield return null;
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            AssertNear(new Vector2(5f, 5f), DrawnEnd(mesh));
            line.SetEndImmediate(new Vector2(7f, 7f));
            yield return null;
            yield return null;
            AssertNear(new Vector2(6f, 7f), DrawnEnd(mesh));
        }

        [UnityTest]
        public IEnumerator StoppingAnEndpointAnimationRedrawsTheLine()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Vector2 end = new(8f, 0f);
            const float frameSeconds = 0.125f;
            float previousCaptureDeltaTime = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = frameSeconds;
                yield return null;
                yield return null;
                line.AnimationDuration = 8f * frameSeconds;
                line.End = end;
                yield return null;
                yield return null;
                Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(DrawnEnd(mesh).x, Is.GreaterThan(4f).And.LessThan(8f));
                line.SetEndImmediate(end);
                yield return null;
                yield return null;
                AssertNear(end, DrawnEnd(mesh));
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDeltaTime;
            }
        }

        [UnityTest]
        public IEnumerator RepeatedImmediateEndpointDoesNotRebuildTheMesh()
        {
            BendableLine line = CreateSpeechLine();
            yield return null;
            yield return null;
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(mesh.vertexCount, Is.GreaterThan(0));
            mesh.Clear();
            line.SetEndImmediate(new Vector2(6f, 5f));
            yield return null;
            line.SetEndImmediate(new Vector2(6f, 5f));
            yield return null;
            yield return null;
            Assert.AreEqual(0, mesh.vertexCount, "An identical call must not rebuild the mesh.");
            line.SetEndImmediate(new Vector2(6f, 6f));
            yield return null;
            yield return null;
            Assert.That(mesh.vertexCount, Is.GreaterThan(0), "Control: a real move rebuilds it.");
        }

        [UnityTest]
        public IEnumerator TinyImmediateMovesAddUpInTheDrawnLine()
        {
            const float step = 0.000005f;
            BendableLine line = CreateSpeechLine();
            yield return null;
            yield return null;
            for (int index = 1; index <= 400; ++index)
            {
                line.SetEndImmediate(new Vector2(6f + index * step, 5f));
            }
            yield return null;
            yield return null;
            AssertNear(
                new Vector2(5.002f, 5f),
                DrawnEnd(line.GetComponent<MeshFilter>().sharedMesh)
            );
        }

        [Test]
        public void ImmediateEndpointBeforeTheFirstDrawLeavesNothingToAnimateFrom()
        {
            BendableLine line = CreateSpeechLine();
            line.AnimationDuration = 1000f;
            line.SetEndImmediate(new Vector2(7f, 7f));
            AssertNear(new Vector2(6f, 7f), line.CurrentEnd.Value);
            line.End = new Vector2(9f, 9f);
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(8f, 9f), line.CurrentEnd.Value);
        }

        [UnityTest]
        public IEnumerator PendingAnimationBeginsWhenTheLineFirstBecomesDrawable()
        {
            BendableLine line = CreateLine();
            line.End = null;
            line.AnimationDuration = 1000f;
            line.AnimateLine(true, true);
            double requestedAt = Time.timeAsDouble;
            Assert.IsFalse(line.TryRefresh());
            yield return null;
            yield return null;
            double elapsed = Time.timeAsDouble - requestedAt;
            Assert.That(elapsed, Is.GreaterThan(0.000002));
            line.AnimationDuration = (float)(elapsed * 0.5);
            line.End = new Vector2(4f, 0f);
            Assert.IsTrue(line.TryRefresh());
            Assert.AreEqual(0f, line.Progress);
        }

        [UnityTest]
        public IEnumerator TemporaryInvalidityPreservesElapsedDrawAndEndpointAnimation()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Sprite sprite = line.Sprite;
            line.AnimationDuration = 1000f;
            line.End = new Vector2(8f, 0f);
            line.AnimateLine(true, true);
            yield return null;
            yield return null;
            Assert.IsTrue(line.TryRefresh());
            float progress = line.Progress;
            Vector2 endpoint = line.CurrentEnd.Value;
            Assert.That(progress, Is.GreaterThan(0f));
            Assert.That(progress, Is.LessThan(1f));
            line.Sprite = null;
            Assert.IsFalse(line.TryRefresh());
            yield return null;
            yield return null;
            line.AnimationDuration *= 0.5f;
            line.Sprite = sprite;
            Assert.IsTrue(line.TryRefresh());
            Assert.That(line.Progress, Is.EqualTo(progress).Within(0.00000001f));
            Assert.That(Vector2.Distance(endpoint, line.CurrentEnd.Value), Is.LessThan(0.000001f));
        }

        [UnityTest]
        public IEnumerator DestroyReleasesOwnedResourcesAndPreservesSpriteTexture()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Material material = line.GetComponent<MeshRenderer>().sharedMaterial;
            Sprite sprite = line.Sprite;
            Texture2D texture = sprite.texture;
            Object.Destroy(line); // UNH-SUPPRESS: Destruction is the lifecycle action under test.
            yield return null;
            yield return null;
            Assert.IsTrue(mesh == null);
            Assert.IsTrue(material == null);
            Assert.IsTrue(sprite != null);
            Assert.IsTrue(texture != null);
        }

        [UnityTest]
        public IEnumerator ReleaseFreesOwnedResourcesAndTheNextRefreshDrawsAgain(
            [Values(false, true)] bool active
        )
        {
            BendableLine line = CreateLine(active);
            line.Control = new Vector2(2f, 3f);
            line.Segments = 5;
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Material material = line.GetComponent<MeshRenderer>().sharedMaterial;
            Vector3[] vertices = mesh.vertices;
            Vector2[] uv = mesh.uv;
            int[] triangles = mesh.triangles;
            Assert.AreEqual(12, vertices.Length);

            line.ReleaseResources();
            Assert.IsTrue(line.GetComponent<MeshFilter>().sharedMesh == null);
            Assert.IsTrue(line.GetComponent<MeshRenderer>().sharedMaterial == null);
            Assert.IsTrue(line.TryRefresh());
            yield return null;
            yield return null;

            Assert.IsTrue(mesh == null);
            Assert.IsTrue(material == null);
            Mesh redrawn = line.GetComponent<MeshFilter>().sharedMesh;
            Assert.IsTrue(redrawn != null);
            Assert.IsTrue(line.GetComponent<MeshRenderer>().sharedMaterial != null);
            CollectionAssert.AreEqual(vertices, redrawn.vertices);
            CollectionAssert.AreEqual(uv, redrawn.uv);
            CollectionAssert.AreEqual(triangles, redrawn.triangles);
            line.ReleaseResources();
            yield return null;
            yield return null;
            Assert.IsTrue(redrawn == null);
        }

        [UnityTest]
        public IEnumerator ReleaseCoversAHostThatWasNeverActive()
        {
            BendableLine line = CreateLine(active: false);
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = Track(line.GetComponent<MeshFilter>().sharedMesh);
            Material material = Track(line.GetComponent<MeshRenderer>().sharedMaterial);
            Object.Destroy(line.gameObject); // UNH-SUPPRESS: Destruction is the lifecycle action under test.
            yield return null;
            yield return null;
            Assert.IsTrue(line == null);
            Assert.IsTrue(mesh != null, "Control: destroying the host alone keeps the mesh.");
            Assert.IsTrue(
                material != null,
                "Control: destroying the host alone keeps the material."
            );
            line.ReleaseResources();
            yield return null;
            yield return null;
            Assert.IsTrue(mesh == null);
            Assert.IsTrue(material == null);
        }

        [UnityTest]
        public IEnumerator ReleasedLineStaysEmptyUntilItsNextChange()
        {
            BendableLine line = CreateLine();
            yield return null;
            yield return null;
            MeshFilter filter = line.GetComponent<MeshFilter>();
            Assert.IsTrue(filter.sharedMesh != null);
            line.ReleaseResources();
            line.ReleaseResources();
            yield return null;
            yield return null;
            Assert.IsTrue(filter.sharedMesh == null);
            line.Thickness = 0.2f;
            yield return null;
            yield return null;
            Assert.IsTrue(filter.sharedMesh != null);
            Assert.That(filter.sharedMesh.vertexCount, Is.GreaterThan(0));
        }

        [Test]
        public void ReleaseForgetsTheDrawnEndpoint()
        {
            BendableLine line = CreateSpeechLine();
            Assert.IsTrue(line.TryRefresh());
            line.AnimationDuration = 1000f;
            line.ReleaseResources();
            line.End = new Vector2(9f, 9f);
            Assert.IsTrue(line.TryRefresh());
            AssertNear(new Vector2(8f, 9f), line.CurrentEnd.Value);
        }

        [UnityTest]
        public IEnumerator ReleasedLineIgnoresTheLossOfItsSprite()
        {
            BendableLine line = CreateLine();
            yield return null;
            yield return null;
            MeshFilter filter = line.GetComponent<MeshFilter>();
            Assert.IsTrue(filter.sharedMesh != null);
            line.ReleaseResources();
            Object.Destroy(line.Sprite); // UNH-SUPPRESS: Sprite destruction is the lifecycle transition under test.
            yield return null;
            yield return null;
            Assert.IsTrue(line.Sprite == null);
            Assert.IsTrue(filter.sharedMesh == null);
            Assert.IsTrue(line.GetComponent<MeshRenderer>().sharedMaterial == null);
        }

        [UnityTest]
        public IEnumerator ReleaseKeepsAMeshAndMaterialAssignedByTheCaller()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            MeshFilter filter = line.GetComponent<MeshFilter>();
            MeshRenderer renderer = line.GetComponent<MeshRenderer>();
            Mesh ownedMesh = filter.sharedMesh;
            Material ownedMaterial = renderer.sharedMaterial;
            Mesh callerMesh = Track(new Mesh());
            Material callerMaterial = Track(new Material(ownedMaterial.shader));
            filter.sharedMesh = callerMesh;
            renderer.sharedMaterial = callerMaterial;
            line.ReleaseResources();
            line.ReleaseResources();
            yield return null;
            yield return null;
            Assert.IsTrue(ownedMesh == null);
            Assert.IsTrue(ownedMaterial == null);
            Assert.IsTrue(callerMesh != null);
            Assert.IsTrue(callerMaterial != null);
            Assert.AreSame(callerMesh, filter.sharedMesh);
            Assert.AreSame(callerMaterial, renderer.sharedMaterial);
        }

        [Test]
        public void ReusesNativeResourcesAndHonorsSortingBounds()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Material material = line.GetComponent<MeshRenderer>().sharedMaterial;
            line.SortingLayerId = int.MaxValue;
            Assert.AreEqual(0, line.SortingLayerId);
            line.SortingOrder = int.MaxValue;
            line.Progress = 0.5f;
            Assert.IsTrue(line.TryRefresh());
            Assert.AreSame(mesh, line.GetComponent<MeshFilter>().sharedMesh);
            Assert.AreSame(material, line.GetComponent<MeshRenderer>().sharedMaterial);
            Assert.AreEqual(short.MaxValue, line.GetComponent<MeshRenderer>().sortingOrder);
        }

        [UnityTest]
        public IEnumerator LinesOfDifferentSizesNeverShareMeshContent()
        {
            BendableLine small = CreateSpeechLine();
            small.Segments = 3;
            Assert.IsTrue(small.TryRefresh());
            Mesh smallMesh = small.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] smallVertices = smallMesh.vertices;
            Vector2[] smallUv = smallMesh.uv;
            int[] smallTriangles = smallMesh.triangles;
            Bounds smallBounds = smallMesh.bounds;
            Assert.AreEqual(8, smallVertices.Length);
            Assert.AreEqual(8, smallUv.Length);
            CollectionAssert.AreEqual(
                new[] { 0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5, 4, 6, 5, 5, 6, 7 },
                smallTriangles
            );

            BendableLine large = CreateLine();
            large.End = new Vector2(90f, 70f);
            large.Segments = 700;
            Assert.IsTrue(large.TryRefresh());
            Mesh largeMesh = large.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreNotSame(smallMesh, largeMesh);
            Vector3[] largeVertices = largeMesh.vertices;
            Assert.AreEqual(1402, largeVertices.Length);
            Assert.AreEqual(4200, largeMesh.triangles.Length);
            AssertSmallMeshIsUnchanged();

            small.Progress = 0.5f;
            Assert.IsTrue(small.TryRefresh());
            Assert.That(smallMesh.bounds, Is.Not.EqualTo(smallBounds));
            small.Progress = 1f;
            Assert.IsTrue(small.TryRefresh());
            AssertSmallMeshIsUnchanged();
            CollectionAssert.AreEqual(largeVertices, largeMesh.vertices);

            large.ReleaseResources();
            yield return null;
            yield return null;
            Assert.IsTrue(largeMesh == null);
            AssertSmallMeshIsUnchanged();

            void AssertSmallMeshIsUnchanged()
            {
                Assert.AreEqual(8, smallMesh.vertexCount);
                Assert.AreEqual(18, (int)smallMesh.GetIndexCount(0));
                CollectionAssert.AreEqual(smallVertices, smallMesh.vertices);
                CollectionAssert.AreEqual(smallUv, smallMesh.uv);
                CollectionAssert.AreEqual(smallTriangles, smallMesh.triangles);
                Assert.AreEqual(smallBounds, smallMesh.bounds);
            }
        }

        [TestCase(50)]
        [TestCase(BendableLine.MaximumSegments)]
        public void WarmRefreshesAndSegmentChangesDoNotAllocate(int largestSegments)
        {
            AllocationProbe.IgnoreWhenUnmeasurable();
            BendableLine line = CreateLine();
            int smallerSegments = largestSegments / 2;
            bool drawn = true;
            TestDelegate refresh = () =>
            {
                line.Segments = largestSegments;
                bool first = line.TryRefresh();
                line.Progress = 0.5f;
                bool repeated = line.TryRefresh();
                line.Segments = smallerSegments;
                bool smaller = line.TryRefresh();
                drawn = drawn && first && repeated && smaller;
            };
            refresh();
            Assert.That(refresh, AllocationIs.Not.AllocatingGCMemory());
            Assert.IsTrue(drawn);
        }

        [Test]
        public void TheNextLineDrawsWithoutAllocatingItsOwnArrays()
        {
            AllocationProbe.IgnoreWhenUnmeasurable();
            BendableLine finished = CreateSpeechLine();
            Assert.IsTrue(finished.TryRefresh());
            finished.ReleaseResources();
            BendableLine next = CreateSpeechLine();
            next.End = null;
            Assert.IsFalse(next.TryRefresh(), "Creates the mesh and material before measuring.");
            Assert.IsTrue(next.GetComponent<MeshFilter>().sharedMesh != null);
            next.End = new Vector2(6f, 5f);
            bool drawn = false;
            TestDelegate firstDraw = () =>
            {
                drawn = next.TryRefresh();
            };
            Assert.That(firstDraw, AllocationIs.Not.AllocatingGCMemory());
            Assert.IsTrue(drawn);
            Assert.AreEqual(102, next.GetComponent<MeshFilter>().sharedMesh.vertexCount);
        }

        [UnityTest]
        public IEnumerator DestroyedTexturesClearCachedGeometry()
        {
            BendableLine line = CreateLine();
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = line.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(line.Sprite.texture); // UNH-SUPPRESS: Texture destruction is the lifecycle transition under test.
            yield return null;
            yield return null;
            Assert.AreEqual(0, mesh.vertexCount);
            Assert.IsFalse(line.TryRefresh());
        }

        [Test]
        public void SpriteSamplingKeepsNeighborColorsOutsideTheAuthoredRegion(
            [Values(FilterMode.Point, FilterMode.Bilinear, FilterMode.Trilinear)] FilterMode filter,
            [Values(1, 4)] int width,
            [Values(false, true)] bool padded,
            [Values(false, true)] bool mipmaps,
            [Values(0f, 4f, 16f)] float mipBias
        )
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Assert.Ignore("Rendered sprite-edge checks require an active graphics device.");
            }
            const int textureSize = 16;
            const int outputSize = 64;
            const int origin = 4;
            Texture2D texture = Track(
                new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, mipmaps)
            );
            texture.filterMode = filter;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.mipMapBias = mipBias;
            Color[] pixels = new Color[textureSize * textureSize];
            int padding = padded ? 1 : 0;
            for (int y = 0; y < textureSize; ++y)
            {
                for (int x = 0; x < textureSize; ++x)
                {
                    bool inside =
                        origin - padding <= x
                        && x < origin + width + padding
                        && origin - padding <= y
                        && y < origin + width + padding;
                    pixels[y * textureSize + x] = inside ? Color.red : Color.green;
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(mipmaps);
            BendableLine line = CreateLine();
            line.Sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(origin, origin, width, width),
                    Vector2.zero,
                    1f,
                    0,
                    SpriteMeshType.FullRect
                )
            );
            Assert.IsTrue(line.TryRefresh());
            Material material = line.GetComponent<MeshRenderer>().sharedMaterial;
            Assert.IsTrue(material.shader.isSupported);
            RenderTexture output = Track(
                new RenderTexture(outputSize, outputSize, 0, RenderTextureFormat.ARGB32)
            );
            Texture2D capture = Track(
                new Texture2D(outputSize, outputSize, TextureFormat.RGBA32, false)
            );
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = output;
                GL.Clear(true, true, Color.clear);
                Graphics.Blit(texture, output, material);
                RenderTexture.active = output;
                capture.ReadPixels(new Rect(0, 0, outputSize, outputSize), 0, 0);
                capture.Apply();
                string captureDirectory = System.Environment.GetEnvironmentVariable(
                    "UH_SPRITE_CAPTURE_DIRECTORY"
                );
                if (!string.IsNullOrWhiteSpace(captureDirectory))
                {
                    Directory.CreateDirectory(captureDirectory);
                    string capturePath = Path.Combine(
                        captureDirectory,
                        $"{filter}-{width}-{padded}-{mipmaps}-{mipBias}.png"
                    );
                    File.WriteAllBytes(capturePath, capture.EncodeToPNG());
                }
                int first = origin * outputSize / textureSize;
                int end = (origin + width) * outputSize / textureSize;
                for (int y = first; y < end; ++y)
                {
                    for (int x = first; x < end; ++x)
                    {
                        Color pixel = capture.GetPixel(x, y);
                        Assert.That(
                            pixel.r,
                            Is.GreaterThan(0.98f),
                            $"red at ({x},{y}) on {SystemInfo.graphicsDeviceType}"
                        );
                        Assert.That(
                            pixel.g,
                            Is.LessThan(0.02f),
                            $"neighbor green at ({x},{y}) on {SystemInfo.graphicsDeviceType}"
                        );
                    }
                }
                Assert.That(capture.GetPixel(first - 1, first).a, Is.LessThan(0.02f));
                Assert.That(capture.GetPixel(end, first).a, Is.LessThan(0.02f));
            }
            finally
            {
                RenderTexture.active = previous;
                output.Release();
            }
        }

        private BendableLine CreateSpeechLine()
        {
            BendableLine line = CreateLine();
            line.Start = new Vector2(1f, 0f);
            line.End = new Vector2(6f, 5f);
            line.Control = new Vector2(6f, -1f);
            line.Thickness = 0.5f;
            line.AnimationEase = MotionCurve.QuadraticOut;
            return line;
        }

        private BendableLine CreateLine(bool active = true)
        {
            GameObject host = Track(new GameObject(nameof(BendableLineTests)));
            host.SetActive(active);
            BendableLine line = host.AddComponent<BendableLine>();
            Texture2D texture = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            line.Sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(0, 0, 2, 2),
                    Vector2.zero,
                    1f,
                    0,
                    SpriteMeshType.FullRect
                )
            );
            line.Start = Vector2.zero;
            line.End = new Vector2(4f, 0f);
            line.Progress = 1f;
            return line;
        }
    }
}
