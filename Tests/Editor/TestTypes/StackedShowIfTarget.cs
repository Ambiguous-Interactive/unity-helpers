// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class StackedShowIfTarget : ScriptableObject
    {
        public const string MissingMember = "NoSuchMember";

        public bool first;

        public bool second;

        public bool third;

        public int level;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        public int two;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        [WShowIf(nameof(third))]
        public int three;

        [WShowIf(nameof(level), WShowIfComparison.GreaterThan, 5)]
        [WShowIf(nameof(level), WShowIfComparison.LessThanOrEqual, 10)]
        public int band;

        [WShowIf(MissingMember)]
        [WShowIf(nameof(first))]
        public int withMissing;

        [WShowIf(nameof(first))]
        [Range(0f, 10f)]
        [WShowIf(nameof(second))]
        public float ranged;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        [DrawProbe]
        public int probed;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        public List<int> list = new();

        public StackedShowIfNested nested = new();
    }
}
