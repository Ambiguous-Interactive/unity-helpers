// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class WGroupSharedAnchorTarget : ScriptableObject
    {
        internal const string Character = "Character";
        internal const string Combat = "Combat";
        internal const string Primary = "Primary";
        internal const string Secondary = "Secondary";

        [SerializeField]
        [WGroup(Character, autoIncludeCount: 0)]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true, parentGroup: Character)]
        [WGroup(Primary, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        [WGroup(Secondary, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        internal int cost = 1;

        [SerializeField, WGroup(Primary, autoIncludeCount: 0, collapsible: true)]
        internal int damage = 2;

        [SerializeField, WGroup(Secondary, autoIncludeCount: 0, collapsible: true)]
        internal int range = 3;

        [SerializeField]
        internal int outside = 4;
    }
#endif
}
