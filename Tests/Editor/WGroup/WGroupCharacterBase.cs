// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal class WGroupCharacterBase : ScriptableObject
    {
        internal const string Character = "Character";
        internal const string Combat = "Combat";

        [field: SerializeField, WGroup(Character, autoIncludeCount: 0)]
        internal int Identity { get; private set; } = 7;

        [
            SerializeField,
            WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)
        ]
        internal int armor = 3;
    }
#endif
}
