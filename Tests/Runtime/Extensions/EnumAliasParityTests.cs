// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Fast")]
    public sealed class EnumAliasParityTests
    {
        private static void VerifyNames<T>(Func<T, string> convert)
            where T : unmanaged, Enum
        {
            T[] declared = EnumValues<T>.Values.ToArray();
            for (int pass = 0; pass < 2; ++pass)
            {
                foreach (T value in declared)
                {
                    VerifyName(convert, value);
                }
                for (int bits = 0; bits < 8; ++bits)
                {
                    VerifyName(convert, (T)Enum.ToObject(typeof(T), bits));
                }
            }

            foreach (string name in Enum.GetNames(typeof(T)))
            {
                Assert.That(EnumNameCache<T>.TryParse(name.AsSpan(), out T parsed), Is.True, name);
                Assert.That(parsed, Is.EqualTo((T)Enum.Parse(typeof(T), name)), name);
            }
        }

        private static void VerifyName<T>(Func<T, string> convert, T value)
            where T : unmanaged, Enum
        {
            string name = convert(value);
            Assert.That(name, Is.EqualTo(value.ToString("G")), typeof(T).Name);
            Assert.That(
                EnumNameCache<T>.TryParseWithFallback(name.AsSpan(), out T parsed),
                Is.True,
                name
            );
            Assert.That(parsed, Is.EqualTo(value), name);
        }

        [Test]
        public void CachedNamesMatchTheRunningBackendForAliasedTypes()
        {
            VerifyNames<SmallAliases>(EnumNameCache<SmallAliases>.ToCachedName);
            VerifyNames<WideAliases>(EnumNameCache<WideAliases>.ToCachedName);
            VerifyNames<SmallAliasFlags>(EnumNameCache<SmallAliasFlags>.ToCachedName);
            VerifyNames<WideAliasFlags>(EnumNameCache<WideAliasFlags>.ToCachedName);
            VerifyNames<NegativeAliases>(EnumNameCache<NegativeAliases>.ToCachedName);
            VerifyNames<SignedAliasFlags>(EnumNameCache<SignedAliasFlags>.ToCachedName);
            VerifyNames<UnsignedAliasFlags>(EnumNameCache<UnsignedAliasFlags>.ToCachedName);
            VerifyNames<OnlyAliases>(EnumNameCache<OnlyAliases>.ToCachedName);
            VerifyNames<EmptyValues>(EnumNameCache<EmptyValues>.ToCachedName);
        }

        [Test]
        public void ZeroAliasesKeepTheRunningBackendsChoiceForOtherValues()
        {
            VerifyNames<SmallZeroAliasFlags>(EnumNameCache<SmallZeroAliasFlags>.ToCachedName);
            VerifyNames<WideZeroAliasFlags>(EnumNameCache<WideZeroAliasFlags>.ToCachedName);
            VerifyNames<GeneratedZeroAliasFlags>(
                EnumNameCache<GeneratedZeroAliasFlags>.ToCachedName
            );
            VerifyNames<GeneratedZeroAliasFlags>(GeneratedZeroAliasFlagsWEnumHelpers.ToCachedName);
        }

        [Test]
        public void GeneratedNamesMatchTheRunningBackend()
        {
            VerifyNames<GeneratedAliasFlags>(GeneratedAliasFlagsWEnumHelpers.ToCachedName);
            VerifyNames<GeneratedOverlapFlags>(GeneratedOverlapFlagsWEnumHelpers.ToCachedName);
        }

        [TestCase(1, "Go")]
        [TestCase(5, "Go, Wait")]
        public void FirstDeclaredLabelWinsForEveryStorage(int bits, string expected)
        {
            Assert.That(((SmallLabelFlags)bits).ToDisplayName(), Is.EqualTo(expected));
            Assert.That(((WideLabelFlags)bits).ToDisplayName(), Is.EqualTo(expected));
            Assert.That(
                EnumDisplayNameCache<GeneratedAliasFlags>.ToDisplayName((GeneratedAliasFlags)bits),
                Is.EqualTo(expected)
            );
            Assert.That(((GeneratedAliasFlags)bits).ToDisplayName(), Is.EqualTo(expected));
        }

        [Test]
        public void AuthoredLabelsWinOverUnlabelledAliases()
        {
            Assert.That(RenamedValue.OldName.ToDisplayName(), Is.EqualTo("Nice"));
            Assert.That(WideRenamedValue.OldName.ToDisplayName(), Is.EqualTo("Nice"));
            Assert.That(RenamedFlags.OldName.ToDisplayName(), Is.EqualTo("Nice"));
            Assert.That(((RenamedFlags)5).ToDisplayName(), Is.EqualTo("Nice, Wait"));
            Assert.That(((WideRenamedFlags)5).ToDisplayName(), Is.EqualTo("Nice, Wait"));
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(8)]
        public void GeneratedLabelsMatchTheGenericCallWithoutAttributes(int bits)
        {
            GeneratedOverlapFlags overlap = (GeneratedOverlapFlags)bits;
            Assert.That(
                GeneratedOverlapFlagsWEnumHelpers.ToDisplayName(overlap),
                Is.EqualTo(EnumDisplayNameCache<GeneratedOverlapFlags>.ToDisplayName(overlap))
            );

            GeneratedZeroAliasFlags zeroAlias = (GeneratedZeroAliasFlags)bits;
            Assert.That(
                GeneratedZeroAliasFlagsWEnumHelpers.ToDisplayName(zeroAlias),
                Is.EqualTo(EnumDisplayNameCache<GeneratedZeroAliasFlags>.ToDisplayName(zeroAlias))
            );
        }

        [Test]
        public void OverlappingUnlabelledFlagsComposeDeclaredNames()
        {
            GeneratedOverlapFlags combined = GeneratedOverlapFlags.Low | GeneratedOverlapFlags.High;
            Assert.That(combined.ToDisplayName(), Is.EqualTo("Low, High"));
            Assert.That(((GeneratedZeroAliasFlags)3).ToDisplayName(), Is.EqualTo("First, Second"));
        }

        [Test]
        public void WarmAliasedReadsDoNotAllocate()
        {
            Assert.That(SmallAliasFlags.Key0.ToCachedName(), Is.Not.Empty);
            Assert.That(WideAliasFlags.Key0.ToCachedName(), Is.Not.Empty);
            Assert.That(GeneratedZeroAliasFlags.First.ToCachedName(), Is.Not.Empty);
            Assert.That(GeneratedAliasFlags.Walk.ToDisplayName(), Is.Not.Empty);
            GCAssert.DoesNotAllocate(() =>
            {
                _ = SmallAliasFlags.Key0.ToCachedName();
                _ = WideAliasFlags.Key0.ToCachedName();
                _ = GeneratedZeroAliasFlags.First.ToCachedName();
                _ = GeneratedAliasFlags.Walk.ToDisplayName();
            });
        }

        private enum SmallAliases
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Key0 = 1,
            Key1 = 1,
            Key2 = 2,
            Key3 = 3,
        }

        private enum WideAliases
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Key0 = 1,
            Key1 = 1,
            Key2 = 2,
            Key3 = 3,
            Extra = 512,
        }

        [Flags]
        private enum SmallAliasFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Key0 = 1,
            Key1 = 1,
            Key2 = 2,
            Pair = 3,
            Both = 3,
        }

        [Flags]
        private enum WideAliasFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Key0 = 1,
            Key1 = 1,
            Key2 = 2,
            Extra = 512,
        }

        [Flags]
        private enum SmallZeroAliasFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            No = 0,
            A = 1,
            B = 2,
        }

        [Flags]
        private enum WideZeroAliasFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            No = 0,
            A = 1,
            B = 2,
            More = 512,
        }

        private enum NegativeAliases : sbyte
        {
            Low = -2,
            Minus = -1,
            Negative = -1,

            [Obsolete("Reserved zero value.")]
            None = 0,
            One = 1,
        }

        [Flags]
        private enum SignedAliasFlags : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            One = 1,
            Lowest = long.MinValue,
            Sign = long.MinValue,
            All = -1,
        }

        [Flags]
        private enum UnsignedAliasFlags : ulong
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            One = 1,
            High = 1UL << 63,
            Top = 1UL << 63,
            All = ulong.MaxValue,
        }

        private enum OnlyAliases
        {
            First = 1,
            Second = 1,
            Third = 1,
        }

        private enum EmptyValues { }

        private enum RenamedValue
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            OldName = 1,

            [EnumDisplayName("Nice")]
            NewName = 1,
        }

        private enum WideRenamedValue
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            OldName = 1,

            [EnumDisplayName("Nice")]
            NewName = 1,

            Far = 512,
        }

        [Flags]
        private enum RenamedFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName(null)]
            OldName = 1,

            [EnumDisplayName("Nice")]
            NewName = 1,

            Wait = 4,
        }

        [Flags]
        private enum WideRenamedFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            OldName = 1,

            [EnumDisplayName("Nice")]
            NewName = 1,

            Wait = 4,
            Far = 512,
        }

        [Flags]
        private enum SmallLabelFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Go")]
            Walk = 1,

            [EnumDisplayName("Sprint")]
            Run = 1,

            Wait = 4,
        }

        [Flags]
        private enum WideLabelFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Go")]
            Walk = 1,

            [EnumDisplayName("Sprint")]
            Run = 1,

            Wait = 4,
            Another = 512,
        }
    }
}
