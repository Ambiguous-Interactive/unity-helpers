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
        public void OverlappingGroupsStillComposeWithinSearchBudget()
        {
            const ulong allBits = (1UL << 24) - 1;
            OverlappingGroupFlags value = (OverlappingGroupFlags)allBits;
            string expected = string.Join(
                ", ",
                new[]
                {
                    "G1 AB",
                    "G1 AC",
                    "G2 AB",
                    "G2 AC",
                    "G3 AB",
                    "G3 AC",
                    "G4 AB",
                    "G4 AC",
                    "G5 AB",
                    "G5 AC",
                    "G6 AB",
                    "G6 AC",
                    "G7 AB",
                    "G7 AC",
                    "G8 AB",
                    "G8 AC",
                }
            );

            Assert.That(value.ToDisplayName(), Is.EqualTo(expected));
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
        private enum OverlappingGroupFlags : uint
        {
            [Obsolete("Reserved zero value.")]
            None = 0,

            [EnumDisplayName("G1 AB")]
            G1AB = 0x3U,

            [EnumDisplayName("G1 AC")]
            G1AC = 0x5U,

            [EnumDisplayName("G1 BC")]
            G1BC = 0x6U,

            [EnumDisplayName("G2 AB")]
            G2AB = 0x18U,

            [EnumDisplayName("G2 AC")]
            G2AC = 0x28U,

            [EnumDisplayName("G2 BC")]
            G2BC = 0x30U,

            [EnumDisplayName("G3 AB")]
            G3AB = 0xC0U,

            [EnumDisplayName("G3 AC")]
            G3AC = 0x140U,

            [EnumDisplayName("G3 BC")]
            G3BC = 0x180U,

            [EnumDisplayName("G4 AB")]
            G4AB = 0x600U,

            [EnumDisplayName("G4 AC")]
            G4AC = 0xA00U,

            [EnumDisplayName("G4 BC")]
            G4BC = 0xC00U,

            [EnumDisplayName("G5 AB")]
            G5AB = 0x3000U,

            [EnumDisplayName("G5 AC")]
            G5AC = 0x5000U,

            [EnumDisplayName("G5 BC")]
            G5BC = 0x6000U,

            [EnumDisplayName("G6 AB")]
            G6AB = 0x18000U,

            [EnumDisplayName("G6 AC")]
            G6AC = 0x28000U,

            [EnumDisplayName("G6 BC")]
            G6BC = 0x30000U,

            [EnumDisplayName("G7 AB")]
            G7AB = 0xC0000U,

            [EnumDisplayName("G7 AC")]
            G7AC = 0x140000U,

            [EnumDisplayName("G7 BC")]
            G7BC = 0x180000U,

            [EnumDisplayName("G8 AB")]
            G8AB = 0x600000U,

            [EnumDisplayName("G8 AC")]
            G8AC = 0xA00000U,

            [EnumDisplayName("G8 BC")]
            G8BC = 0xC00000U,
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
