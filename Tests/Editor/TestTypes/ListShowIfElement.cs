// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Serializable]
    internal sealed class ListShowIfElement
    {
        public bool SameFlag => flag;

        public bool flag;

        [WShowIf(nameof(flag))]
        public int dependent;

        [WShowIf(nameof(SameFlag))]
        public int dependentOnProperty;

        [WShowIf(nameof(ListShowIfTarget.rootOnly))]
        public int dependentOnRoot;

        [WShowIf(nameof(flag))]
        public List<int> values = new();

        public List<ListShowIfLeaf> leaves = new();
    }
}
