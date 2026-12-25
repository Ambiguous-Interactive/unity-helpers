// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Fast")]
    public sealed class EnumValuesTypeTests
    {
        [TestCase(null)]
        [TestCase(typeof(int))]
        [TestCase(typeof(Enum))]
        [TestCase(typeof(Sample?))]
        [TestCase(typeof(Sample[]))]
        public void UnsupportedRuntimeTypesHaveNoNamesOrFallback(Type enumType)
        {
            Type errorType =
                enumType == null ? typeof(ArgumentNullException) : typeof(ArgumentException);
            ArgumentException exception = (ArgumentException)
                Assert.Throws(errorType, () => EnumValues.GetNames(enumType));
            Assert.That(exception.ParamName, Is.EqualTo(nameof(enumType)));
            Assert.Throws(errorType, () => EnumValues.GetNamesInDeclarationOrder(enumType));
            Assert.That(EnumValues.TryGetNames(enumType, out ReadOnlySpan<string> names), Is.False);
            Assert.That(names.IsEmpty, Is.True);
            Assert.That(
                EnumValues.TryParseWithFallback(enumType, "1".AsSpan(), false, out object value),
                Is.False
            );
            Assert.That(value, Is.Null);
        }

        [TestCase("First", false, Sample.First)]
        [TestCase("fIrSt", true, Sample.First)]
        [TestCase(" second ", true, Sample.Second)]
        [TestCase("\tSecond\n", false, Sample.Second)]
        [TestCase(" First , Second ", false, (Sample)3)]
        [TestCase("first,SECOND", true, (Sample)3)]
        [TestCase("+42", false, (Sample)42)]
        [TestCase(" -17 ", false, (Sample)(-17))]
        [TestCase("0", false, (Sample)0)]
        public void FallbackUsesOnlyTheRequestedSliceAndMatchesGenericParsing(
            string text,
            bool ignoreCase,
            object expected
        )
        {
            ReadOnlySpan<char> input = ("!" + text + "?").AsSpan(1, text.Length);
            Assert.That(
                EnumNameCache<Sample>.TryParseWithFallback(input, out Sample typed, ignoreCase),
                Is.True
            );
            Assert.That(typed, Is.EqualTo(expected));
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(Sample),
                    input,
                    ignoreCase,
                    out object value
                ),
                Is.True
            );
            Assert.That(value, Is.EqualTo(expected));
            bool strict = EnumNameCache<Sample>.TryParse(input, out _, ignoreCase);
            Assert.That(
                EnumValues.TryParse(typeof(Sample), input, ignoreCase, out object declared),
                Is.EqualTo(strict)
            );
            Assert.That(declared, Is.EqualTo(strict ? expected : null));
            if (strict)
            {
                Assert.That(value, Is.SameAs(declared));
            }
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" \t\n")]
        [TestCase("2147483648")]
        [TestCase("-2147483649")]
        [TestCase("First,")]
        [TestCase("First,,Second")]
        [TestCase("First, Other")]
        [TestCase("First, 2")]
        [TestCase("second")]
        public void InvalidFallbackTextClearsTheOutput(string text)
        {
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(Sample),
                    text.AsSpan(),
                    false,
                    out object value
                ),
                Is.False
            );
            Assert.That(value, Is.Null);
        }

        [TestCase("Foo")]
        [TestCase(" foo ")]
        [TestCase("Foo, Other")]
        [TestCase("Other, FOO")]
        [TestCase(" Other, fOo , Other ")]
        public void FoldedFallbackRejectsAmbiguousTokens(string text)
        {
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(CaseVariant),
                    text.AsSpan(),
                    true,
                    out object value
                ),
                Is.False
            );
            Assert.That(value, Is.Null);
        }

        [Test]
        public void FallbackDistinguishesExactFlagsAndAcceptsEquivalentAliases()
        {
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(CaseVariant),
                    "Foo, FOO".AsSpan(),
                    false,
                    out object exact
                ),
                Is.True
            );
            Assert.That(exact, Is.EqualTo(CaseVariant.Foo | CaseVariant.FOO));
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(SameValueAlias),
                    " fiRst ".AsSpan(),
                    true,
                    out object alias
                ),
                Is.True
            );
            Assert.That(alias, Is.EqualTo(SameValueAlias.First));
        }

        [Test]
        public void FallbackRespectsUnsignedBounds()
        {
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(ULongSample),
                    "18446744073709551615".AsSpan(),
                    false,
                    out object max
                ),
                Is.True
            );
            Assert.That(max, Is.EqualTo(ULongSample.Max));
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(ULongSample),
                    "18446744073709551616".AsSpan(),
                    false,
                    out object overflow
                ),
                Is.False
            );
            Assert.That(overflow, Is.Null);
            Assert.That(
                EnumValues.TryParseWithFallback(
                    typeof(ByteSample),
                    "-1".AsSpan(),
                    false,
                    out object negative
                ),
                Is.False
            );
            Assert.That(negative, Is.Null);
        }

        [Test]
        public void WarmRuntimeTypeNamesAndDeclaredFallbackReuseTheCache()
        {
            Type type = typeof(Sample);
            Assert.That(
                EnumValues.TryParse(
                    type,
                    nameof(Sample.Second).AsSpan(),
                    false,
                    out object expected
                ),
                Is.True
            );
            Assert.That(EnumValues.GetNames(type).Length, Is.EqualTo(3));
            Assert.That(EnumValues.GetNamesInDeclarationOrder(type).Length, Is.EqualTo(3));
            bool matched = true;
            GCAssert.DoesNotAllocate(() =>
            {
                matched =
                    matched
                    && EnumValues.TryGetNames(type, out ReadOnlySpan<string> names)
                    && names == EnumValues.GetNames(type)
                    && EnumValues.GetNamesInDeclarationOrder(type).Length == 3
                    && EnumValues.TryParseWithFallback(
                        type,
                        "sEcOnD".AsSpan(),
                        true,
                        out object parsed
                    )
                    && ReferenceEquals(expected, parsed);
            });
            Assert.That(matched, Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NamesNeedAnEnumWhoseValuesCanBeRead(bool openGeneric)
        {
            Type enumType = Holder<int>.EnumType;
            if (openGeneric)
            {
                enumType = enumType.GetGenericTypeDefinition();
            }

            // Names alone can be readable, so the runtime decides whether the values are.
            bool readable;
            try
            {
                readable = Enum.GetValues(enumType).Length == 1;
            }
            catch (Exception exception)
                when (exception is ArgumentException
                    || exception is InvalidOperationException
                    || exception is NotSupportedException
                )
            {
                readable = false;
            }

            for (int pass = 0; pass < 2; ++pass)
            {
                Assert.That(
                    EnumValues.TryGetNames(enumType, out ReadOnlySpan<string> names),
                    Is.EqualTo(readable)
                );
                Assert.That(names.Length, Is.EqualTo(readable ? 1 : 0));
                Assert.That(
                    EnumValues.TryParse(enumType, "Only".AsSpan(), false, out object value),
                    Is.EqualTo(readable)
                );
                Assert.That(value != null, Is.EqualTo(readable));
            }
        }

        [Test]
        public void ConcurrentNamesAndParsesShareOneCompleteResult()
        {
            Type type = typeof(RacedValues);
            object[] parsed = new object[64];
            bool[] found = new bool[parsed.Length];
            int[] nameCounts = new int[parsed.Length];
            Parallel.For(0, parsed.Length, index =>
            {
                if ((index & 1) == 0)
                {
                    nameCounts[index] = EnumValues.GetNames(type).Length;
                }
                found[index] = EnumValues.TryParse(
                    type,
                    "Third".AsSpan(),
                    false,
                    out parsed[index]
                );
                nameCounts[index] = EnumValues.GetNames(type).Length;
            });
            foreach (object value in parsed)
            {
                Assert.That(value, Is.EqualTo(RacedValues.Third));
                Assert.That(value, Is.SameAs(parsed[0]));
            }
            Assert.That(found, Is.All.True);
            Assert.That(nameCounts, Is.All.EqualTo(4));
        }

        [Test]
        public void TryParseFindsADeclaredName()
        {
            Assert.IsTrue(
                EnumValues.TryParse(typeof(Sample), "Second".AsSpan(), false, out object value)
            );
            Assert.AreEqual(Sample.Second, value);
        }

        [Test]
        public void TryParseHonorsCaseFolding()
        {
            Assert.IsFalse(
                EnumValues.TryParse(typeof(Sample), "second".AsSpan(), false, out object _)
            );
            Assert.IsTrue(
                EnumValues.TryParse(typeof(Sample), "second".AsSpan(), true, out object value)
            );
            Assert.AreEqual(Sample.Second, value);
        }

        [Test]
        public void TryParseRejectsAnAmbiguousCaseInsensitiveMatch()
        {
            Assert.IsTrue(
                EnumValues.TryParse(typeof(CaseVariant), "Foo".AsSpan(), false, out object exact)
            );
            Assert.AreEqual(CaseVariant.Foo, exact);
            Assert.IsFalse(
                EnumValues.TryParse(typeof(CaseVariant), "foo".AsSpan(), true, out object value)
            );
            Assert.IsTrue(value == null);
        }

        [Test]
        public void TryParseAcceptsAliasesOfOneValue()
        {
            Assert.IsTrue(
                EnumValues.TryParse(
                    typeof(SameValueAlias),
                    "Alias".AsSpan(),
                    false,
                    out object value
                )
            );
            Assert.AreEqual(SameValueAlias.First, value);
        }

        [Test]
        public void TryParseRejectsUnknownNamesAndNonEnumTypes()
        {
            Assert.IsFalse(
                EnumValues.TryParse(typeof(Sample), "Missing".AsSpan(), false, out object value)
            );
            Assert.IsTrue(value == null);
            Assert.IsFalse(
                EnumValues.TryParse(typeof(int), "1".AsSpan(), false, out object notEnum)
            );
            Assert.IsTrue(notEnum == null);
            Assert.IsFalse(EnumValues.TryParse(null, "First".AsSpan(), false, out object nullType));
            Assert.IsTrue(nullType == null);
        }

        [Test]
        public void MutatingThePublicValuesArrayDoesNotChangeParsing()
        {
            Array values = EnumValues.Of(typeof(Sample));
            object original = values.GetValue(0);
            values.SetValue((Sample)99, 0);
            try
            {
                Assert.IsTrue(
                    EnumValues.TryParse(
                        typeof(Sample),
                        "Unknown".AsSpan(),
                        false,
                        out object parsed
                    )
                );
                Assert.AreEqual(Sample.Unknown, parsed);
            }
            finally
            {
                values.SetValue(original, 0);
            }
        }

        [Test]
        public void TryFromIntegerAcceptsRepresentableValues()
        {
            Assert.IsTrue(EnumValues.TryFromInteger(typeof(Sample), 2, out object second));
            Assert.AreEqual(Sample.Second, second);
            Assert.IsTrue(EnumValues.TryFromInteger(typeof(Sample), 99, out object undefined));
            Assert.AreEqual((Sample)99, undefined);
            Assert.IsTrue(EnumValues.TryFromInteger(typeof(ByteSample), 255, out object max));
            Assert.AreEqual(ByteSample.Max, max);
        }

        [Test]
        public void TryFromIntegerRejectsOutOfRangeValues()
        {
            Assert.IsFalse(EnumValues.TryFromInteger(typeof(ByteSample), 256, out object tooLarge));
            Assert.IsTrue(tooLarge == null);
            Assert.IsFalse(EnumValues.TryFromInteger(typeof(ByteSample), -1, out object negative));
            Assert.IsTrue(negative == null);
            Assert.IsFalse(EnumValues.TryFromInteger(typeof(ULongSample), -1, out object unsigned));
            Assert.IsTrue(unsigned == null);
            Assert.IsFalse(EnumValues.TryFromInteger(typeof(int), 1, out object notEnum));
            Assert.IsTrue(notEnum == null);
            Assert.IsFalse(EnumValues.TryFromInteger(null, 1, out object nullType));
            Assert.IsTrue(nullType == null);
        }

        private enum Sample
        {
            Unknown = 0,
            First = 1,
            Second = 2,
        }

        [Flags]
        private enum CaseVariant
        {
            Foo = 1,
            FOO = 2,
            Other = 4,
        }

        private enum SameValueAlias
        {
            First = 1,
            Alias = 1,
            FIRST = 1,
        }

        private enum ByteSample : byte
        {
            Zero = 0,
            Max = 255,
        }

        private enum ULongSample : ulong
        {
            Zero = 0,
            Max = ulong.MaxValue,
        }

        private enum RacedValues
        {
            First = -1,
            Second = 0,
            Alias = Second,
            Third = 400,
        }

        private static class Holder<T>
        {
            internal static Type EnumType => typeof(Nested);

            private enum Nested
            {
                Only = 1,
            }
        }
    }
}
