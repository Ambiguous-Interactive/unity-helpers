// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class ListShowIfTarget : ScriptableObject
    {
        [field: SerializeField]
        public bool SameFlag { get; set; }

        [field: SerializeField]
        public bool ReadFlag { get; set; }

        public bool RootComputed => rootOnly;

        public bool flag;

        public bool rootOnly;

        public List<ListShowIfElement> items = new();

        public ListShowIfLeaf single = new();

        [WShowIf(nameof(flag))]
        public List<int> values = new();
    }
}
