// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace Unity.Profiling
{
    /// <summary>Stands in for one collected Unity counter value.</summary>
    internal readonly struct ProfilerRecorderSample
    {
        internal long Value { get; }

        internal ProfilerRecorderSample(long value)
        {
            Value = value;
        }
    }
}
