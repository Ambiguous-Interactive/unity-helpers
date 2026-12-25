// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Enum.Generator.Tests
{
    /// <summary>Implemented by the compiled fixture, which passes its own enum type to a probe.</summary>
    public interface IEnumBridge
    {
        void Accept(IEnumProbe probe);
    }
}
