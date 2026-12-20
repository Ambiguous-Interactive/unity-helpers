// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.RandomQuality
{
    using System;
    using System.Globalization;
    using System.IO;
    using WallstopStudios.UnityHelpers.Core.Random;

    internal static class Program
    {
        private const string DefaultSeed = "00010203-0405-0607-0809-0a0b0c0d0e0f";

        private static readonly string[] GeneratorNames =
        {
            nameof(BlastCircuitRandom),
            nameof(DotNetRandom),
            nameof(FlurryBurstRandom),
            nameof(IllusionFlow),
            nameof(LinearCongruentialGenerator),
            nameof(PcgRandom),
            nameof(Philox4x32),
            nameof(PhotonSpinRandom),
            nameof(RomuDuo),
            nameof(Sfc64Random),
            nameof(SplitMix64),
            nameof(SquirrelRandom),
            nameof(StormDropRandom),
            nameof(SystemRandom),
            nameof(WaveSplatRandom),
            nameof(WDoomRandom),
            nameof(WyRandom),
            nameof(XoroShiroRandom),
            nameof(XorShiftRandom),
            nameof(Xoshiro128StarStar),
            nameof(Xoshiro256StarStar),
        };

        public static int Main(string[] args)
        {
            if (HasFlag(args, "--list"))
            {
                Console.Out.WriteLine(string.Join(Environment.NewLine, GeneratorNames));
                return 0;
            }

            if (!TryOption(args, "--generator", out string generatorName))
            {
                return Fail("Missing --generator. Use --list to see the supported names.");
            }

            string seedText = TryOption(args, "--seed", out string suppliedSeed)
                ? suppliedSeed
                : DefaultSeed;
            if (!Guid.TryParse(seedText, out Guid seed))
            {
                return Fail($"Invalid --seed '{seedText}'. Expected a GUID.");
            }

            if (
                !TryOption(args, "--bytes", out string byteCountText)
                || !long.TryParse(
                    byteCountText,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out long byteCount
                )
                || byteCount < 0
            )
            {
                return Fail("Invalid or missing --bytes. Expected a non-negative integer.");
            }

            const string wordIndexOption = "--word-index";
            int position = Array.IndexOf(args, wordIndexOption);
            IRandom random;
            if (0 <= position)
            {
                if (
                    !string.Equals(generatorName, nameof(Philox4x32), StringComparison.Ordinal)
                    || position != Array.LastIndexOf(args, wordIndexOption)
                    || args.Length <= position + 1
                    || !ulong.TryParse(
                        args[position + 1],
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out ulong wordIndex
                    )
                )
                {
                    return Fail("Supply one unsigned 64-bit --word-index for Philox4x32 only.");
                }

                (ulong key, ulong stream) = RandomUtilities.GuidToUInt64Pair(seed);
                random = new Philox4x32(key, stream, wordIndex);
            }
            else if (!TryCreate(generatorName, seed, out random))
            {
                return Fail($"Unknown generator '{generatorName}'. Use --list for exact names.");
            }

            bool sixtyFourBit = false;
            if (TryOption(args, "--width", out string widthText))
            {
                if (string.Equals(widthText, "64", StringComparison.Ordinal))
                {
                    sixtyFourBit = true;
                }
                else if (!string.Equals(widthText, "32", StringComparison.Ordinal))
                {
                    return Fail($"Invalid --width '{widthText}'. Expected 32 or 64.");
                }
            }

            using Stream destination = Console.OpenStandardOutput();
            RandomByteStream.Write(random, byteCount, sixtyFourBit, destination);
            return 0;
        }

        private static bool TryCreate(string name, Guid seed, out IRandom random)
        {
            int intSeed = SeedInt32(seed);
            switch (name)
            {
                case nameof(BlastCircuitRandom):
                    random = new BlastCircuitRandom(seed);
                    return true;
                case nameof(DotNetRandom):
                    random = new DotNetRandom(seed);
                    return true;
                case nameof(FlurryBurstRandom):
                    random = new FlurryBurstRandom(seed);
                    return true;
                case nameof(IllusionFlow):
                    random = new IllusionFlow(seed);
                    return true;
                case nameof(LinearCongruentialGenerator):
                    random = new LinearCongruentialGenerator(seed);
                    return true;
                case nameof(PcgRandom):
                    random = new PcgRandom(seed);
                    return true;
                case nameof(Philox4x32):
                    random = new Philox4x32(seed);
                    return true;
                case nameof(PhotonSpinRandom):
                    random = new PhotonSpinRandom(seed);
                    return true;
                case nameof(RomuDuo):
                    random = new RomuDuo(seed);
                    return true;
                case nameof(SplitMix64):
                    random = new SplitMix64(seed);
                    return true;
                case nameof(SquirrelRandom):
                    random = new SquirrelRandom(intSeed);
                    return true;
                case nameof(StormDropRandom):
                    random = new StormDropRandom(seed);
                    return true;
                case nameof(SystemRandom):
                    random = new SystemRandom(intSeed);
                    return true;
                case nameof(WaveSplatRandom):
                    random = new WaveSplatRandom(seed);
                    return true;
                case nameof(WDoomRandom):
                    random = new WDoomRandom(intSeed);
                    return true;
                case nameof(WyRandom):
                    random = new WyRandom(seed);
                    return true;
                case nameof(XoroShiroRandom):
                    random = new XoroShiroRandom(seed);
                    return true;
                case nameof(XorShiftRandom):
                    random = new XorShiftRandom(seed);
                    return true;
                case nameof(Xoshiro128StarStar):
                    random = new Xoshiro128StarStar(seed);
                    return true;
                case nameof(Xoshiro256StarStar):
                    random = new Xoshiro256StarStar(seed);
                    return true;
                case nameof(Sfc64Random):
                    random = new Sfc64Random(seed);
                    return true;
                default:
                    random = null;
                    return false;
            }
        }

        private static int SeedInt32(Guid seed)
        {
            byte[] bytes = seed.ToByteArray();
            return bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24);
        }

        private static bool HasFlag(string[] args, string name)
        {
            foreach (string argument in args)
            {
                if (string.Equals(argument, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryOption(string[] args, string name, out string value)
        {
            for (int index = 0; index + 1 < args.Length; ++index)
            {
                if (string.Equals(args[index], name, StringComparison.Ordinal))
                {
                    value = args[index + 1];
                    return true;
                }
            }

            value = null;
            return false;
        }

        private static int Fail(string message)
        {
            Console.Error.WriteLine(message);
            return 2;
        }
    }
}
