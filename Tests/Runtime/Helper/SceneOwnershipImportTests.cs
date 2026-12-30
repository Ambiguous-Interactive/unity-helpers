// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Helper.Project;

    /// <summary>Checks how callers bind their own scene helpers after a package update.</summary>
    [TestFixture]
    [Category("Fast")]
    public sealed class SceneOwnershipImportTests : CommonTestBase
    {
        /// <summary>Checks both extension and static calls with the general helper namespace in scope.</summary>
        [Test]
        public void GeneralHelpersLeaveProjectSceneCallsUnambiguous()
        {
            GameObject root = NewGameObject(nameof(SceneHelper));
            GameObject owner = NewGameObject(nameof(SceneOwnership));

            (GameObject Root, GameObject Owner) extension = root.KeepInSceneOf(owner);
            (GameObject Root, GameObject Owner) direct = SceneOwnership.KeepInSceneOf(root, owner);

            Assert.AreSame(root, extension.Root);
            Assert.AreSame(owner, extension.Owner);
            Assert.AreSame(root, direct.Root);
            Assert.AreSame(owner, direct.Owner);
        }
    }
}
