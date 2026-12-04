// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    internal static class ResolutionRefreshRate
    {
        internal static int RoundToWholeHertz(uint numerator, uint denominator)
        {
            if (denominator == 0)
            {
                return 0;
            }

            double rounded = System.Math.Round((double)numerator / denominator);
            return (int)System.Math.Min(rounded, int.MaxValue);
        }
    }
}
