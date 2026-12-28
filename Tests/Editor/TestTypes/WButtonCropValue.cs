// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using UnityEngine;

    public struct WButtonCropValue
    {
        public readonly int version;
        public Rect area;

        public WButtonCropValue(int version)
        {
            this.version = version;
            area = default;
        }
    }
}
