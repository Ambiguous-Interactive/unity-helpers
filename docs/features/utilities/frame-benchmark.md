# Frame Benchmark

`FrameBenchmark` samples frame times over a window you open with `Start` and close with
`TryStop`. Call `Sample` once per frame while the window is open. The report holds a
`FrameTimeSummary` for each of the four series, with a count, a mean, a median, a 99th
percentile and a longest frame time in seconds.

```csharp
using WallstopStudios.UnityHelpers.Core.Helper;

using FrameBenchmark benchmark = new FrameBenchmark();
benchmark.Start();
```

```csharp
// Once per frame while the window is open.
benchmark.Sample();
```

```csharp
if (benchmark.TryStop(out FrameBenchmarkReport report))
{
    Debug.Log($"Wall mean {report.Wall.MeanSeconds}s, longest {report.Wall.LongestSeconds}s");
}
```

## Read each frame as it happens

Call `TrySample` in place of `Sample` when you keep your own history, for example to join method
timings, frame numbers or garbage collection counts to the slowest frames. It returns `true` with
a `FrameBenchmarkSample` on every call while the window is open.

The interval starts at the previous call and ends at this one:

- `Index` counts the intervals of the window from zero.
- `StartTimestamp` and `EndTimestamp` are `Stopwatch` timestamps. The first interval starts at
  `Start`, and the end of each interval is the start of the next.
- `Seconds` is the length of the interval.

The counters belong to an earlier interval:

- `CounterIndex` is the `Index` of the interval that started in the Unity frame the counters
  measure, four before this one. It is `null` for the first four intervals, because those values
  belong to frames before `Start`.
- `MainThreadSeconds`, `RenderThreadSeconds` and `GpuSeconds` are `null` when Unity supplied no new
  positive value since the previous call. They are also `null` when the value was collected before
  the window, even if `CounterIndex` is set. That happens when you call `TrySample` in the same frame
  as `Start`.

Unity measures a frame from its start, but an interval runs from one call to the next. Work that a
frame does before the call, such as `FixedUpdate`, is in the `Seconds` of the previous interval and in
the counters of the interval that the call starts. Call `TrySample` as early in the frame as you can,
so that little work comes before it.

This component keeps the eight slowest frames and adds the main thread time when it arrives. It runs
before other scripts and calls `TrySample` from the first `FixedUpdate` or `Update` of each frame, so
the physics and script work of a frame is in the interval that starts in that frame:

<!-- doc-sample: compiles -->

```csharp
using UnityEngine;
using WallstopStudios.UnityHelpers.Core.Helper;

[DefaultExecutionOrder(-32000)]
public sealed class SlowestFrames : MonoBehaviour
{
    private struct SlowFrame
    {
        public long Index;
        public int UnityFrame;
        public double Seconds;
        public double? MainThreadSeconds;
    }

    private readonly FrameBenchmark _benchmark = new FrameBenchmark(1);
    private readonly SlowFrame[] _slowest = new SlowFrame[8];
    private int _count;
    private int _frame;

    private void OnEnable()
    {
        _count = 0;
        _frame = Time.frameCount;
        _benchmark.Start();
    }

    private void OnDisable()
    {
        _benchmark.Dispose();
    }

    private void FixedUpdate()
    {
        ReadFrame();
    }

    private void Update()
    {
        ReadFrame();
    }

    private void ReadFrame()
    {
        int intervalFrame = _frame;
        if (Time.frameCount == intervalFrame)
        {
            return;
        }
        _frame = Time.frameCount;
        if (!_benchmark.TrySample(out FrameBenchmarkSample sample))
        {
            return;
        }

        int shortest = 0;
        for (int i = 0; i < _count; ++i)
        {
            if (_slowest[i].Index == sample.CounterIndex)
            {
                _slowest[i].MainThreadSeconds = sample.MainThreadSeconds;
            }
            if (_slowest[i].Seconds < _slowest[shortest].Seconds)
            {
                shortest = i;
            }
        }

        if (_count < _slowest.Length)
        {
            shortest = _count;
            ++_count;
        }
        else if (sample.Seconds <= _slowest[shortest].Seconds)
        {
            return;
        }
        _slowest[shortest] = new SlowFrame
        {
            Index = sample.Index,
            UnityFrame = intervalFrame,
            Seconds = sample.Seconds,
        };
    }
}
```

The last four intervals of a window never receive counters, because the window closes first.

`TrySample` also records the frame for the report, exactly as `Sample` does. The report is the same
whichever call you use, and one window can mix them: both end the current interval and add one to
`Index`. So the report leaves out the first interval that `TrySample` returns. When the storage is
full, `TrySample` keeps returning every frame and the report keeps the frames it already has. If you
only read the frames, pass a capacity of 1.

Call it once in every frame. The [counter delay](#counter-delay) is counted in calls, so a skipped
frame or a second call in one frame joins the next few counters to the wrong interval. Calling
`Start` again begins a new window at index zero, so clear your own history at the same time. The
recorder cannot tell when Unity stores the same counter value again for a new frame, so that value is
returned as a new one.

## The four series

- `Wall` is the time between successive `Sample` calls, measured with a stopwatch timestamp. The
  first `Sample` call after `Start` only sets the baseline, so a window of N calls records N-1
  wall samples.
- `MainThread` is the CPU main thread frame time from a profiler recorder.
- `RenderThread` is the CPU render thread frame time from a profiler recorder.
- `Gpu` is the GPU frame time from a profiler recorder.

A series with no samples is a default summary with a count of zero. The render-thread and GPU
series stay empty when Unity provides no samples for them, such as in batch mode without
graphics. An empty series does not stop the other series from being reported.

For readings longer than one minute, `TrySample` returns `null` for that counter. The report excludes
these readings from its statistics. Each new reading over the limit that belongs to the window adds
one to `RejectedCounterSamples.MainThread`, `.RenderThread` or `.Gpu`, even after storage fills.
Repeated reads and values from before `Start` do not add to the rejection counts.

## Counter delay

The counters come from Unity's `FrameTimingManager`. Unity documents that it
[provides results with a set delay of four frames](https://docs.unity3d.com/6000.0/Documentation/Manual/frame-timing-manager.html).
`FrameBenchmark` relies on that number and does not measure the delay. The first four calls of a
window read no counters. After that, the report keeps the established behavior of recording the
latest valid value on each call. If the recorder has not advanced, that can repeat a value.
If the first call was in the same frame as `Start`, the first valid reading can predate the window.
Use the individual `TrySample` results when you need only new readings from inside the window.

## Capacity

The constructor takes the maximum number of frames retained per series, clamped to the range
1 to `FrameBenchmark.MaximumCapacity`, with `FrameBenchmark.DefaultCapacity` as the default.
Once a series is full, later frames in the window are not retained.

## Cost and requirements

Sampling allocates no managed memory per frame; the buffers are allocated once by the
constructor and the profiler recorders exist only while the window is open. Starting a window
creates the recorders, and stopping or disposing the benchmark stops and releases them. No
project setting enables frame timing stats for this sampler. `TryStop` returns `false` with a
default report when sampling is not running, and also when no wall-clock frame was recorded.
`Sample` does nothing while sampling is not running.

`FrameTimeSummary.TryCreate` computes the same summaries from any span of frame-time samples
in seconds, without modifying the span. It returns `false` for an empty span or a span with a
negative, NaN or infinite sample.
