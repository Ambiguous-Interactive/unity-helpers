// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Math
{
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Math;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SecondCacheTrialFailureTests
    {
        [Test]
        public void NewFailingTestFailsTheJob()
        {
            Assert.That(
                SecondCacheTrial.DoubleAndAddOne(20),
                Is.EqualTo(40),
                "Expected trial failure."
            );
        }
    }
}
