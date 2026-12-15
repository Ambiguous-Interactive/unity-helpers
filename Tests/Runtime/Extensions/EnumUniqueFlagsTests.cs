// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Fast")]
    public sealed class EnumUniqueFlagsTests
    {
        private static T[] Collect<T>(T flags)
            where T : unmanaged, Enum
        {
            List<T> values = new List<T>();
            foreach (T flag in flags.GetUniqueFlags())
            {
                values.Add(flag);
            }

            return values.ToArray();
        }

        [Test]
        public void ZeroAndDefaultYieldNothing()
        {
            Assert.That(Collect(SubsetFlags.None), Is.Empty);
            Assert.That(Collect(default(SubsetFlags)), Is.Empty);

            UniqueFlagsEnumerator<SubsetFlags> empty = default;
            Assert.That(empty.MoveNext(), Is.False);
        }

        [Test]
        public void SubsetYieldsDeclaredFlagsInEnumValuesOrder()
        {
            CollectionAssert.AreEqual(
                new[] { SubsetFlags.First, SubsetFlags.Second, SubsetFlags.Pair },
                Collect(SubsetFlags.First | SubsetFlags.Second)
            );
            CollectionAssert.AreEqual(
                new[] { SubsetFlags.First, SubsetFlags.Third },
                Collect(SubsetFlags.First | SubsetFlags.Third)
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    SubsetFlags.First,
                    SubsetFlags.Second,
                    SubsetFlags.Pair,
                    SubsetFlags.Third,
                    SubsetFlags.All,
                },
                Collect(SubsetFlags.All)
            );
        }

        [Test]
        public void CompositeAndAliasValuesAreRetainedAsDeclared()
        {
            List<AliasFlags> expected = new List<AliasFlags>();
            foreach (AliasFlags candidate in EnumValues<AliasFlags>.Values)
            {
                if (candidate == AliasFlags.First)
                {
                    expected.Add(candidate);
                }
            }

            Assert.That(expected.Count, Is.EqualTo(2));
            CollectionAssert.AreEqual(expected.ToArray(), Collect(AliasFlags.First));

            List<AliasFlags> expectedCombined = new List<AliasFlags>();
            foreach (AliasFlags candidate in EnumValues<AliasFlags>.Values)
            {
                if (candidate == AliasFlags.First || candidate == AliasFlags.Second)
                {
                    expectedCombined.Add(candidate);
                }
            }

            Assert.That(expectedCombined.Count, Is.EqualTo(3));
            CollectionAssert.AreEqual(
                expectedCombined.ToArray(),
                Collect(AliasFlags.First | AliasFlags.Second)
            );
        }

        [Test]
        public void UndeclaredBitsAndValuesAreIgnored()
        {
            SubsetFlags withUndeclaredBit = SubsetFlags.First | (SubsetFlags)8;
            CollectionAssert.AreEqual(new[] { SubsetFlags.First }, Collect(withUndeclaredBit));
            Assert.That(Collect((SubsetFlags)8), Is.Empty);
        }

        [Test]
        public void SignedAnd64BitFlagsUseBitwiseMasks()
        {
            CollectionAssert.AreEqual(
                new[]
                {
                    SignedByteFlags.First,
                    SignedByteFlags.Second,
                    SignedByteFlags.High,
                    SignedByteFlags.All,
                },
                Collect(SignedByteFlags.All)
            );
            CollectionAssert.AreEqual(
                new[] { SignedByteFlags.First, SignedByteFlags.High },
                Collect(SignedByteFlags.First | SignedByteFlags.High)
            );
            CollectionAssert.AreEqual(
                new[] { ULongFlags.Low, ULongFlags.High, ULongFlags.Both },
                Collect(ULongFlags.Both)
            );
            CollectionAssert.AreEqual(
                new[] { SignedLongFlags.First, SignedLongFlags.High, SignedLongFlags.All },
                Collect(SignedLongFlags.All)
            );
            CollectionAssert.AreEqual(
                new[] { SignedLongFlags.First, SignedLongFlags.High },
                Collect(SignedLongFlags.First | SignedLongFlags.High)
            );
        }

        [Test]
        public void EnumeratorEqualityTracksStateAndCopiesAreIndependent()
        {
            SubsetFlags value = SubsetFlags.All;
            UniqueFlagsEnumerator<SubsetFlags> left = value.GetUniqueFlags();
            UniqueFlagsEnumerator<SubsetFlags> right = value.GetUniqueFlags();

            Assert.That(left.Equals(right), Is.True);
            Assert.That(left.Equals((object)right), Is.True);
            Assert.That(left.GetHashCode(), Is.EqualTo(right.GetHashCode()));

            Assert.That(left.MoveNext(), Is.True);
            Assert.That(left.Current, Is.EqualTo(SubsetFlags.First));
            Assert.That(left.Equals(right), Is.False);

            UniqueFlagsEnumerator<SubsetFlags> copy = left.GetEnumerator();
            Assert.That(copy.Equals(left), Is.True);
            Assert.That(copy.MoveNext(), Is.True);
            Assert.That(left.Current, Is.EqualTo(SubsetFlags.First));
            Assert.That(copy.Current, Is.EqualTo(SubsetFlags.Second));
        }

        [Test]
        public void GetUniqueFlagsDoesNotAllocateAfterWarmup()
        {
            SubsetFlags value = SubsetFlags.All;
            int count = 0;
            for (int iteration = 0; iteration < 8; ++iteration)
            {
                foreach (SubsetFlags flag in value.GetUniqueFlags())
                {
                    count += (int)flag;
                }
            }

            count = 0;
            GCAssert.DoesNotAllocate(() =>
            {
                foreach (SubsetFlags flag in value.GetUniqueFlags())
                {
                    count += (int)flag;
                }
            });
            Assert.That(count, Is.GreaterThan(0));
        }

        [Test]
        public void AllFlagsReturnsDeclaredBitwiseOr()
        {
            OrFlags all = EnumValues<OrFlags>.AllFlags;
            Assert.That(all, Is.EqualTo(OrFlags.Low | OrFlags.High));
            Assert.That(all.TryConvertToUInt64(out ulong allBits), Is.True);
            Assert.That(allBits, Is.EqualTo((1UL << 63) | 1UL));

            Assert.That(EnumValues<EmptyFlags>.AllFlags, Is.EqualTo(default(EmptyFlags)));

            SignedLongFlags signedAll = EnumValues<SignedLongFlags>.AllFlags;
            Assert.That(signedAll, Is.EqualTo(SignedLongFlags.All));
            Assert.That(signedAll.TryConvertToUInt64(out ulong signedBits), Is.True);
            Assert.That(signedBits, Is.EqualTo(ulong.MaxValue));
        }

        [Flags]
        private enum SubsetFlags
        {
            // None means no flags are set, so it is a valid value and is not obsolete.
            None = 0,
            First = 1,
            Second = 1 << 1,
            Pair = First | Second,
            Third = 1 << 2,
            All = First | Second | Third,
        }

        [Flags]
        private enum AliasFlags
        {
            // None means no flags are set, so it is a valid value and is not obsolete.
            None = 0,
            First = 1,
            AliasFirst = First,
            Second = 2,
        }

        [Flags]
        private enum SignedByteFlags : sbyte
        {
            // None means no flags are set, so it is a valid value and is not obsolete.
            None = 0,
            First = 1,
            Second = 2,
            High = unchecked((sbyte)0x80),
            All = -1,
        }

        [Flags]
        private enum ULongFlags : ulong
        {
            // None means no flags are set, so it is a valid value and is not obsolete.
            None = 0,
            Low = 1UL,
            High = 1UL << 63,
            Both = Low | High,
        }

        [Flags]
        private enum SignedLongFlags : long
        {
            // None means no flags are set, so it is a valid value and is not obsolete.
            None = 0,
            First = 1,
            High = long.MinValue,
            All = -1,
        }

        [Flags]
        private enum OrFlags : ulong
        {
            // None means no flags are set, so it is a valid value and is not obsolete.
            None = 0,
            Low = 1UL,
            High = 1UL << 63,
        }

        private enum EmptyFlags { }
    }
}
