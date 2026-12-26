// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Serializable]
    internal sealed class StackedShowIfNested
    {
        public bool inner;

        public bool other;

        [WShowIf(nameof(inner))]
        [WShowIf(nameof(other))]
        public int dependent;
    }
}
