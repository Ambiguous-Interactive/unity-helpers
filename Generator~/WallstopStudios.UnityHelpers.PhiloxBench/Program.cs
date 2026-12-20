// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.PhiloxBench
{
    using System;
    using System.Diagnostics;
    using System.Globalization;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;

    internal static class Program
    {
        private const int DenseWords = 20_000_000;
        private const int SparseQueries = 1_250_000;
        private const int Stride = 64;
        private const int ControlBytes = 1024;

        // GUID 00010203-0405-0607-0809-0a0b0c0d0e0f as two little-endian words.
        private const ulong Key = 0x0607040500010203UL;
        private const ulong Stream = 0x0F0E0D0C0B0A0908UL;
        private static readonly IRandom Pivot = PRNG.Instance;
        private static readonly IRandom Adapter = new Philox4x32(Key, Stream);
        private static uint _sink;

        public static int Main(string[] args)
        {
            string mode = args.Length == 0 ? string.Empty : args[0];
            bool smoke =
                args.Length == 1 && string.Equals(mode, "--smoke", StringComparison.Ordinal);
            bool all = string.Equals(mode, "--all", StringComparison.Ordinal);
            bool dense = all || string.Equals(mode, "--dense", StringComparison.Ordinal);
            bool sparse = all || string.Equals(mode, "--sparse", StringComparison.Ordinal);
            double minimumSeconds = 0;
            if (
                !smoke
                && (
                    args.Length != 2
                    || (!dense && !sparse)
                    || !double.TryParse(
                        args[1],
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out minimumSeconds
                    )
                    || !double.IsFinite(minimumSeconds)
                    || minimumSeconds < 0
                    || long.MaxValue <= minimumSeconds * Stopwatch.Frequency
                )
            )
            {
                Console.Error.WriteLine(
                    "Use --smoke or (--all | --dense | --sparse) <minimum-seconds-per-slot>."
                );
                return 2;
            }

            Console.WriteLine($"{Environment.Version} {BenchmarkProtocol.BatchOrder()}");
            CheckControls();
            if (smoke)
            {
                _sink ^= Words(Pivot);
                _sink ^= Skip(Pivot);
                Console.WriteLine($"{Pivot.GetType().Name} checksum {_sink:X8}");
                Console.WriteLine("Checksum and allocation controls passed. No timings collected.");
                return 0;
            }

            if (dense)
            {
                Pair(
                    "Adapter",
                    () => Words(Pivot),
                    () => Words(Adapter),
                    DenseWords,
                    minimumSeconds
                );
                Pair("Direct", () => Words(Pivot), Direct, DenseWords, minimumSeconds);
                Pair("Block", () => Words(Pivot), Block, DenseWords, minimumSeconds);
            }
            if (sparse)
            {
                Pair("Sparse", () => Skip(Pivot), Sparse, SparseQueries, minimumSeconds);
            }

            Console.WriteLine($"Checksum sink {_sink:X8}");
            return 0;
        }

        private static void CheckControls()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new byte[ControlBytes]);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated < ControlBytes)
            {
                throw new InvalidOperationException("The allocation control was not observed.");
            }

            Console.WriteLine($"Allocation control {allocated} bytes");
            uint dense = Words(new Philox4x32(Key, Stream));
            uint sparse = Skip(new Philox4x32(Key, Stream));
            if (dense != Direct() || dense != Block() || sparse != Sparse())
            {
                throw new InvalidOperationException(
                    "The Philox access patterns produced different checksums."
                );
            }
            Console.WriteLine($"Philox checksums {dense:X8} dense, {sparse:X8} sparse");
        }

        private static uint Words(IRandom source)
        {
            uint sum = 0;
            for (int index = 0; index < DenseWords; ++index)
            {
                sum = unchecked(sum + source.NextUint());
            }
            return sum;
        }

        private static uint Direct()
        {
            uint sum = 0;
            for (ulong index = 0; index < DenseWords; ++index)
            {
                sum = unchecked(sum + Philox4x32.Draw(Key, Stream, index));
            }
            return sum;
        }

        private static uint Block()
        {
            uint sum = 0;
            for (ulong block = 0; block < DenseWords / 4; ++block)
            {
                (uint first, uint second, uint third, uint fourth) = Philox4x32.DrawBlock(
                    Key,
                    Stream,
                    block
                );
                sum = unchecked(sum + (first + second + third + fourth));
            }
            return sum;
        }

        private static uint Skip(IRandom source)
        {
            uint sum = 0;
            for (int query = 0; query < SparseQueries; ++query)
            {
                for (int skip = 0; skip < Stride - 1; ++skip)
                {
                    source.NextUint();
                }
                sum = unchecked(sum + source.NextUint());
            }
            return sum;
        }

        private static uint Sparse()
        {
            uint sum = 0;
            for (ulong index = Stride - 1; index < (ulong)Stride * SparseQueries; index += Stride)
            {
                sum = unchecked(sum + Philox4x32.Draw(Key, Stream, index));
            }
            return sum;
        }

        private static void Pair(
            string name,
            Func<uint> reference,
            Func<uint> subject,
            int wordsPerChunk,
            double minimumSeconds
        )
        {
            // Warm each arm for one complete chunk before the protocol settles the heap.
            _sink ^= reference();
            _sink ^= subject();
            PairedMeasurement result = BenchmarkProtocol.MeasurePaired(
                () => Measure(reference, "Pivot", wordsPerChunk, minimumSeconds),
                () => Measure(subject, name, wordsPerChunk, minimumSeconds)
            );
            string ratio = result.IsStable(BenchmarkProtocol.DefaultSpreadLimit)
                ? $"{result.Ratio:F4}x"
                : "inconclusive";
            Console.WriteLine(
                $"{name} vs {Pivot.GetType().Name} {ratio} (reference spread {result.ReferenceSpread:P2}, subject spread {result.SubjectSpread:P2})"
            );
        }

        private static double Measure(
            Func<uint> work,
            string name,
            int wordsPerChunk,
            double minimumSeconds
        )
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            long chunks = 0;
            long elapsed;
            uint checksum = 0;
            do
            {
                checksum = unchecked(checksum + work());
                ++chunks;
                elapsed = Stopwatch.GetTimestamp() - start;
            } while (elapsed < minimumSeconds * Stopwatch.Frequency);

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            _sink ^= checksum;
            double throughput = (double)wordsPerChunk * chunks * Stopwatch.Frequency / elapsed;
            Console.WriteLine(
                $"{name} {throughput:F1} words/s {1e9 / throughput:F4} ns {allocated} bytes {chunks} chunks checksum {checksum:X8}"
            );
            return throughput;
        }
    }
}
