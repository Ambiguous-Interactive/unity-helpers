// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
    using System;
    using System.Diagnostics;
    using System.Threading;

    /// <summary>
    /// Compares two implementations by interleaving them, so a machine that drifts during the
    /// measurement cannot be mistaken for one of them being faster.
    /// </summary>
    /// <remarks>
    /// <para>Measuring A for a while and then B for a while attributes everything that changed in
    /// between -- another process starting, a thermal step, a JIT tier promotion -- to B. That is
    /// how a committed benchmark table and a fresh run come to disagree by up to 9x with inverted
    /// rankings, which is the state
    /// <see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/285">#285</see>
    /// recorded and could not act on. The technique here is the one the sister DxMessaging
    /// repository settled on (issue
    /// <see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/573">#573</see>).</para>
    /// <para>Each batch runs the fixed order <c>ABBABAAB</c>. Every subject slot is adjacent in
    /// time to the reference slot it is paired with, and both sides occupy the same mean position
    /// in the batch (3.5), so a drift that is linear over the batch cancels exactly rather than
    /// approximately. Four ratios come out of one batch, and the reported ratio is their geometric
    /// mean -- geometric because ratios compose by multiplication, so an arithmetic mean of
    /// <c>2.0</c> and <c>0.5</c> would report 1.25 for a pair that is exactly even.</para>
    /// <para>The four raw values per side are retained rather than averaged away, because their
    /// spread is the only evidence that the machine held still. A caller publishes a ratio only
    /// when <see cref="PairedMeasurement.IsStable"/> agrees.</para>
    /// <para>Every slot is preceded by <see cref="Settle"/>, so no slot pays for the garbage the
    /// previous one left (#431).</para>
    /// </remarks>
    public static class BenchmarkProtocol
    {
        /// <summary>Predeclared retained observations per arm for calibrated measurements.</summary>
        public const int CalibratedBatches = 8;

        /// <summary>Minimum duration of a retained timing sample.</summary>
        public const double MinimumSampleMilliseconds = 10;

        /// <summary>
        /// Raw cycles each side contributes per batch. Fixed by the counterbalanced order.
        /// </summary>
        public const int CyclesPerBatch = 4;

        /// <summary>
        /// The spread above which a comparison is a reading of the machine. Predeclared rather
        /// than tuned after the fact, and the same 3% the sister repository settled on.
        /// </summary>
        public const double DefaultSpreadLimit = 0.03;

        internal const string DiagnosticsEnvironmentVariable = "UH_PERF_DIAGNOSTICS";

        private static long _calibratedSink;

        // false = reference, true = subject. A B B A B A A B.
        private static readonly bool[] BatchSlots =
        {
            false,
            true,
            true,
            false,
            true,
            false,
            false,
            true,
        };

        /// <summary>Warms, calibrates, and retains 32 counterbalanced timings per arm.</summary>
        /// <remarks>
        /// Each work delegate executes the requested iteration count and returns an observable
        /// checksum. Correctness runs before warmup and after timing. Null means calibration
        /// failed; callers must report it as inconclusive and must not retry for acceptance.
        /// The optional target is the minimum duration of both calibration arms, from 20 through
        /// 2,000 milliseconds. It does not change the retained-sample floor or spread gate.
        /// The observer receives every completed calibration pair after both timed windows close.
        /// </remarks>
        public static CalibratedBenchmarkMeasurement MeasureCalibrated(
            Func<int, long> reference,
            Func<int, long> subject,
            Action verifyCorrectness,
            int seed,
            double calibrationTargetMilliseconds = MinimumSampleMilliseconds * 2,
            Action<int, double, double> calibrationObserver = null
        )
        {
            if (
                reference == null
                || subject == null
                || verifyCorrectness == null
                || double.IsNaN(calibrationTargetMilliseconds)
                || double.IsInfinity(calibrationTargetMilliseconds)
                || calibrationTargetMilliseconds < MinimumSampleMilliseconds * 2
                || 2_000 < calibrationTargetMilliseconds
            )
            {
                return null;
            }

            bool captureDiagnostics = IsSlotDiagnosticsEnabled(
                Environment.GetEnvironmentVariable(DiagnosticsEnvironmentVariable)
            );
            BenchmarkSlotObservation[] observations = captureDiagnostics
                ? new BenchmarkSlotObservation[CalibratedBatches * CyclesPerBatch * 2]
                : null;
            BenchmarkCpuSetTopology cpuSetTopology = captureDiagnostics
                ? BenchmarkCpuSetTopology.Capture()
                : null;
            verifyCorrectness();
            double referenceWarmup = Warmup(reference, out int referenceWarmupExecutions);
            double subjectWarmup = Warmup(subject, out int subjectWarmupExecutions);
            int iterations = 1;
            const int maximumIterations = 1 << 20;
            while (true)
            {
                double referenceMilliseconds = TimeWork(reference, iterations, out _, out _);
                double subjectMilliseconds = TimeWork(subject, iterations, out _, out _);
                calibrationObserver?.Invoke(iterations, referenceMilliseconds, subjectMilliseconds);
                if (
                    calibrationTargetMilliseconds
                    <= Math.Min(referenceMilliseconds, subjectMilliseconds)
                )
                {
                    break;
                }

                if (maximumIterations <= iterations)
                {
                    verifyCorrectness();
                    return null;
                }

                iterations *= 2;
            }

            double[] referenceSamples = new double[CalibratedBatches * CyclesPerBatch];
            double[] subjectSamples = new double[referenceSamples.Length];
            int referenceIndex = 0;
            int subjectIndex = 0;
            int chronologicalIndex = 0;
            for (int batch = 0; batch < CalibratedBatches; ++batch)
            {
                foreach (bool isSubject in BatchSlots)
                {
                    Settle();
                    BenchmarkThreadSnapshot before = captureDiagnostics
                        ? BenchmarkThreadSnapshot.Capture()
                        : default;
                    double milliseconds = TimeWork(
                        isSubject ? subject : reference,
                        iterations,
                        out long startTimestamp,
                        out long endTimestamp
                    );
                    if (captureDiagnostics)
                    {
                        BenchmarkThreadSnapshot after = BenchmarkThreadSnapshot.Capture();
                        observations[chronologicalIndex] = new BenchmarkSlotObservation(
                            chronologicalIndex,
                            isSubject,
                            startTimestamp,
                            endTimestamp,
                            before,
                            after
                        );
                        ++chronologicalIndex;
                    }
                    if (isSubject)
                    {
                        subjectSamples[subjectIndex++] = milliseconds;
                    }
                    else
                    {
                        referenceSamples[referenceIndex++] = milliseconds;
                    }
                }
            }

            verifyCorrectness();
            return new CalibratedBenchmarkMeasurement(
                referenceSamples,
                subjectSamples,
                iterations,
                seed,
                referenceWarmup,
                subjectWarmup,
                referenceWarmupExecutions,
                subjectWarmupExecutions,
                captureDiagnostics
                    ? new BenchmarkSlotDiagnostics(
                        observations,
                        Stopwatch.Frequency,
                        Stopwatch.IsHighResolution,
                        cpuSetTopology
                    )
                    : null
            );
        }

        /// <summary>
        /// The slot order one batch runs, as <c>'A'</c> (reference) and <c>'B'</c> (subject).
        /// Exposed so the order can be asserted rather than trusted.
        /// </summary>
        public static string BatchOrder()
        {
            char[] order = new char[BatchSlots.Length];
            for (int index = 0; index < BatchSlots.Length; ++index)
            {
                order[index] = BatchSlots[index] ? 'B' : 'A';
            }

            return new string(order);
        }

        /// <summary>
        /// Runs both sides interleaved and reports how they compare. Each delegate is invoked once
        /// per slot and returns that slot's throughput in operations per second; higher is faster.
        /// </summary>
        /// <param name="reference">The side every ratio is expressed against.</param>
        /// <param name="subject">The side being compared.</param>
        /// <param name="batches">How many <c>ABBABAAB</c> batches to run. One is the default.</param>
        /// <param name="settle">
        /// Runs before every slot. Null means <see cref="Settle"/>, the full collection a timed slot
        /// needs. A test of order or arithmetic passes its own, because a full collection has no
        /// time bound: it pays for whatever every earlier test left on the heap.
        /// </param>
        /// <returns>
        /// The comparison, or <see cref="PairedMeasurement.Unusable"/> when a delegate is missing,
        /// <paramref name="batches"/> is outside 1 through 1024, or any slot reported a throughput that is
        /// not a positive finite number.
        /// </returns>
        public static PairedMeasurement MeasurePaired(
            Func<double> reference,
            Func<double> subject,
            int batches = 1,
            Action settle = null
        )
        {
            if (reference == null || subject == null || batches <= 0 || 1024 < batches)
            {
                return PairedMeasurement.Unusable;
            }

            settle ??= Settle;

            int cycles = batches * CyclesPerBatch;
            double[] referenceCycles = new double[cycles];
            double[] subjectCycles = new double[cycles];
            int referenceCount = 0;
            int subjectCount = 0;

            for (int batch = 0; batch < batches; ++batch)
            {
                foreach (bool batchSlotsElement in BatchSlots)
                {
                    settle();
                    if (batchSlotsElement)
                    {
                        subjectCycles[subjectCount++] = subject();
                    }
                    else
                    {
                        referenceCycles[referenceCount++] = reference();
                    }
                }
            }

            return Combine(referenceCycles, subjectCycles);
        }

        /// <summary>
        /// Turns two equal-length series of per-cycle throughputs into a comparison. Separate from
        /// <see cref="MeasurePaired"/> so the arithmetic can be driven with known numbers.
        /// </summary>
        public static PairedMeasurement Combine(double[] referenceCycles, double[] subjectCycles)
        {
            if (
                referenceCycles == null
                || subjectCycles == null
                || referenceCycles.Length == 0
                || referenceCycles.Length != subjectCycles.Length
            )
            {
                return PairedMeasurement.Unusable;
            }

            double logSum = 0;
            for (int index = 0; index < referenceCycles.Length; ++index)
            {
                double referenceValue = referenceCycles[index];
                double subjectValue = subjectCycles[index];
                if (!IsMeasurable(referenceValue) || !IsMeasurable(subjectValue))
                {
                    return PairedMeasurement.Unusable;
                }

                logSum += Math.Log(subjectValue) - Math.Log(referenceValue);
            }

            double ratio = Math.Exp(logSum / referenceCycles.Length);
            if (!IsMeasurable(ratio))
            {
                return PairedMeasurement.Unusable;
            }

            return new PairedMeasurement(
                ratio,
                Spread(referenceCycles),
                Spread(subjectCycles),
                referenceCycles.Length
            );
        }

        /// <summary>
        /// Puts the heap in a known state so a slot does not pay for the garbage the previous slot
        /// left, and so a collection that was going to happen anyway happens before the clock
        /// starts rather than in the middle of the window.
        /// </summary>
        /// <remarks>
        /// Two collections with the finalizer queue drained between them, because the first one
        /// can only queue a finalizable object -- the memory it holds comes back on the second.
        /// This is the in-process half of what the sister repository got from a fresh player per
        /// roster (#431); it does not reset JIT tiering or native allocator state, and a
        /// comparison that needs those still needs a new process.
        /// </remarks>
        public static void Settle()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        /// <summary>
        /// Relative spread of a series: <c>(max - min) / min</c>. Zero for a series that never
        /// moved, and <see cref="double.PositiveInfinity"/> for one this cannot read -- returning
        /// zero there would report a series of garbage as perfectly stable, which is the one answer
        /// a stability check must never give.
        /// </summary>
        public static double Spread(double[] values)
        {
            if (values == null || values.Length == 0)
            {
                return double.PositiveInfinity;
            }

            double lowest = double.MaxValue;
            double highest = double.MinValue;
            foreach (double value in values)
            {
                if (!IsMeasurable(value))
                {
                    return double.PositiveInfinity;
                }

                if (value < lowest)
                {
                    lowest = value;
                }

                if (highest < value)
                {
                    highest = value;
                }
            }

            return (highest - lowest) / lowest;
        }

        internal static bool IsSlotDiagnosticsEnabled(string value)
        {
            return string.Equals(value, "1", StringComparison.Ordinal);
        }

        private static double Warmup(Func<int, long> work, out int executions)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            executions = 0;
            do
            {
                Interlocked.Exchange(ref _calibratedSink, work(1));
                ++executions;
            } while (executions < 3 || stopwatch.Elapsed.TotalMilliseconds < 100);
            return stopwatch.Elapsed.TotalMilliseconds;
        }

        private static double TimeWork(
            Func<int, long> work,
            int iterations,
            out long startTimestamp,
            out long endTimestamp
        )
        {
            startTimestamp = Stopwatch.GetTimestamp();
            long checksum = work(iterations);
            endTimestamp = Stopwatch.GetTimestamp();
            long elapsed = endTimestamp - startTimestamp;
            Interlocked.Exchange(ref _calibratedSink, checksum);
            return elapsed * (1000.0 / Stopwatch.Frequency);
        }

        private static bool IsMeasurable(double value)
        {
            return 0 < value && !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
