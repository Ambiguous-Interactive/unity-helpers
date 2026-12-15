// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Fast")]
    public sealed class EnumNameCacheFallbackTests
    {
        [Test]
        public void DeclaredNameFastPathMatchesTryParse()
        {
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    nameof(FlagsValues.First).AsSpan(),
                    out FlagsValues ordinal
                ),
                Is.True
            );
            Assert.That(ordinal, Is.EqualTo(FlagsValues.First));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "second".AsSpan(),
                    out FlagsValues folded,
                    ignoreCase: true
                ),
                Is.True
            );
            Assert.That(folded, Is.EqualTo(FlagsValues.Second));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "second".AsSpan(),
                    out FlagsValues exact
                ),
                Is.False
            );
            Assert.That(exact, Is.EqualTo(default(FlagsValues)));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "fIrSt".AsSpan(),
                    out FlagsValues comparisonFolded,
                    StringComparison.OrdinalIgnoreCase
                ),
                Is.True
            );
            Assert.That(comparisonFolded, Is.EqualTo(FlagsValues.First));
            Assert.That(
                EnumNameCache<AliasValues>.TryParseWithFallback(
                    nameof(AliasValues.Alias).AsSpan(),
                    out AliasValues alias
                ),
                Is.True
            );
            Assert.That(alias, Is.EqualTo(AliasValues.First));
        }

        [Test]
        public void StrictTryParseRemainsDeclaredOnly()
        {
            Assert.That(
                EnumNameCache<FlagsValues>.TryParse("1".AsSpan(), out FlagsValues strict),
                Is.False
            );
            Assert.That(strict, Is.EqualTo(default(FlagsValues)));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParse(nameof(FlagsValues.First).AsSpan(), out strict),
                Is.True
            );
            Assert.That(strict, Is.EqualTo(FlagsValues.First));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "1".AsSpan(),
                    out FlagsValues fallback
                ),
                Is.True
            );
            Assert.That(fallback, Is.EqualTo(FlagsValues.First));
        }

        [Test]
        public void NumericStringsFallBackIncludingUndefinedValues()
        {
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "1".AsSpan(),
                    out FlagsValues value
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagsValues.First));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback("999".AsSpan(), out value),
                Is.True
            );
            Assert.That(value, Is.EqualTo((FlagsValues)999));

            Assert.That(
                EnumNameCache<SignedValues>.TryParseWithFallback(
                    "-2".AsSpan(),
                    out SignedValues signed
                ),
                Is.True
            );
            Assert.That(signed, Is.EqualTo(SignedValues.Negative));
            Assert.That(
                EnumNameCache<SignedValues>.TryParseWithFallback("-1".AsSpan(), out signed),
                Is.True
            );
            Assert.That(signed, Is.EqualTo((SignedValues)(-1)));
            Assert.That(
                EnumNameCache<SignedValues>.TryParseWithFallback("+2".AsSpan(), out signed),
                Is.True
            );
            Assert.That(signed, Is.EqualTo(SignedValues.Positive));

            Assert.That(
                EnumNameCache<UnsignedValues>.TryParseWithFallback(
                    "255".AsSpan(),
                    out UnsignedValues unsigned
                ),
                Is.True
            );
            Assert.That(unsigned, Is.EqualTo(UnsignedValues.Last));
            Assert.That(
                EnumNameCache<UnsignedValues>.TryParseWithFallback("128".AsSpan(), out unsigned),
                Is.True
            );
            Assert.That(unsigned, Is.EqualTo((UnsignedValues)128));
            Assert.That(
                EnumNameCache<UnsignedValues>.TryParseWithFallback("-1".AsSpan(), out unsigned),
                Is.False
            );
            Assert.That(unsigned, Is.EqualTo(default(UnsignedValues)));
            Assert.That(
                EnumNameCache<UnsignedValues>.TryParseWithFallback("256".AsSpan(), out unsigned),
                Is.False
            );
            Assert.That(unsigned, Is.EqualTo(default(UnsignedValues)));

            Assert.That(
                EnumNameCache<ULongValues>.TryParseWithFallback(
                    "9223372036854775808".AsSpan(),
                    out ULongValues high
                ),
                Is.True
            );
            Assert.That(high, Is.EqualTo(ULongValues.High));
            Assert.That(
                EnumNameCache<ULongValues>.TryParseWithFallback(
                    "18446744073709551615".AsSpan(),
                    out high
                ),
                Is.True
            );
            Assert.That(high, Is.EqualTo((ULongValues)ulong.MaxValue));
            Assert.That(
                EnumNameCache<ULongValues>.TryParseWithFallback("-1".AsSpan(), out high),
                Is.False
            );
            Assert.That(high, Is.EqualTo(default(ULongValues)));

            Assert.That(
                EnumNameCache<LongValues>.TryParseWithFallback(
                    "-9223372036854775808".AsSpan(),
                    out LongValues low
                ),
                Is.True
            );
            Assert.That(low, Is.EqualTo(LongValues.Negative));
        }

        [Test]
        public void WhitespaceIsHandledByFallback()
        {
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    " First ".AsSpan(),
                    out FlagsValues value
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagsValues.First));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback("\tSecond\r\n".AsSpan(), out value),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagsValues.Second));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback("  3  ".AsSpan(), out value),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagsValues.All));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    " First , Second ".AsSpan(),
                    out value
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagsValues.All));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback("--1--".AsSpan(2, 1), out value),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagsValues.First));
        }

        [Test]
        public void CommaSeparatedFlagNamesCombine()
        {
            Assert.That(
                EnumNameCache<FlagBits>.TryParseWithFallback(
                    "First, Second".AsSpan(),
                    out FlagBits value
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagBits.First | FlagBits.Second));
            Assert.That(
                EnumNameCache<FlagBits>.TryParseWithFallback("First,Third".AsSpan(), out value),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagBits.First | FlagBits.Third));
            Assert.That(
                EnumNameCache<FlagBits>.TryParseWithFallback(
                    " first , THIRD ".AsSpan(),
                    out value,
                    ignoreCase: true
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo(FlagBits.First | FlagBits.Third));
            Assert.That(
                EnumNameCache<FlagBits>.TryParseWithFallback(
                    "first, third".AsSpan(),
                    out value,
                    ignoreCase: false
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(FlagBits)));
            Assert.That(
                EnumNameCache<FlagBits>.TryParseWithFallback("First, Unknown".AsSpan(), out value),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(FlagBits)));
        }

        [Test]
        public void ConflictingCaseInsensitiveNamesFailWithoutFallback()
        {
            Assert.That(
                EnumNameCache<CaseValues>.TryParseWithFallback(
                    "FIRST".AsSpan(),
                    out CaseValues value,
                    ignoreCase: true
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(CaseValues)));
            Assert.That(
                EnumNameCache<CaseValues>.TryParseWithFallback(
                    "First".AsSpan(),
                    out value,
                    StringComparison.OrdinalIgnoreCase
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(CaseValues)));
            Assert.That(
                EnumNameCache<CaseValues>.TryParseWithFallback(
                    "First".AsSpan(),
                    out CaseValues exact
                ),
                Is.True
            );
            Assert.That(exact, Is.EqualTo(CaseValues.First));
            Assert.That(
                EnumNameCache<CaseValues>.TryParseWithFallback(
                    "first".AsSpan(),
                    out CaseValues folded
                ),
                Is.True
            );
            Assert.That(folded, Is.EqualTo(CaseValues.first));
            Assert.That(
                EnumNameCache<CaseValues>.TryParseWithFallback(
                    "1".AsSpan(),
                    out CaseValues numeric
                ),
                Is.True
            );
            Assert.That(numeric, Is.EqualTo(CaseValues.First));
            Assert.That(
                EnumNameCache<CaseValues>.TryParseWithFallback(
                    " First ".AsSpan(),
                    out CaseValues padded,
                    ignoreCase: true
                ),
                Is.False
            );
            Assert.That(padded, Is.EqualTo(default(CaseValues)));
            Assert.That(
                EnumNameCache<AmbiguousFlagValues>.TryParseWithFallback(
                    " FIRST, Second ".AsSpan(),
                    out AmbiguousFlagValues commaSeparated,
                    ignoreCase: true
                ),
                Is.False
            );
            Assert.That(commaSeparated, Is.EqualTo(default(AmbiguousFlagValues)));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    " first ".AsSpan(),
                    out FlagsValues unambiguousPadded,
                    ignoreCase: true
                ),
                Is.True
            );
            Assert.That(unambiguousPadded, Is.EqualTo(FlagsValues.First));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    " first , second ".AsSpan(),
                    out FlagsValues unambiguousComma,
                    ignoreCase: true
                ),
                Is.True
            );
            Assert.That(unambiguousComma, Is.EqualTo(FlagsValues.All));
            Assert.That(
                EnumNameCache<AmbiguousFlagValues>.TryParseWithFallback(
                    " 2 ".AsSpan(),
                    out AmbiguousFlagValues numericFallback
                ),
                Is.True
            );
            Assert.That(numericFallback, Is.EqualTo((AmbiguousFlagValues)2));
        }

        [Test]
        public void UndefinedComparisonValuesFailClosedWithoutThrowing()
        {
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "First".AsSpan(),
                    out FlagsValues value,
                    (StringComparison)(-1)
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(FlagsValues)));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "First".AsSpan(),
                    out value,
                    (StringComparison)int.MaxValue
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(FlagsValues)));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        [TestCase("\t\r\n")]
        [TestCase("Unknown")]
        [TestCase("First,")]
        [TestCase(",First")]
        [TestCase("First,,Second")]
        [TestCase("0x1")]
        [TestCase("First, Unknown")]
        public void InvalidEmptyAndWhitespaceInputsFailWithDefault(string text)
        {
            ReadOnlySpan<char> span = text == null ? default(ReadOnlySpan<char>) : text.AsSpan();
            FlagsValues value = FlagsValues.All;

            Assert.That(EnumNameCache<FlagsValues>.TryParseWithFallback(span, out value), Is.False);
            Assert.That(value, Is.EqualTo(default(FlagsValues)));
        }

        [Test]
        public void InvalidAndCultureComparisonsFollowTheComparisonPolicy()
        {
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "First".AsSpan(),
                    out FlagsValues value,
                    (StringComparison)(-1)
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(FlagsValues)));
            Assert.That(
                EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "1".AsSpan(),
                    out value,
                    (StringComparison)int.MaxValue
                ),
                Is.False
            );
            Assert.That(value, Is.EqualTo(default(FlagsValues)));

            StringComparison[] cultureComparisons =
            {
                StringComparison.CurrentCulture,
                StringComparison.CurrentCultureIgnoreCase,
                StringComparison.InvariantCulture,
                StringComparison.InvariantCultureIgnoreCase,
            };
            foreach (StringComparison comparison in cultureComparisons)
            {
                Assert.That(
                    EnumNameCache<FlagsValues>.TryParseWithFallback(
                        "First".AsSpan(),
                        out FlagsValues declared,
                        comparison
                    ),
                    Is.True
                );
                Assert.That(declared, Is.EqualTo(FlagsValues.First));
                Assert.That(
                    EnumNameCache<FlagsValues>.TryParseWithFallback(
                        "1".AsSpan(),
                        out FlagsValues numeric,
                        comparison
                    ),
                    Is.False
                );
                Assert.That(numeric, Is.EqualTo(default(FlagsValues)));
                Assert.That(
                    EnumNameCache<FlagsValues>.TryParseWithFallback(
                        " First ".AsSpan(),
                        out FlagsValues trimmed,
                        comparison
                    ),
                    Is.False
                );
                Assert.That(trimmed, Is.EqualTo(default(FlagsValues)));
            }
        }

        [Test]
        public void DeclaredFastPathDoesNotAllocate()
        {
            FlagsValues parsed = default;
            for (int iteration = 0; iteration < 8; ++iteration)
            {
                _ = EnumNameCache<FlagsValues>.TryParseWithFallback(
                    nameof(FlagsValues.First).AsSpan(),
                    out parsed
                );
                _ = EnumNameCache<FlagsValues>.TryParseWithFallback(
                    "second".AsSpan(),
                    out parsed,
                    ignoreCase: true
                );
            }

            bool matched = true;
            GCAssert.DoesNotAllocate(() =>
            {
                matched =
                    matched
                    && EnumNameCache<FlagsValues>.TryParseWithFallback(
                        nameof(FlagsValues.First).AsSpan(),
                        out FlagsValues exact
                    )
                    && exact == FlagsValues.First
                    && EnumNameCache<FlagsValues>.TryParseWithFallback(
                        "second".AsSpan(),
                        out FlagsValues folded,
                        ignoreCase: true
                    )
                    && folded == FlagsValues.Second;
            });
            Assert.That(matched, Is.True);
        }

        [Flags]
        private enum FlagsValues
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            Second = 2,
            All = First | Second,
        }

        [Flags]
        private enum FlagBits
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            Second = 2,
            Third = 4,
        }

        private enum AliasValues
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            Alias = 1,
        }

        private enum SignedValues
        {
            Negative = -2,
            Zero = 0,
            Positive = 2,
        }

        private enum UnsignedValues : byte
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            First = 1,
            Last = 255,
        }

        private enum LongValues : long
        {
            Negative = long.MinValue,
            Zero = 0,
        }

        private enum ULongValues : ulong
        {
            [Obsolete("Reserved zero value.")]
            None = 0,
            High = 1UL << 63,
        }

        private enum CaseValues
        {
            First = 1,
            first = 2,
        }

        [Flags]
        private enum AmbiguousFlagValues
        {
            First = 1,
            FIRST = 2,
            Second = 4,
        }
    }
}
