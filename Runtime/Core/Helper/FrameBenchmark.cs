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
    /// <see cref="TryStop"/> to collect the series. The render-thread and GPU series stay empty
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

        private const int CounterDelayFrames = 4;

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
        private int _frames;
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

        private static FrameTimeSummary CreateSummary(double[] samples, int count)
        {
            if (count <= 0)
            {
                return default;
            }
            bool created = FrameTimeSummary.TryCreate(
                new ReadOnlySpan<double>(samples, 0, count),
                out FrameTimeSummary summary
            );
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
            _frames = 0;
            try
            {
                _mainThreadRecorder = ProfilerRecorder.StartNew(
                    ProfilerCategory.Internal,
                    "CPU Main Thread Frame Time",
                    _capacity,
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                );
                _renderThreadRecorder = ProfilerRecorder.StartNew(
                    ProfilerCategory.Internal,
                    "CPU Render Thread Frame Time",
                    _capacity,
                    ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                );
                _gpuRecorder = ProfilerRecorder.StartNew(
                    ProfilerCategory.Internal,
                    "GPU Frame Time",
                    _capacity,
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
        /// between two successive calls. Profiler counters lag four frames, so the first four
        /// samples read no counter series and the first counter values would belong to frames
        /// before the window.
        /// </remarks>
        public void Sample()
        {
            if (!Running)
            {
                return;
            }
            long now = Stopwatch.GetTimestamp();
            if (0 < _frames && _wallCount < _capacity)
            {
                double wallSeconds = StopwatchTimestamp.ToSeconds(now - _lastTimestamp);
                _wallSamples[_wallCount] = wallSeconds;
                ++_wallCount;
            }
            _lastTimestamp = now;
            ++_frames;
            if (_frames <= CounterDelayFrames)
            {
                return;
            }
            AppendCounterSample(_mainThreadRecorder, _mainThreadSamples, ref _mainThreadCount);
            AppendCounterSample(
                _renderThreadRecorder,
                _renderThreadSamples,
                ref _renderThreadCount
            );
            AppendCounterSample(_gpuRecorder, _gpuSamples, ref _gpuCount);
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
            report = new FrameBenchmarkReport(wall, mainThread, renderThread, gpu);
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

        private void AppendCounterSample(ProfilerRecorder recorder, double[] samples, ref int count)
        {
            if (!recorder.Valid || _capacity <= count)
            {
                return;
            }
            int recorderCount = recorder.Count;
            int sampleIndex;
            if (0 < recorderCount)
            {
                sampleIndex = recorderCount - 1;
            }
            else if (recorder.WrappedAround)
            {
                sampleIndex = recorder.Capacity - 1;
            }
            else
            {
                return;
            }
            ProfilerRecorderSample sample = recorder.GetSample(sampleIndex);
            // These frame-time counters report nanoseconds, and the sample exposes no unit to convert by, so divide by 1e9.
            double seconds = sample.Value / 1000000000d;
            if (seconds <= 0d || double.IsNaN(seconds))
            {
                return;
            }
            samples[count] = seconds;
            ++count;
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
