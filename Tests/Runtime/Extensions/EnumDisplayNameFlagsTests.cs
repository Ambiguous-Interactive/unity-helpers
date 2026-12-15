// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Fast")]
    public sealed class EnumDisplayNameFlagsTests
    {
        [Test]
        public void SingleDeclaredValuesUseAttributeOrFieldName()
        {
            Assert.That(default(UiFlags).ToDisplayName(), Is.EqualTo("None"));
            Assert.That(UiFlags.Read.ToDisplayName(), Is.EqualTo("Read Access"));
            Assert.That(UiFlags.Write.ToDisplayName(), Is.EqualTo("Write Access"));
            Assert.That(UiFlags.Execute.ToDisplayName(), Is.EqualTo(nameof(UiFlags.Execute)));
        }

        [Test]
        public void UndeclaredCombinationComposesInDeclaredOrder()
        {
            UiFlags combined = UiFlags.Read | UiFlags.Execute;

            Assert.That(combined.ToDisplayName(), Is.EqualTo("Read Access, Execute"));
        }

        [Test]
        public void DeclaredCompositeMemberWinsOverComposition()
        {
            Assert.That(UiFlags.Composite.ToDisplayName(), Is.EqualTo(nameof(UiFlags.Composite)));
            Assert.That(UiFlags.All.ToDisplayName(), Is.EqualTo(nameof(UiFlags.All)));
        }

        [Test]
        public void DeclaredZeroWinsAndUndeclaredZeroFallsBackToRuntimeFormat()
        {
            Assert.That(default(UiFlags).ToDisplayName(), Is.EqualTo("None"));

            NoZeroFlags zero = default(NoZeroFlags);
            Assert.That(zero.ToDisplayName(), Is.EqualTo(zero.ToString("G")));
        }

        [Test]
        public void UndeclaredBitsFallBackToRuntimeFormat()
        {
            NoZeroFlags combined = (NoZeroFlags)(1 | 4);

            Assert.That(combined.ToDisplayName(), Is.EqualTo(combined.ToString("G")));
        }

        [Test]
        public void BitsCoveredOnlyByCompositeValueFallBackToRuntimeFormat()
        {
            CompositeOnlyFlags value = (CompositeOnlyFlags)1;

            Assert.That(value.ToDisplayName(), Is.EqualTo(value.ToString("G")));
            Assert.That(value.ToDisplayName(), Is.Not.EqualTo(nameof(CompositeOnlyFlags.Pair)));
        }

        [Test]
        public void CompositionUsesDeclarationOrderForOutOfOrderEnums()
        {
            DeclaredOrderFlags combined = DeclaredOrderFlags.One | DeclaredOrderFlags.Two;

            Assert.That(combined.ToDisplayName(), Is.EqualTo("Two, One"));
        }

        [Test]
        public void EqualSizeCoversChooseEarliestDeclaredSequence()
        {
            TieCoverFlags combined = (TieCoverFlags)7;

            Assert.That(combined.ToDisplayName(), Is.EqualTo("Two, Five"));
        }

        [Test]
        public void MinimalCompositeCoverIsChosenOverIncompleteGreedySelection()
        {
            GreedyFlags combined = GreedyFlags.First | GreedyFlags.Second | GreedyFlags.Third;

            Assert.That(combined.ToDisplayName(), Is.EqualTo("Pair, Third"));
        }

        [Test]
        public void OverlappingCompositeCoverFindsAValidDecomposition()
        {
            OverlappingCoverFlags combined = (OverlappingCoverFlags)7;
            OverlappingCoverFlags oneAndFour =
                OverlappingCoverFlags.One | OverlappingCoverFlags.Four;

            Assert.That(combined.ToDisplayName(), Is.EqualTo("Pair, Four"));
            Assert.That(oneAndFour.ToDisplayName(), Is.EqualTo("One, Four"));
        }

        [Test]
        public void NullDisplayNameAttributeFallsBackToFieldName()
        {
            Assert.That(
                NullDisplayNameFlags.ReadWrite.ToDisplayName(),
                Is.EqualTo(nameof(NullDisplayNameFlags.ReadWrite))
            );
        }

        [Test]
        public void AliasesAreEmittedOnceByComposition()
        {
            string aliasName = AliasedSmallFlags.First.ToDisplayName();
            Assert.That(AliasedSmallFlags.AliasFirst.ToDisplayName(), Is.EqualTo(aliasName));

            AliasedSmallFlags combined =
                AliasedSmallFlags.First | AliasedSmallFlags.Second | AliasedSmallFlags.Third;
            string composed = combined.ToDisplayName();
            string otherAlias = string.Equals(aliasName, "Alias One", StringComparison.Ordinal)
                ? "Alias Two"
                : "Alias One";

            Assert.That(
                composed,
                Is.EqualTo(
                    aliasName
                        + ", "
                        + AliasedSmallFlags.Second.ToDisplayName()
                        + ", "
                        + AliasedSmallFlags.Third.ToDisplayName()
                )
            );
            Assert.That(composed, Does.Not.Contain(otherAlias));
        }

        [Test]
        public void SparseAliasesAreEmittedOnceByComposition()
        {
            string aliasName = AliasedSparseFlags.First.ToDisplayName();
            Assert.That(AliasedSparseFlags.AliasFirst.ToDisplayName(), Is.EqualTo(aliasName));

            AliasedSparseFlags combined = AliasedSparseFlags.First | AliasedSparseFlags.High;
            string composed = combined.ToDisplayName();
            string otherAlias = string.Equals(aliasName, "Sparse Alias", StringComparison.Ordinal)
                ? "Sparse Other"
                : "Sparse Alias";

            Assert.That(composed, Is.EqualTo(aliasName + ", High Flag"));
            Assert.That(composed, Does.Not.Contain(otherAlias));
        }

        [Test]
        public void SignedAnd64BitFlagsComposeWithBitwiseMasks()
        {
            SignedByteFlags signedByte = SignedByteFlags.First | SignedByteFlags.Sign;
            Assert.That(signedByte.ToDisplayName(), Is.EqualTo("Pos One, Sign Bit"));
            Assert.That(
                SignedByteFlags.All.ToDisplayName(),
                Is.EqualTo(nameof(SignedByteFlags.All))
            );

            ULongComposeFlags high = ULongComposeFlags.Low | ULongComposeFlags.High;
            Assert.That(high.ToDisplayName(), Is.EqualTo("Low Bit, High Bit"));

            SignedLongComposeFlags lowest =
                SignedLongComposeFlags.One | SignedLongComposeFlags.Lowest;
            Assert.That(lowest.ToDisplayName(), Is.EqualTo("One, Lowest"));
        }

        [Test]
        public void SmallFlagsCacheComposedStringsAndDoNotAllocate()
        {
            SmallCachedFlags combined = SmallCachedFlags.First | SmallCachedFlags.Upper;

            string first = combined.ToDisplayName();
            string second = combined.ToDisplayName();

            Assert.That(first, Is.EqualTo("First, Upper"));
            Assert.That(second, Is.SameAs(first));
            GCAssert.DoesNotAllocate(() =>
            {
                _ = combined.ToDisplayName();
            });
        }

        [Test]
        public void SparseFlagsComposeEveryCallWithoutCachingCombinations()
        {
            Assert.That(
                SparseFlags.First.ToDisplayName(),
                Is.SameAs(SparseFlags.First.ToDisplayName())
            );

            SparseFlags combined = SparseFlags.First | SparseFlags.Huge;
            string first = combined.ToDisplayName();
            string second = combined.ToDisplayName();

            Assert.That(first, Is.EqualTo("First, Huge"));
            Assert.That(second, Is.EqualTo(first));
            Assert.That(second, Is.Not.SameAs(first));
        }

        [Test]
        public void NonFlagsEnumDoesNotComposeUndeclaredValues()
        {
            NonFlagsDisplay combined = (NonFlagsDisplay)(1 | 2);

            Assert.That(combined.ToDisplayName(), Is.EqualTo(combined.ToString("G")));
        }

        [Flags]
        private enum UiFlags : byte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Read Access")]
            Read = 1,

            [EnumDisplayName("Write Access")]
            Write = 2,

            Composite = Read | Write,

            [EnumDisplayName("Execute")]
            Execute = 4,

            All = Read | Write | Execute,
        }

        [Flags]
        private enum NoZeroFlags : byte
        {
            First = 1,
            Second = 2,
            Composite = First | Second,
        }

        [Flags]
        private enum CompositeOnlyFlags : byte
        {
            Pair = 1 | 2,
            Other = 8,
        }

        [Flags]
        private enum GreedyFlags : byte
        {
            First = 1,
            Second = 2,
            Pair = First | Second,
            Third = 4,
        }

        [Flags]
        private enum OverlappingCoverFlags : byte
        {
            One = 1,
            Pair = 3,
            Four = 4,
        }

        [Flags]
        private enum NullDisplayNameFlags : byte
        {
            Read = 1,
            Write = 2,

            [EnumDisplayName(null)]
            ReadWrite = Read | Write,
        }

        [Flags]
        private enum DeclaredOrderFlags : byte
        {
            Two = 2,
            One = 1,
        }

        [Flags]
        private enum TieCoverFlags : byte
        {
            Two = 2,
            Three = 3,
            Five = 5,
            Six = 6,
        }

        [Flags]
        private enum AliasedSmallFlags : byte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Alias One")]
            First = 1,

            [EnumDisplayName("Alias Two")]
            AliasFirst = 1,

            [EnumDisplayName("Second Name")]
            Second = 2,

            [EnumDisplayName("Third Name")]
            Third = 4,
        }

        [Flags]
        private enum AliasedSparseFlags : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Sparse Alias")]
            First = 1,

            [EnumDisplayName("Sparse Other")]
            AliasFirst = 1,

            [EnumDisplayName("High Flag")]
            High = 1L << 40,
        }

        [Flags]
        private enum SignedByteFlags : sbyte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Pos One")]
            First = 1,

            [EnumDisplayName("Pos Two")]
            Second = 2,

            [EnumDisplayName("Sign Bit")]
            Sign = unchecked((sbyte)0x80),

            All = -1,
        }

        [Flags]
        private enum ULongComposeFlags : ulong
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("Low Bit")]
            Low = 1UL,

            [EnumDisplayName("High Bit")]
            High = 1UL << 63,
        }

        [Flags]
        private enum SignedLongComposeFlags : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("One")]
            One = 1L,

            [EnumDisplayName("Lowest")]
            Lowest = long.MinValue,
        }

        [Flags]
        private enum SmallCachedFlags : byte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("First")]
            First = 1,

            [EnumDisplayName("Second")]
            Second = 2,

            [EnumDisplayName("Third")]
            Third = 4,

            [EnumDisplayName("Upper")]
            Upper = 240,
        }

        [Flags]
        private enum SparseFlags : long
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("First")]
            First = 1,

            [EnumDisplayName("Huge")]
            Huge = 1L << 40,
        }

        private enum NonFlagsDisplay
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            Second = 2,
        }
    }
}
