// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    public class AttributedPropertyBase
    {
        [RuntimeMarker]
        public static int MarkedStaticProperty { get; set; }

        [RuntimeMarker]
        public int MarkedBaseProperty { get; set; }

        public int UnmarkedBaseProperty { get; set; }
    }
}
