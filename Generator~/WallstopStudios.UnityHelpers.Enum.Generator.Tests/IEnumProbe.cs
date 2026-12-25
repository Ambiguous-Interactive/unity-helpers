// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Enum.Generator.Tests
{
    using System;

    /// <summary>Test code that runs on an enum type known only after its fixture is compiled.</summary>
    public interface IEnumProbe
    {
        void Run<T>(Type helpers)
            where T : unmanaged, Enum;
    }
}
