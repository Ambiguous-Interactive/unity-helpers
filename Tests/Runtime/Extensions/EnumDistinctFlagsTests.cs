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
    public sealed class EnumDistinctFlagsTests
    {
        private static T[] Collect<T>(T flags)
            where T : unmanaged, Enum
        {
            List<T> values = new();
            foreach (T flag in flags.GetDistinctFlags())
            {
                values.Add(flag);
            }
            return values.ToArray();
        }

        private static ulong ToBits<T>(T value)
            where T : unmanaged, Enum
        {
            Assert.That(value.TryConvertToUInt64(out ulong bits), Is.True);
            return bits;
        }

        private static void VerifyAgainstReference<T>()
            where T : unmanaged, Enum
        {
            List<ulong> declared = new();
            foreach (T value in EnumValues<T>.Values)
            {
                declared.Add(ToBits(value));
            }

            List<T> masks = new() { default, EnumValues<T>.AllFlags };
            foreach (ulong left in declared)
            {
                foreach (ulong right in declared)
                {
                    masks.Add((T)Enum.ToObject(typeof(T), left | right));
                    masks.Add((T)Enum.ToObject(typeof(T), left | right | 32));
                }
            }

            foreach (T mask in masks)
            {
                ulong maskBits = ToBits(mask);
                SortedSet<ulong> expected = new();
                foreach (ulong bits in declared)
                {
                    if (bits != 0 && (maskBits & bits) == bits)
                    {
                        expected.Add(bits);
                    }
                }

                ulong[] actual = Array.ConvertAll(Collect(mask), ToBits);
                CollectionAssert.AreEqual(expected, actual, mask.ToString());
            }
        }

        [TestCase(0, new int[0])]
        [TestCase(1, new[] { 1 })]
        [TestCase(2, new[] { 2 })]
        [TestCase(3, new[] { 1, 2, 3 })]
        [TestCase(8, new int[0])]
        [TestCase(11, new[] { 1, 2, 3 })]
        public void EachContainedValueAppearsOnce(int mask, int[] expected)
        {
            InputFlags[] values = Collect((InputFlags)mask);
            CollectionAssert.AreEqual(expected, Array.ConvertAll(values, value => (int)value));
        }

        [Test]
        public void UniqueFlagsStillYieldEveryAlias()
        {
            List<int> values = new();
            foreach (InputFlags flag in ((InputFlags)11).GetUniqueFlags())
            {
                values.Add((int)flag);
            }
            CollectionAssert.AreEqual(new[] { 1, 1, 2, 3 }, values);
        }

        [Test]
        public void DistinctFlagsMatchAFilteredReference()
        {
            VerifyAgainstReference<InputFlags>();
            VerifyAgainstReference<ManyAliasFlags>();
            VerifyAgainstReference<SignedByteFlags>();
            VerifyAgainstReference<SparseLongFlags>();
            VerifyAgainstReference<SparseUnsignedFlags>();
            VerifyAgainstReference<EmptyFlags>();
        }

        [Test]
        public void CopiesAreIndependentAndCompareByState()
        {
            InputFlags mask = InputFlags.Both;
            DistinctFlagsEnumerator<InputFlags> left = mask.GetDistinctFlags();
            DistinctFlagsEnumerator<InputFlags> right = mask.GetDistinctFlags();
            Assert.That(left.Equals(right), Is.True);
            Assert.That(left.Equals((object)right), Is.True);
            Assert.That(left.GetHashCode(), Is.EqualTo(right.GetHashCode()));

            Assert.That(left.MoveNext(), Is.True);
            Assert.That(left.Equals(right), Is.False);
            DistinctFlagsEnumerator<InputFlags> copy = left.GetEnumerator();
            Assert.That(copy.MoveNext(), Is.True);
            Assert.That(left.Current, Is.EqualTo(InputFlags.Move));
            Assert.That(copy.Current, Is.EqualTo(InputFlags.Drop));
            Assert.That(copy.MoveNext(), Is.True);
            Assert.That(copy.MoveNext(), Is.False);
            Assert.That(copy.MoveNext(), Is.False);
            Assert.That(copy.Current, Is.EqualTo(default(InputFlags)));

            DistinctFlagsEnumerator<InputFlags> empty = default;
            Assert.That(empty.MoveNext(), Is.False);
        }

        [Test]
        public void WarmEnumerationDoesNotAllocate()
        {
            InputFlags mask = InputFlags.Both;
            int distinct = 0;
            int unique = 0;
            GCAssert.DoesNotAllocate(() =>
            {
                foreach (InputFlags flag in mask.GetDistinctFlags())
                {
                    distinct += (int)flag;
                }
                foreach (InputFlags flag in mask.GetUniqueFlags())
                {
                    unique += (int)flag;
                }
            });
            Assert.That(distinct, Is.GreaterThan(0));
            Assert.That(unique * 6, Is.EqualTo(distinct * 7));
        }

        [Flags]
        private enum InputFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Move = 1,
            Walk = Move,
            Drop = 2,
            Both = Move | Drop,
        }

        [Flags]
        private enum ManyAliasFlags
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            Off = 0,
            First = 1,
            FirstAlias = First,
            OtherAlias = First,
            Second = 2,
            Pair = First | Second,
            Both = Pair,
        }

        [Flags]
        private enum SignedByteFlags : sbyte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            High = sbyte.MinValue,
            Top = High,
            All = -1,
        }

        [Flags]
        private enum SparseLongFlags : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            Far = 1L << 40,
            Sign = long.MinValue,
            Lowest = Sign,
        }

        [Flags]
        private enum SparseUnsignedFlags : ulong
        {
            Low = 1,
            High = 1UL << 63,
            Top = High,
            Both = Low | High,
        }

        [Flags]
        private enum EmptyFlags { }
    }
}
