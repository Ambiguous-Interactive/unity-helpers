// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class MinMaxRangeTarget : ScriptableObject
    {
        [WMinMaxRange(0f, 10f)]
        public Vector2 range;

        [WMinMaxRange(0f, 10f)]
        [WReadOnly]
        public Vector2 rangeFirst;

        [WReadOnly]
        [WMinMaxRange(0f, 10f)]
        public Vector2 readOnlyFirst;

        [WMinMaxRange(0.5f, 10.5f)]
        public Vector2Int whole;

        [WMinMaxRange(0.2f, 0.8f)]
        public Vector2Int noWholeNumber;

        [WMinMaxRange(0f, 10f)]
        public List<Vector2> list = new();

        [WMinMaxRange(0f, 10f)]
        public float wrongType;

        [WMinMaxRange(float.NaN, 10f)]
        public Vector2 nanBound;
    }
}
