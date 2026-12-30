// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class WGroupRepeatedChainTarget : ScriptableObject
    {
        internal const string Character = "Character";
        internal const string Combat = "Combat";
        internal const string Attacks = "Attacks";

        [SerializeField]
        [WGroup(Character, autoIncludeCount: 0)]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)]
        internal int armor = 1;

        [SerializeField]
        [WGroup(Character, autoIncludeCount: 0)]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)]
        internal int block = 2;

        [SerializeField]
        [WGroup(Character, autoIncludeCount: 0)]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)]
        [WGroup(Attacks, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        internal int cost = 3;

        [SerializeField]
        [WGroup(Attacks, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)]
        [WGroup(Character, autoIncludeCount: 0)]
        internal int damage = 4;

        [SerializeField]
        [WGroup(Character, autoIncludeCount: 1)]
        [WGroup(Attacks, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        internal int range = 5;

        [SerializeField, HideInInspector]
        internal int hidden = 6;

        [SerializeField]
        internal int speed = 7;

        [SerializeField]
        internal int outside = 8;
    }
#endif
}
