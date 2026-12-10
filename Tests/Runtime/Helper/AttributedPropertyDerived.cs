// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    public class AttributedPropertyDerived : AttributedPropertyBase
    {
        [RuntimeMarker]
        public int MarkedDerivedProperty { get; set; }

        public int UnmarkedDerivedProperty { get; set; }
    }
}
