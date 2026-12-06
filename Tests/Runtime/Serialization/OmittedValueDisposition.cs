// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;

    public enum OmittedValueDisposition
    {
        [Obsolete("Classify every inventory row.")]
        Unknown = 0,
        Matches = 1,
        Defect = 2,
        SupportGap = 3,
        Deliberate = 4,
    }
}
