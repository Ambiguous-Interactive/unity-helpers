// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes.Odin.ShowIf
{
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    using Sirenix.OdinInspector;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    /// <summary>
    /// Base type whose conditional field is private, with a drawer between its two conditions.
    /// </summary>
    internal abstract class OdinShowIfPrivateBase : SerializedScriptableObject
    {
        public const string HiddenField = nameof(_hidden);

        public float Hidden => _hidden;

        public bool first;

        public bool second;

        [WShowIf(nameof(first))]
        [Range(0f, 10f)]
        [WShowIf(nameof(second))]
        [SerializeField]
        private float _hidden;
    }
#endif
}
