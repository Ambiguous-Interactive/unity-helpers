// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class WGroupRepeatedChildTarget : ScriptableObject
    {
        internal const string Character = "Character";
        internal const string Combat = "Combat";

        [SerializeField, WGroup(Character, autoIncludeCount: 2)]
        internal int identity = 5;

        [
            SerializeField,
            WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)
        ]
        internal int armor = 6;

        [
            SerializeField,
            WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: "character")
        ]
        internal int cost = 7;

        [SerializeField, HideInInspector]
        internal int hidden = 8;

        [SerializeField]
        internal int speed = 9;

        [SerializeField]
        internal int outside = 10;
    }
#endif
}
