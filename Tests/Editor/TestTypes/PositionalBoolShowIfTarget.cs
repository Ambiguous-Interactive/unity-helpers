// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class PositionalBoolShowIfTarget : ScriptableObject
    {
        public bool flag;

        [WShowIf(nameof(flag))]
        public int plain;

        [WShowIf(nameof(flag), true)]
        public int positionalTrue;

        [WShowIf(nameof(flag), false)]
        public int positionalFalse;

        [WShowIf(nameof(flag), inverse: true)]
        public int namedInverse;

        [WShowIf(nameof(flag), WShowIfComparison.Equal, true)]
        public int equalTrue;

        [WShowIf(nameof(flag), WShowIfComparison.Equal, false)]
        public int equalFalse;
    }
}
