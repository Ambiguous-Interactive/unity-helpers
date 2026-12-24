// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System;
    using UnityEditor;

    /// <summary>Refuses to delete a fixture's staged profile asset.</summary>
    public sealed class SpriteProfileStagingDeleteProcessor : AssetModificationProcessor
    {
        internal static string RefusedPathPrefix { get; set; }

        internal static string RefusedPath { get; private set; }

        internal static void Reset()
        {
            RefusedPathPrefix = null;
            RefusedPath = null;
        }

        private static AssetDeleteResult OnWillDeleteAsset(
            string assetPath,
            RemoveAssetOptions options
        )
        {
            if (
                RefusedPathPrefix == null
                || !assetPath.StartsWith(RefusedPathPrefix, StringComparison.Ordinal)
            )
            {
                return AssetDeleteResult.DidNotDelete;
            }
            RefusedPath = assetPath;
            return AssetDeleteResult.FailedDelete;
        }
    }
#endif
}
