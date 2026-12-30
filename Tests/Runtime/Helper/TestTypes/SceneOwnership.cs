// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper.Project
{
    using UnityEngine;

    // A project's existing extension must still bind when it imports general helpers.
    internal static class SceneOwnership
    {
        internal static (GameObject Root, GameObject Owner) KeepInSceneOf(
            this GameObject root,
            GameObject owner
        )
        {
            return (root, owner);
        }
    }
}
