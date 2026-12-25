// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEditor;

    /// <summary>Refuses to delete the assets a fixture names, as a locked file would.</summary>
    public sealed class AssetDeleteDenialProcessor : AssetModificationProcessor
    {
        internal static HashSet<string> DeniedPaths { get; } = new(StringComparer.Ordinal);

        private static AssetDeleteResult OnWillDeleteAsset(
            string assetPath,
            RemoveAssetOptions options
        )
        {
            return DeniedPaths.Contains(assetPath)
                ? AssetDeleteResult.FailedDelete
                : AssetDeleteResult.DidNotDelete;
        }
    }
#endif
}
