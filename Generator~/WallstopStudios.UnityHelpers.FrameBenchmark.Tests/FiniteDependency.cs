// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    /// <summary>Supplies the finite check without Unity math dependencies.</summary>
    internal static class FiniteDependency
    {
        internal static bool IsFinite(this double value)
        {
            return double.IsFinite(value);
        }
    }
}
