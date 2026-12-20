// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Text.Json;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;

    internal static class DrawBenchmark
    {
        private const int DrawsPerChunk = 20_000_000;
        private const int Batches = 3;

        internal static void Run(Guid seed, IEnumerable<Func<Guid, IRandom>> candidates)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new byte[4096]);
            if (GC.GetAllocatedBytesForCurrentThread() - before < 4096)
            {
                throw new InvalidOperationException("The allocation control was not detected.");
            }

            IRandom pivot = PRNG.Instance;
            foreach (IRandom subject in Subjects(seed, candidates))
            {
                Measure(pivot, subject, false);
                Measure(pivot, subject, true);
            }
        }

        private static IEnumerable<IRandom> Subjects(
            Guid seed,
            IEnumerable<Func<Guid, IRandom>> candidates
        )
        {
            yield return new Xoshiro256StarStar(seed);
            foreach (Func<Guid, IRandom> create in candidates)
            {
                yield return create(seed);
            }

            yield return new Xoshiro128StarStar(seed);
            yield return new XoroShiroRandom(seed);
            yield return new RomuDuo(seed);
        }

        private static void Measure(IRandom pivot, IRandom subject, bool wide)
        {
            Throughput(pivot, wide, out _);
            Throughput(subject, wide, out _);
            for (int batch = 0; batch < Batches; ++batch)
            {
                double[] samples = new double[2 * BenchmarkProtocol.CyclesPerBatch];
                long[] counts = new long[samples.Length];
                int slot = 0;
                double Sample(IRandom random)
                {
                    double rate = Throughput(random, wide, out long draws);
                    samples[slot] = rate;
                    counts[slot] = draws;
                    ++slot;
                    return rate;
                }

                PairedMeasurement measurement = BenchmarkProtocol.MeasurePaired(
                    () => Sample(pivot),
                    () => Sample(subject)
                );
                Console.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            Pivot = pivot.GetType().Name,
                            Subject = subject.GetType().Name,
                            Width = wide ? 64 : 32,
                            DrawsPerChunk,
                            Draws = counts,
                            Batch = batch,
                            Order = BenchmarkProtocol.BatchOrder(),
                            Samples = samples,
                            measurement.Ratio,
                            measurement.ReferenceSpread,
                            measurement.SubjectSpread,
                            Stable = measurement.IsStable(BenchmarkProtocol.DefaultSpreadLimit),
                        }
                    )
                );
            }
        }

        private static double Throughput(IRandom random, bool wide, out long draws)
        {
            draws = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long elapsed;
            do
            {
                if (wide)
                {
                    for (int index = 0; index < DrawsPerChunk; ++index)
                    {
                        _ = random.NextUlong();
                    }
                }
                else
                {
                    for (int index = 0; index < DrawsPerChunk; ++index)
                    {
                        _ = random.NextUint();
                    }
                }

                draws += DrawsPerChunk;
                elapsed = Stopwatch.GetTimestamp() - start;
            } while (elapsed < Stopwatch.Frequency);

            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            if (bytes != 0)
            {
                throw new InvalidOperationException(
                    $"{random.GetType().Name} allocated {bytes} bytes."
                );
            }

            return draws * (double)Stopwatch.Frequency / elapsed;
        }
    }
}
