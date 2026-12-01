// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// The fixture deliberately declares a shape Unity does not serialize.
#pragma warning disable WUH002

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes.Odin.ReadOnly
{
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    using System.Collections.Generic;
    using Sirenix.OdinInspector;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    /// <summary>
    /// Test target for WReadOnly attribute on Dictionary field with Odin Inspector.
    /// </summary>
    internal sealed class OdinReadOnlyDictionaryTarget : SerializedScriptableObject
    {
        [WReadOnly]
        public Dictionary<string, int> readOnlyDictionary;
    }
#endif
}
