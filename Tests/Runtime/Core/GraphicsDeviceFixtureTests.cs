// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_5_3_OR_NEWER
    using NUnit.Framework;
    using NUnit.Framework.Interfaces;
    using UnityEngine;
    using UnityEngine.Rendering;
    using WallstopStudios.UnityHelpers.TestSupport;

    [TestFixture]
    [RequiresGraphicsDevice]
    public sealed class GraphicsDeviceFixtureTests
    {
        [OneTimeSetUp]
        public void CheckDeviceBeforeFixture()
        {
            Assert.AreNotEqual(GraphicsDeviceType.Null, SystemInfo.graphicsDeviceType);
        }

        [Test]
        public void ClassGuardProtectsSetup()
        {
            Assert.AreEqual(RunState.Runnable, GraphicsDevice.State);
        }

        [Test]
        public void ClassGuardAlsoProtectsOtherMethods()
        {
            Assert.AreNotEqual(GraphicsDeviceType.Null, SystemInfo.graphicsDeviceType);
        }
    }
#endif
}
