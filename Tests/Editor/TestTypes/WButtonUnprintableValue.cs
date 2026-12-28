// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;

    public struct WButtonUnprintableValue
    {
        public int amount;

        public override string ToString()
        {
            throw new InvalidOperationException(nameof(ToString));
        }
    }
}
