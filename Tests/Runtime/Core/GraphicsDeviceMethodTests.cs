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
    public sealed class GraphicsDeviceMethodTests
    {
        [SetUp]
        public void CheckDeviceBeforeBody()
        {
            Assert.AreNotEqual(GraphicsDeviceType.Null, SystemInfo.graphicsDeviceType);
        }

        [Test]
        [RequiresGraphicsDevice]
        public void MethodGuardProtectsSetup()
        {
            GraphicsDevice.IgnoreWhenMissing();
            Assert.AreEqual(RunState.Runnable, GraphicsDevice.State);
        }
    }
#endif
}
