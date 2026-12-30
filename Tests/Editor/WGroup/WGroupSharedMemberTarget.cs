// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class WGroupSharedMemberTarget : ScriptableObject
    {
        internal const string Combat = "Combat";
        internal const string Primary = "Primary";
        internal const string Secondary = "Secondary";
        internal const string Summary = "Summary";

        [SerializeField]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true)]
        [WGroup(Primary, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        [WGroup(Secondary, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        [WGroup(Summary, autoIncludeCount: 0)]
        internal int cost = 1;

        [SerializeField]
        [WGroup(Summary, autoIncludeCount: 0)]
        [WGroup(Secondary, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        [WGroup(Primary, autoIncludeCount: 0, collapsible: true, parentGroup: Combat)]
        [WGroup(Combat, autoIncludeCount: 0, collapsible: true)]
        internal int damage = 2;
    }
#endif
}
