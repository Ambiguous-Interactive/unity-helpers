// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class CollapsibleDefaultAsset : ScriptableObject
    {
        [WGroup("DefaultGroup", collapsible: true)]
        public int first;

        /// <summary>Provides the first field that the group can include by default.</summary>
        public int second;

        /// <summary>Provides a second field beyond a limit of one additional field.</summary>
        public int third;
    }
}
