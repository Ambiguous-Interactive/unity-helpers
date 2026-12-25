// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Sprites;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SpriteSheetRegionTests
    {
        [TestCase(0f, 0f, true, TestName = "Region.SameScale.SamePlace.Same")]
        [TestCase(1f, 0f, false, TestName = "Region.SameScale.OnePixelRight.Other")]
        [TestCase(0f, -1f, false, TestName = "Region.SameScale.OnePixelDown.Other")]
        [TestCase(0.5f, 0f, false, TestName = "Region.SameScale.HalfPixel.Other")]
        public void OffsetNamesAnotherSpriteAtTheSameScale(float x, float y, bool expected)
        {
            string first = SpriteSheetRegion.Describe(new Rect(8, 16, 4, 6), Vector2.one);
            string second = SpriteSheetRegion.Describe(new Rect(8 + x, 16 + y, 4, 6), Vector2.one);

            Assert.That(SpriteSheetRegion.IsSame(first, second), Is.EqualTo(expected));
            Assert.That(SpriteSheetRegion.IsSame(second, first), Is.EqualTo(expected));
        }

        [TestCase(50f, 25f, true, TestName = "Region.HalfSize.SamePlace.Same")]
        [TestCase(51f, 25f, true, TestName = "Region.HalfSize.RoundedUp.Same")]
        [TestCase(50f, 26f, true, TestName = "Region.HalfSize.WiderByRounding.Same")]
        [TestCase(52f, 25f, false, TestName = "Region.HalfSize.NextPixel.Other")]
        [TestCase(75f, 25f, false, TestName = "Region.HalfSize.NextSprite.Other")]
        public void SmallerImportNamesTheSameSprite(float x, float width, bool expected)
        {
            string full = SpriteSheetRegion.Describe(new Rect(101, 40, 51, 20), Vector2.one);
            string half = SpriteSheetRegion.Describe(
                new Rect(x, 20, width, 10),
                new Vector2(2f, 2f)
            );

            Assert.That(SpriteSheetRegion.IsSame(full, half), Is.EqualTo(expected));
            Assert.That(SpriteSheetRegion.IsSame(half, full), Is.EqualTo(expected));
        }

        [TestCase("", "", true)]
        [TestCase("", "0,0,1,1,1,1", false)]
        [TestCase("0,0,1,1", "0,0,1,1,1,1", false)]
        [TestCase("a,0,1,1,1,1", "0,0,1,1,1,1", false)]
        [TestCase("other", "other", true)]
        [TestCase("NaN,NaN,1,1,1,1", "0,0,1,1,1,1", false)]
        [TestCase("0,0,1,1,1,NaN", "0,0,1,1,1,1", false)]
        [TestCase("0,0,Infinity,Infinity,1,1", "0,0,1,1,1,1", false)]
        public void TextThatNamesNoRectangleMatchesOnlyItself(
            string first,
            string second,
            bool expected
        )
        {
            Assert.That(SpriteSheetRegion.IsSame(first, second), Is.EqualTo(expected));
        }
    }
#endif
}
