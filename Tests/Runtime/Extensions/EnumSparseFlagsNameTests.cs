// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Fast")]
    public sealed class EnumSparseFlagsNameTests
    {
        private static T FromBits<T>(ulong bits)
            where T : unmanaged, Enum
        {
            return (T)Enum.ToObject(typeof(T), bits);
        }

        private static T[] Combinations<T>(params ulong[] bits)
            where T : unmanaged, Enum
        {
            T[] values = new T[1 << bits.Length];
            for (int index = 0; index < values.Length; ++index)
            {
                ulong combined = 0;
                for (int bit = 0; bit < bits.Length; ++bit)
                {
                    if ((index & (1 << bit)) != 0)
                    {
                        combined |= bits[bit];
                    }
                }
                values[index] = FromBits<T>(combined);
            }
            return values;
        }

        private static long MeasureRepeatedReads<T>(T[] values)
            where T : unmanaged, Enum
        {
            int characters = 0;
            long allocated = GCAssert.MeasureAllocatedBytes(() =>
            {
                foreach (T value in values)
                {
                    characters += value.ToCachedName().Length;
                }
            });
            Assert.That(characters, Is.GreaterThan(0));
            return allocated;
        }

        private static void VerifyCached<T>(ulong unknownBit, params ulong[] bits)
            where T : unmanaged, Enum
        {
            T[] values = Combinations<T>(bits);
            for (int pass = 0; pass < 2; ++pass)
            {
                foreach (T value in values)
                {
                    Assert.That(value.ToCachedName(), Is.EqualTo(value.ToString("G")));
                    Assert.That(value.TryConvertToUInt64(out ulong key), Is.True);
                    T unknown = FromBits<T>(key | unknownBit);
                    Assert.That(unknown.ToCachedName(), Is.EqualTo(unknown.ToString("G")));
                }
            }

            Assert.That(MeasureRepeatedReads(values), Is.Zero, typeof(T).Name);
            // The same measurement sees a value outside the cache, which stays uncached.
            T[] outside = { FromBits<T>(bits[0] | unknownBit) };
            Assert.That(MeasureRepeatedReads(outside), Is.GreaterThan(0), typeof(T).Name);
        }

        [Test]
        public void CombinationsOfFewSparseBitsAreCached()
        {
            VerifyCached<TwoBits>(4, 1, 512);
            VerifyCached<EightBits>(8, 1, 2, 4, 32, 64, 128, 256, 512);
            VerifyCached<AliasedBits>(4, 1, 2, 1024);
            VerifyCached<SignedNarrow>(4, 1, 2, 0xFFFFFFFFFFFFFF80);
            VerifyCached<SignedWide>(4, 1, 1UL << 40, 1UL << 63);
            VerifyCached<HighOnly>(1, 1UL << 62, 1UL << 63);
            VerifyCached<CompositesOnly>(8, 5, 1024, 4096);
        }

        [Test]
        public void NineBitsAreNotCached()
        {
            NineBits combined = NineBits.A | NineBits.I;
            Assert.That(combined.ToCachedName(), Is.EqualTo(combined.ToString("G")));
            Assert.That(combined.ToCachedName(), Is.Not.SameAs(combined.ToCachedName()));
            Assert.That(MeasureRepeatedReads(new[] { combined }), Is.GreaterThan(0));
            Assert.That(MeasureRepeatedReads(new[] { NineBits.A, NineBits.I }), Is.Zero);
        }

        [Test]
        public void ConcurrentFirstReadsReturnTheRuntimeName()
        {
            RacedBits[] values = Combinations<RacedBits>(1, 64, 4096, 1 << 20);
            string[] names = new string[values.Length * 64];
            Parallel.For(0, names.Length, index =>
                names[index] = values[index % values.Length].ToCachedName()
            );
            for (int index = 0; index < names.Length; ++index)
            {
                RacedBits value = values[index % values.Length];
                Assert.That(names[index], Is.EqualTo(value.ToString("G")));
                Assert.That(value.ToCachedName(), Is.SameAs(names[index % values.Length]));
            }
        }

        [Flags]
        private enum TwoBits
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Move = 1,
            Hold = 512,
        }

        [Flags]
        private enum EightBits
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            A = 1,
            B = 2,
            C = 4,
            D = 32,
            E = 64,
            F = 128,
            G = 256,
            H = 512,
        }

        [Flags]
        private enum AliasedBits
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Off = 0,
            A = 1,
            OtherA = A,
            B = 2,
            High = 1024,
        }

        [Flags]
        private enum SignedNarrow : sbyte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            A = 1,
            B = 2,
            Sign = sbyte.MinValue,
        }

        [Flags]
        private enum SignedWide : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            A = 1,
            Far = 1L << 40,
            Sign = long.MinValue,
        }

        [Flags]
        private enum HighOnly : ulong
        {
            Lower = 1UL << 62,
            Upper = 1UL << 63,
        }

        [Flags]
        private enum CompositesOnly
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Low = 5,
            High = 1024 | 4096,
        }

        [Flags]
        private enum NineBits
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            A = 1,
            B = 1 << 2,
            C = 1 << 4,
            D = 1 << 6,
            E = 1 << 8,
            F = 1 << 10,
            G = 1 << 12,
            H = 1 << 14,
            I = 1 << 16,
        }

        [Flags]
        private enum RacedBits
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            A = 1,
            B = 1 << 6,
            C = 1 << 12,
            D = 1 << 20,
        }
    }
}
