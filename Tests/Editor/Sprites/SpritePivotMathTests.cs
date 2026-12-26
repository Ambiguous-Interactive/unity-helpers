// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Sprites;

    [TestFixture]
    public sealed class SpritePivotMathTests
    {
        [TestCase((int)SpriteAlignment.Center, true)]
        [TestCase((int)SpriteAlignment.TopLeft, true)]
        [TestCase((int)SpriteAlignment.TopCenter, true)]
        [TestCase((int)SpriteAlignment.TopRight, true)]
        [TestCase((int)SpriteAlignment.LeftCenter, true)]
        [TestCase((int)SpriteAlignment.RightCenter, true)]
        [TestCase((int)SpriteAlignment.BottomLeft, true)]
        [TestCase((int)SpriteAlignment.BottomCenter, true)]
        [TestCase((int)SpriteAlignment.BottomRight, true)]
        [TestCase((int)SpriteAlignment.Custom, true)]
        [TestCase(-1, false)]
        [TestCase(10, false)]
        [TestCase(int.MinValue, false)]
        [TestCase(int.MaxValue, false)]
        public void SpriteAlignmentsAcceptOnlyTheSupportedNamedValues(int alignment, bool expected)
        {
            bool actual = SpritePivotCopierAPI.IsSupportedAlignment(alignment);
            Assert.AreEqual(expected, actual);
        }

        [TestCase((int)SpriteAlignment.Center, 0.5f, 0.5f)]
        [TestCase((int)SpriteAlignment.TopLeft, 0f, 1f)]
        [TestCase((int)SpriteAlignment.TopCenter, 0.5f, 1f)]
        [TestCase((int)SpriteAlignment.TopRight, 1f, 1f)]
        [TestCase((int)SpriteAlignment.LeftCenter, 0f, 0.5f)]
        [TestCase((int)SpriteAlignment.RightCenter, 1f, 0.5f)]
        [TestCase((int)SpriteAlignment.BottomLeft, 0f, 0f)]
        [TestCase((int)SpriteAlignment.BottomCenter, 0.5f, 0f)]
        [TestCase((int)SpriteAlignment.BottomRight, 1f, 0f)]
        [TestCase((int)SpriteAlignment.Custom, 0.2f, 0.3f)]
        public void OnlyACustomAlignmentUsesTheStoredPivot(int alignment, float x, float y)
        {
            Assert.AreEqual(
                new Vector2(x, y),
                SpritePivotCopierAPI.ResolvePivot(alignment, new Vector2(0.2f, 0.3f))
            );
        }

        [TestCase(2f, 3f, 8f, 12f, 0.25f, 0.25f)]
        [TestCase(0f, 0f, 8f, 12f, 0f, 0f)]
        [TestCase(8f, 12f, 8f, 12f, 1f, 1f)]
        [TestCase(-8f, 24f, 8f, 12f, -1f, 2f)]
        public void NormalizesEachAxisWithoutClampingAuthoredPivots(
            float x,
            float y,
            float width,
            float height,
            float expectedX,
            float expectedY
        )
        {
            Assert.IsTrue(
                SpritePivotCopierAPI.TryNormalizePivot(
                    new Vector2(x, y),
                    new Vector2(width, height),
                    out Vector2 result
                )
            );
            Assert.AreEqual(new Vector2(expectedX, expectedY), result);
        }

        [TestCase(0f, 1f, 0f, 1f)]
        [TestCase(0f, 1f, 1f, 0f)]
        [TestCase(0f, 1f, -1f, 1f)]
        [TestCase(float.NaN, 1f, 1f, 1f)]
        [TestCase(0f, float.PositiveInfinity, 1f, 1f)]
        [TestCase(0f, 1f, float.PositiveInfinity, 1f)]
        [TestCase(0f, 1f, 1f, float.NaN)]
        [TestCase(float.MaxValue, 1f, float.Epsilon, 1f)]
        public void RefusesMalformedOrUnrepresentableCoordinates(
            float x,
            float y,
            float width,
            float height
        )
        {
            Assert.IsFalse(
                SpritePivotCopierAPI.TryNormalizePivot(
                    new Vector2(x, y),
                    new Vector2(width, height),
                    out Vector2 result
                )
            );
            Assert.AreEqual(Vector2.zero, result);
        }
    }
}
