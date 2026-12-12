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

## Counter delay

Profiler counters lag four frames behind the frames that produced them. `Sample` reads no
counter series for the first four calls of a window, so early counter values that belong to
frames before the window never enter the report.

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
