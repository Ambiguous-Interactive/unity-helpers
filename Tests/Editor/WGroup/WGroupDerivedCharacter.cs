// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.WGroup
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class WGroupDerivedCharacter : WGroupCharacterBase
    {
        internal const string Attacks = "Attacks";

        [
            SerializeField,
            WGroup(Attacks, autoIncludeCount: 1, collapsible: true, parentGroup: Combat)
        ]
        internal int cost = 2;

        [SerializeField]
        internal int[] damage = { 4, 6 };

        [SerializeField]
        internal int speed = 9;
    }
#endif
}
