// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal abstract class StackedShowIfBase : ScriptableObject
    {
        public const string PrivateField = nameof(_inherited);

        protected const string InheritedProperty = nameof(AllowInherited);

        public int Inherited => _inherited;

        private bool AllowInherited => first;

        public bool first;

        [WShowIf(nameof(CanShowInherited))]
        public int inheritedMethod;

        [SerializeField]
        [WShowIf(nameof(AllowInherited))]
        private int _inherited;

        private bool CanShowInherited()
        {
            return first;
        }
    }
}
