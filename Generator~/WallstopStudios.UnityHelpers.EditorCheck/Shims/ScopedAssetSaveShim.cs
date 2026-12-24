// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
    using UnityEngine;

    internal static class ScopedAssetSave
    {
        internal static bool TrySave(Object asset, out string error)
        {
            error = null;
            return false;
        }

        internal static bool SaveOrWarn(Object asset)
        {
            return false;
        }
    }
}
