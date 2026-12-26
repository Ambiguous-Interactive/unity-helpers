// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Serializable]
    internal sealed class ListShowIfElement
    {
        public bool SameFlag => flag;

        public int Calls { get; private set; }

        public bool flag;

        [WShowIf(nameof(flag))]
        public int dependent;

        [WMinMaxRange(0f, 10f)]
        [WShowIf(nameof(flag))]
        public Vector2 rangeFirst;

        [WShowIf(nameof(flag))]
        [WMinMaxRange(0f, 10f)]
        public Vector2 conditionFirst;

        [WShowIf(nameof(SameFlag))]
        public int dependentOnProperty;

        [WShowIf(nameof(ReadFlag))]
        public int dependentOnMethod;

        [WShowIf(nameof(SameFlag))]
        [WShowIf(nameof(ListShowIfTarget.rootOnly))]
        public int dependentOnBoth;

        [WShowIf(nameof(ListShowIfTarget.RootComputed))]
        public int dependentOnRootProperty;

        [WShowIf(nameof(ListShowIfTarget.rootOnly))]
        public int dependentOnRoot;

        [WShowIf(nameof(flag))]
        public List<int> values = new();

        public List<ListShowIfLeaf> leaves = new();

        public bool ReadFlag()
        {
            ++Calls;
            return flag;
        }

        public bool ReadFlag<T>()
        {
            return !flag;
        }

        public bool ReadFlag(int index)
        {
            return !flag;
        }

        public bool RootComputed<T>()
        {
            return !flag;
        }
    }
}
