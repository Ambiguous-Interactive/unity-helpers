// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// The fixture deliberately declares a shape Unity does not serialize.
#pragma warning disable WUH002

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes.Odin.ValidateAssignment
{
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    using System.Collections.Generic;
    using Sirenix.OdinInspector;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    /// <summary>
    /// Test target for ValidateAssignment on Dictionary fields.
    /// </summary>
    internal sealed class OdinValidateAssignmentDictionaryTarget : SerializedScriptableObject
    {
        [ValidateAssignment]
        public Dictionary<string, int> validateDictionary;
    }
#endif
}
