// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Diagnostics;
    using Unity.Profiling;

    /// <summary>Samples wall-clock and profiler frame times over a start and stop window.</summary>
    /// <remarks>
    /// Call <see cref="Sample"/> once per frame between <see cref="Start"/> and
    /// <see cref="TryStop"/> to collect the series, or <see cref="TrySample"/> to also read each
    /// frame as it happens. The render-thread and GPU series stay empty
    /// when Unity provides no samples for them, such as in batch mode without graphics. Sampling
    /// allocates no managed memory per frame; the recorders exist only while running, so an idle
    /// sampler pays nothing.
    /// </remarks>
    public sealed class FrameBenchmark : IDisposable
    {
        /// <summary>The default maximum number of frames retained per series.</summary>
        public const int DefaultCapacity = 4096;

        /// <summary>The maximum number of frames retained per series.</summary>
        public const int MaximumCapacity = 1048576;

        internal const int CounterDelayFrames = 4;

        /*
         * Every new counter value moves the recorder's write position, which is how an old value is
         * told from a new one. A ring of one slot has a position that never moves, and a ring no
         * longer than the delay cannot tell when the values from before the window have passed.
         */
        private const int MinimumRecorderCapacity = 16;
        private const long NanosecondsPerSecond = 1_000_000_000;
        private const long MaximumCounterNanoseconds = 60 * NanosecondsPerSecond;

        /// <summary>Gets a value indicating whether sampling is active.</summary>
        public bool Running { get; private set; }

        private readonly int _capacity;
        private readonly double[] _wallSamples;
        private readonly double[] _mainThreadSamples;
        private readonly double[] _renderThreadSamples;
        private readonly double[] _gpuSamples;
        private int _wallCount;
        private int _mainThreadCount;
        private int _renderThreadCount;
        private int _gpuCount;
        private int _mainThreadPosition;
        private int _renderThreadPosition;
        private int _gpuPosition;
        private (long MainThread, long RenderThread, long Gpu) _rejectedCounterSamples;
        private long _nextIndex;
        private long _lastTimestamp;
        private ProfilerRecorder _mainThreadRecorder;
        private ProfilerRecorder _renderThreadRecorder;
        private ProfilerRecorder _gpuRecorder;

        /// <summary>Creates a sampler retaining at most the given number of frames per series.</summary>
        /// <param name="capacity">The maximum number of frames retained per series.</param>
        /// <remarks>The capacity is clamped to the range 1 to <see cref="MaximumCapacity"/>.</remarks>
        public FrameBenchmark(int capacity = DefaultCapacity)
        {
            int clampedCapacity = capacity;
            if (clampedCapacity < 1)
            {
                clampedCapacity = 1;
            }
            if (MaximumCapacity < clampedCapacity)
            {
                clampedCapacity = MaximumCapacity;
            }
            _capacity = clampedCapacity;
            _wallSamples = new double[clampedCapacity];
            _mainThreadSamples = new double[clampedCapacity];
            _renderThreadSamples = new double[clampedCapacity];
            _gpuSamples = new double[clampedCapacity];
        }

        internal static bool TryGetCounterSeconds(long nanoseconds, out double seconds)
        {
            if (nanoseconds <= 0 || MaximumCounterNanoseconds < nanoseconds)
            {
                seconds = default;
                return false;
            }
            seconds = (double)nanoseconds / NanosecondsPerSecond;
            return true;
        }

        private static FrameTimeSummary CreateSummary(double[] samples, int count)
        {
            if (count <= 0)
            {
                return default;
            }
            ReadOnlySpan<double> retained = new ReadOnlySpan<double>(samples, 0, count);
            bool created = FrameTimeSummary.TryCreate(retained, out FrameTimeSummary summary);
            return created ? summary : default;
        }

        /// <summary>Starts sampling, discarding any window already in progress.</summary>
        public void Start()
        {
            if (Running)
            {
                StopRecorders();
            }
            Running = false;
            _wallCount = 0;
            _mainThreadCount = 0;
            _renderThreadCount = 0;
            _gpuCount = 0;
            _mainThreadPosition = -1;
            _renderThreadPosition = -1;
            _gpuPosition = -1;
            _rejectedCounterSamples = default;
            _nextIndex = 0;
            int recorderCapacity = Math.Max(_capacity, MinimumRecorderCapacity);
            try
            {
                _mainThreadRecorder = ProfilerRecorder.StartNew(
                    ProfilerCategory.Internal,
                    "CPU Main Thread Frame Time",
                    recorderCapacity,
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                );
                _renderThreadRecorder = ProfilerRecorder.StartNew(
                    ProfilerCategory.Internal,
                    "CPU Render Thread Frame Time",
                    recorderCapacity,
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                );
                _gpuRecorder = ProfilerRecorder.StartNew(
                    ProfilerCategory.Internal,
                    "GPU Frame Time",
                    recorderCapacity,
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                );
            }
            catch
            {
                StopRecorders();
                throw;
            }
            _lastTimestamp = Stopwatch.GetTimestamp();
            Running = true;
        }

        /// <summary>Records the current frame's wall-clock time and the latest profiler frame times.</summary>
        /// <remarks>
        /// This is a no-op while sampling is not running. The first call after
        /// <see cref="Start"/> only sets the wall-clock baseline, so every wall sample is the time
        /// between two successive calls. Unity documents a delay of four frames for these counters,
        /// so the first four samples read no counter series and the first counter values would
        /// belong to frames before the window.
        /// </remarks>
        public void Sample()
        {
            TrySample(out _);
        }

        /// <summary>Records the current frame as <see cref="Sample"/> does, and returns its interval and the counters that arrived in it.</summary>
        /// <param name="sample">The interval since the previous call, or <see langword="default"/> when sampling is not running.</param>
        /// <returns><see langword="true"/> while sampling is running, also after the report's storage is full.</returns>
        /// <remarks>
        /// Call this once per frame, as early in the frame as possible, in place of
        /// <see cref="Sample"/>. The first interval of a window
        /// starts at <see cref="Start"/>; the report leaves it out, as it does for
        /// <see cref="Sample"/>. Both calls end the current interval, so a window can mix them.
        /// </remarks>
        public bool TrySample(out FrameBenchmarkSample sample)
        {
            if (!Running)
            {
                sample = default;
                return false;
            }
            long start = _lastTimestamp;
            long now = Stopwatch.GetTimestamp();
            _lastTimestamp = now;
            long index = _nextIndex;
            ++_nextIndex;
            if (0 < index && _wallCount < _capacity)
            {
                _wallSamples[_wallCount] = StopwatchTimestamp.ToSeconds(now - start);
                ++_wallCount;
            }
            double? mainThread = null;
            double? renderThread = null;
            double? gpu = null;
            if (CounterDelayFrames <= index)
            {
                mainThread = ReadCounter(
                    _mainThreadRecorder,
                    _mainThreadSamples,
                    ref _mainThreadCount,
                    ref _mainThreadPosition,
                    ref _rejectedCounterSamples.MainThread
                );
                renderThread = ReadCounter(
                    _renderThreadRecorder,
                    _renderThreadSamples,
                    ref _renderThreadCount,
                    ref _renderThreadPosition,
                    ref _rejectedCounterSamples.RenderThread
                );
                gpu = ReadCounter(
                    _gpuRecorder,
                    _gpuSamples,
                    ref _gpuCount,
                    ref _gpuPosition,
                    ref _rejectedCounterSamples.Gpu
                );
            }
            sample = new FrameBenchmarkSample(index, start, now, mainThread, renderThread, gpu);
            return true;
        }

        /// <summary>Stops sampling and builds the frame-time report for the window.</summary>
        /// <param name="report">The report for the window, or <see langword="default"/> when sampling was not running.</param>
        /// <returns><see langword="true"/> when sampling was running and at least one wall-clock frame was recorded.</returns>
        public bool TryStop(out FrameBenchmarkReport report)
        {
            if (!Running)
            {
                report = default;
                return false;
            }
            StopRecorders();
            Running = false;
            FrameTimeSummary wall = CreateSummary(_wallSamples, _wallCount);
            FrameTimeSummary mainThread = CreateSummary(_mainThreadSamples, _mainThreadCount);
            FrameTimeSummary renderThread = CreateSummary(_renderThreadSamples, _renderThreadCount);
            FrameTimeSummary gpu = CreateSummary(_gpuSamples, _gpuCount);
            report = new FrameBenchmarkReport(
                wall,
                mainThread,
                renderThread,
                gpu,
                _rejectedCounterSamples
            );
            return 0 < report.Wall.Count;
        }

        /// <summary>Stops sampling and releases the profiler recorders.</summary>
        public void Dispose()
        {
            if (
                Running
                || _mainThreadRecorder.Valid
                || _renderThreadRecorder.Valid
                || _gpuRecorder.Valid
            )
            {
                StopRecorders();
            }
            Running = false;
        }

        private double? ReadCounter(
            ProfilerRecorder recorder,
            double[] samples,
            ref int count,
            ref int position,
            ref long rejected
        )
        {
            if (!recorder.Valid)
            {
                return null;
            }
            int previousPosition = position;
            position = recorder.Count;
            int sampleIndex;
            if (0 < position)
            {
                sampleIndex = position - 1;
            }
            else if (recorder.WrappedAround)
            {
                sampleIndex = recorder.Capacity - 1;
            }
            else
            {
                return null;
            }
            ProfilerRecorderSample sample = recorder.GetSample(sampleIndex);
            // The first four collected values describe frames from before Start.
            bool fresh =
                position != previousPosition
                && (CounterDelayFrames < position || recorder.WrappedAround);
            if (!TryGetCounterSeconds(sample.Value, out double seconds))
            {
                if (fresh && 0 < sample.Value)
                {
                    ++rejected;
                }
                return null;
            }
            // Preserve the released report's sampling of valid values even on a repeated read.
            if (count < _capacity)
            {
                samples[count] = seconds;
                ++count;
            }
            return fresh ? seconds : (double?)null;
        }

        private void StopRecorders()
        {
            if (_mainThreadRecorder.Valid)
            {
                _mainThreadRecorder.Stop();
            }
            _mainThreadRecorder.Dispose();
            _mainThreadRecorder = default;
            if (_renderThreadRecorder.Valid)
            {
                _renderThreadRecorder.Stop();
            }
            _renderThreadRecorder.Dispose();
            _renderThreadRecorder = default;
            if (_gpuRecorder.Valid)
            {
                _gpuRecorder.Stop();
            }
            _gpuRecorder.Dispose();
            _gpuRecorder = default;
        }
    }
}
