// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace Unity.Profiling
{
    using System;
    using System.Collections.Generic;

    /// <summary>Stands in for the Unity recorder, with values that a test supplies at the end of each frame.</summary>
    /// <remarks>
    /// Follows the documented wrap-around contract: <see cref="Count"/> is the index of the next
    /// sample to be collected in a round-robin buffer.
    /// </remarks>
    internal readonly struct ProfilerRecorder : IDisposable
    {
        internal static int LiveCount => Live.Count;

        internal static HashSet<string> AbsentCounters { get; } = new(StringComparer.Ordinal);

        private static readonly List<Ring> Live = new();

        internal bool Valid => Live.Contains(_ring);

        internal int Capacity => _ring.Values.Length;

        internal int Count => _ring.Next;

        internal bool WrappedAround => _ring.Wrapped;

        private readonly Ring _ring;

        private ProfilerRecorder(Ring ring)
        {
            _ring = ring;
        }

        internal static ProfilerRecorder StartNew(
            ProfilerCategory category,
            string name,
            int capacity,
            ProfilerRecorderOptions options
        )
        {
            if (AbsentCounters.Contains(name))
            {
                return default;
            }
            Ring ring = new(name, capacity);
            Live.Add(ring);
            return new ProfilerRecorder(ring);
        }

        internal static void Collect(string name, long value)
        {
            foreach (Ring ring in Live)
            {
                if (string.Equals(ring.Name, name, StringComparison.Ordinal))
                {
                    ring.Add(value);
                }
            }
        }

        public void Dispose()
        {
            Live.Remove(_ring);
        }

        internal void Stop() { }

        internal ProfilerRecorderSample GetSample(int index)
        {
            return new ProfilerRecorderSample(_ring.Values[index]);
        }

        private sealed class Ring
        {
            internal string Name { get; }

            internal long[] Values { get; }

            internal int Next { get; private set; }

            internal bool Wrapped { get; private set; }

            internal Ring(string name, int capacity)
            {
                Name = name;
                Values = new long[capacity];
            }

            internal void Add(long value)
            {
                Values[Next] = value;
                ++Next;
                if (Next == Values.Length)
                {
                    Next = 0;
                    Wrapped = true;
                }
            }
        }
    }
}
