// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using UnityEngine;

    public struct WButtonCropValue
    {
        public int Version => 0 < version ? version : throw new InvalidOperationException();

        public readonly int version;
        public Rect area;

        public WButtonCropValue(int version)
        {
            this.version = version;
            area = default;
        }
    }
}
