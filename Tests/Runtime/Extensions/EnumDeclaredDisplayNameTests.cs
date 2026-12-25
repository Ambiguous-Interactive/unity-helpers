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
    public sealed class EnumDeclaredDisplayNameTests
    {
        private static void VerifyDeclared<T>(int undeclaredBits)
            where T : unmanaged, Enum
        {
            T undeclared = (T)Enum.ToObject(typeof(T), undeclaredBits);
            VerifyMiss(undeclared);
            Assert.That(undeclared.ToDisplayName(), Is.Not.Empty);
            VerifyMiss(undeclared);

            foreach (T value in EnumValues<T>.Values)
            {
                Assert.That(value.TryGetDeclaredDisplayName(out string name), Is.True);
                Assert.That(name, Is.EqualTo(value.ToDisplayName()));
            }
        }

        private static void VerifyMiss<T>(T value)
            where T : unmanaged, Enum
        {
            Assert.That(value.TryGetDeclaredDisplayName(out string name), Is.False);
            Assert.That(name, Is.Null);
        }

        [TestCase(0, "None")]
        [TestCase(1, "Interact")]
        [TestCase(512, "HoldDrop")]
        [TestCase(513, null)]
        [TestCase(4, null)]
        public void ExactMembersReturnTheirLabelAndEverythingElseFails(int bits, string expected)
        {
            GeneratedCommandFlags value = (GeneratedCommandFlags)bits;
            bool declared = expected != null;
            // The second pass follows calls that format the undeclared values.
            for (int pass = 0; pass < 2; ++pass)
            {
                Assert.That(
                    value.TryGetDeclaredDisplayName(out string generated),
                    Is.EqualTo(declared)
                );
                Assert.That(generated, Is.EqualTo(expected));
                Assert.That(
                    EnumExtensions.TryGetDeclaredDisplayName<GeneratedCommandFlags>(
                        value,
                        out string generic
                    ),
                    Is.EqualTo(declared)
                );
                Assert.That(generic, Is.EqualTo(expected));
                Assert.That(value.ToDisplayName(), Is.Not.Empty);
                Assert.That(
                    EnumDisplayNameCache<GeneratedCommandFlags>.ToDisplayName(value),
                    Is.EqualTo(value.ToDisplayName())
                );
            }
        }

        [Test]
        public void AliasesReturnTheSharedLabel()
        {
            Assert.That(
                GeneratedAliasFlags.Stroll.TryGetDeclaredDisplayName(out string alias),
                Is.True
            );
            Assert.That(alias, Is.EqualTo("Go"));
            Assert.That(
                ((GeneratedAliasFlags)5).TryGetDeclaredDisplayName(out string combined),
                Is.False
            );
            Assert.That(combined, Is.Null);
        }

        [Test]
        public void EveryStorageDistinguishesDeclaredValuesFromCachedText()
        {
            VerifyDeclared<DenseFlags>(5);
            VerifyDeclared<SparseFlags>(513);
            VerifyDeclared<SignedValues>(5);
            VerifyDeclared<WideSignedFlags>(3);
            VerifyDeclared<NoZeroValues>(0);
            VerifyDeclared<EmptyValues>(0);
        }

        [Test]
        public void WarmHitsAndMissesDoNotAllocate()
        {
            DenseFlags denseMiss = DenseFlags.First | DenseFlags.Third;
            SparseFlags sparseMiss = SparseFlags.Low | SparseFlags.High;
            GeneratedCommandFlags generatedMiss = (GeneratedCommandFlags)513;
            int hits = 0;
            int misses = 0;
            GCAssert.DoesNotAllocate(() =>
            {
                hits += DenseFlags.Pair.TryGetDeclaredDisplayName(out _) ? 1 : 0;
                hits += SparseFlags.High.TryGetDeclaredDisplayName(out _) ? 1 : 0;
                hits += SignedValues.Negative.TryGetDeclaredDisplayName(out _) ? 1 : 0;
                hits += WideSignedFlags.Sign.TryGetDeclaredDisplayName(out _) ? 1 : 0;
                hits += GeneratedCommandFlags.Talk.TryGetDeclaredDisplayName(out _) ? 1 : 0;
                misses += denseMiss.TryGetDeclaredDisplayName(out _) ? 0 : 1;
                misses += sparseMiss.TryGetDeclaredDisplayName(out _) ? 0 : 1;
                misses += generatedMiss.TryGetDeclaredDisplayName(out _) ? 0 : 1;
            });
            Assert.That(hits, Is.GreaterThan(0));
            Assert.That(misses * 5, Is.EqualTo(hits * 3));
        }

        [Flags]
        private enum DenseFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("One")]
            First = 1,

            Second = 2,
            Pair = First | Second,
            Third = 4,
        }

        [Flags]
        private enum SparseFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Bottom")]
            Low = 1,

            High = 512,
        }

        private enum SignedValues : sbyte
        {
            Negative = -3,

            [Obsolete("Reserved zero value.")]
            None = 0,
            One = 1,
        }

        [Flags]
        private enum WideSignedFlags : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            One = 1,
            Two = 2,
            Sign = long.MinValue,
        }

        private enum NoZeroValues
        {
            One = 1,
            Two = 2,
        }

        private enum EmptyValues { }
    }
}
