// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Performance
{
    using System;
    using System.Diagnostics;
    using System.Security.Cryptography;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;

    [TestFixture]
    [NUnit.Framework.Category("Performance")]
    public sealed class Sha256TimingTests
    {
        private const int Rounds = 15;
        private const int BytesPerRound = 4 * 1024 * 1024;

        private static double Milliseconds(long start, int calls)
        {
            return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency / calls;
        }

        [TestCase(65_536)]
        [TestCase(532_480)]
        [TestCase(2_510_848)]
        [Timeout(60000)]
        public void LargePayloadKeepsUpWithThePlatformProviderOnMono(int length)
        {
            byte[] payload = new byte[length];
            new Random(1619).NextBytes(payload);
            byte[] packageDigest = new byte[32];
            byte[] platformDigest = new byte[32];
            using SHA256 platform = SHA256.Create();
            int calls = Math.Max(1, BytesPerRound / length);
            double packageBest = double.MaxValue;
            double platformBest = double.MaxValue;
            for (int round = 0; round < Rounds; ++round)
            {
                long start = Stopwatch.GetTimestamp();
                for (int call = 0; call < calls; ++call)
                {
                    Assert.IsTrue(Objects.TrySha256(payload, packageDigest));
                }
                packageBest = Math.Min(packageBest, Milliseconds(start, calls));

                start = Stopwatch.GetTimestamp();
                for (int call = 0; call < calls; ++call)
                {
                    Assert.IsTrue(platform.TryComputeHash(payload, platformDigest, out _));
                }
                platformBest = Math.Min(platformBest, Milliseconds(start, calls));
            }

            CollectionAssert.AreEqual(platformDigest, packageDigest);
            UnityEngine.Debug.Log(
                $"SHA256 bytes={length} package={packageBest:F3} ms platform={platformBest:F3} ms"
            );
#if ENABLE_MONO
            // Both take about as long in an editor with Debug code optimization, so allow for noise.
            Assert.That(packageBest, Is.LessThan(platformBest * 1.25));
#endif
        }
    }
}
