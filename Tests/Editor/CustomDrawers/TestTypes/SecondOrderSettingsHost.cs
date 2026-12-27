// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.CustomDrawers.TestTypes
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Math;

    internal sealed class SecondOrderSettingsHost : ScriptableObject
    {
        public SecondOrderSettings tuning = new();

        [SerializeReference]
        public SecondOrderSettings optional;

        public SecondOrderSettings[] alternatives = { new(1f), new(3f, 0.3f, 0.5f) };
    }
#endif
}
