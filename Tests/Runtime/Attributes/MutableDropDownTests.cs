// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Scripting;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class MutableDropDownTests
    {
        private const int Inferred = 0;
        private const int Explicit = 1;
        private const int StringList = 2;
        private const int Typed = 3;
        private const int ContextStatic = 4;
        private const int ContextInstance = 5;

        [UnityTearDown]
        public IEnumerator ClearProvidersAndReconcileLogs()
        {
            Instance.Choices = null;
            Provider<List<string>>.Values = null;
            Provider<List<string>>.FailNext = false;
            Provider<int[]>.Values = null;
            Provider<object[]>.Values = null;
            Provider<KeyValuePair<string, int>[]>.Values = null;
            Provider<float[]>.Values = null;
            Provider<double[]>.Values = null;
            Provider<IEnumerable<string>>.Values = null;
            yield return null;
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(Inferred, TestName = "StaticOptions.Inferred.RefreshSharedList")]
        [TestCase(Explicit, TestName = "StaticOptions.Explicit.RefreshSharedList")]
        [TestCase(StringList, TestName = "StaticOptions.StringInList.RefreshSharedList")]
        [TestCase(Typed, TestName = "StaticOptions.Typed.RefreshSharedList")]
        public void SharedListEditsReplaceOnlyChangedSnapshots(int route)
        {
            List<string> source = new() { "A", "B" };
            Provider<List<string>>.Values = source;
            Func<object[]> read = CreateReader(
                route,
                typeof(Provider<List<string>>),
                nameof(Provider<List<string>>.Read)
            );

            object[] first = read();
            CollectionAssert.AreEqual(source, first);
            Assert.AreSame(first, read());

            source[1] = "C";
            object[] second = read();
            CollectionAssert.AreEqual(source, second);
            CollectionAssert.AreEqual(new[] { "A", "B" }, first);
            source.Add("D");
            CollectionAssert.AreEqual(source, read());
            source.RemoveAt(0);
            CollectionAssert.AreEqual(source, read());
            source.Reverse();
            CollectionAssert.AreEqual(source, read());
            source.Clear();
            CollectionAssert.IsEmpty(read());
            source.Add("E");
            CollectionAssert.AreEqual(source, read());

            string replacement = new('E', 1);
            Provider<List<string>>.Values = new List<string> { replacement };
            object[] replaced = read();
            Assert.AreSame(replacement, replaced[0]);
            replaced[0] = "caller edit";
            Assert.AreSame(replacement, read()[0]);
            Assert.AreEqual("caller edit", replaced[0]);
        }

        [Test]
        public void StaticIntegerArrayReflectsEditsWithoutMutatingEarlierResults()
        {
            int[] source = { 2, 4 };
            Provider<int[]>.Values = source;
            Type type = typeof(Provider<int[]>);
            const string Method = nameof(Provider<int[]>.Read);
            WValueDropDownAttribute inferred = new(type, Method);
            WValueDropDownAttribute converted = new(type, Method, typeof(long));
            IntDropDownAttribute integers = new(type, Method);

            object[] boxed = inferred.Options;
            object[] longs = converted.Options;
            int[] initial = integers.Options;
            Assert.AreSame(boxed, inferred.Options);
            Assert.AreSame(longs, converted.Options);
            Assert.AreSame(initial, integers.Options);

            source[0] = 9;
            CollectionAssert.AreEqual(source, inferred.GetOptions(this));
            CollectionAssert.AreEqual(new[] { 9L, 4L }, converted.Options);
            CollectionAssert.AreEqual(source, integers.GetOptions(this));
            Assert.AreEqual(2, boxed[0]);
            Assert.AreEqual(2L, longs[0]);
            Assert.AreEqual(2, initial[0]);
            integers.Options[1] = -1;
            inferred.Options[0] = null;
            CollectionAssert.AreEqual(source, integers.Options);
            CollectionAssert.AreEqual(source, inferred.Options);
        }

        [Test]
        public void InlineArraysReflectReplacementsAndRecoverFromCallerEdits()
        {
            int[] source = { 3, 5 };
            WValueDropDownAttribute numbers = new(source);
            IntDropDownAttribute integers = new(source);
            object[] values = { "7", 11 };
            WValueDropDownAttribute converted = new(typeof(int), values);
            string[] names = { "A", null };
            StringInListAttribute strings = new(names);
            object[] first = numbers.Options;
            int[] original = integers.Options;
            string[] initial = strings.List;
            Assert.AreSame(first, numbers.Options);
            Assert.AreSame(original, integers.Options);
            Assert.AreSame(initial, strings.List);
            Assert.AreEqual(string.Empty, initial[1]);
            CollectionAssert.AreEqual(new[] { 7, 11 }, converted.Options);

            source[1] = 8;
            values[0] = "12";
            names[0] = new string('A', 1);
            CollectionAssert.AreEqual(source, numbers.Options);
            CollectionAssert.AreEqual(source, integers.Options);
            CollectionAssert.AreEqual(new[] { 12, 11 }, converted.Options);
            Assert.AreSame(names[0], strings.List[0]);
            Assert.AreEqual(5, first[1]);
            Assert.AreEqual(5, original[1]);
            Assert.AreNotSame(names[0], initial[0]);

            numbers.Options[0] = "changed";
            converted.Options[0] = null;
            strings.List[0] = "changed";
            Assert.AreEqual(3, numbers.Options[0]);
            Assert.AreEqual(12, converted.Options[0]);
            Assert.AreSame(names[0], strings.List[0]);
        }

        [Test]
        public void EqualReferencesAndStructFieldsStayDistinct()
        {
            string original = new('X', 1);
            string replacement = new('X', 1);
            object[] source = { original, null };
            Provider<object[]>.Values = source;
            WValueDropDownAttribute attribute = new(
                typeof(Provider<object[]>),
                nameof(Provider<object[]>.Read)
            );
            object[] first = attribute.Options;
            source[0] = replacement;
            Assert.AreSame(replacement, attribute.Options[0]);
            Assert.AreSame(original, first[0]);
            Assert.IsTrue(first[1] == null);

            KeyValuePair<string, int>[] pairs = { new(original, 1) };
            Provider<KeyValuePair<string, int>[]>.Values = pairs;
            WValueDropDownAttribute structs = new(
                typeof(Provider<KeyValuePair<string, int>[]>),
                nameof(Provider<KeyValuePair<string, int>[]>.Read)
            );
            object[] before = structs.Options;
            pairs[0] = new KeyValuePair<string, int>(replacement, 1);
            Assert.AreSame(original, ((KeyValuePair<string, int>)before[0]).Key);
            Assert.AreSame(replacement, ((KeyValuePair<string, int>)structs.Options[0]).Key);
        }

        [Test]
        public void NumericComparisonPreservesTheSignOfZero()
        {
            float[] values = { 0f };
            Provider<float[]>.Values = values;
            WValueDropDownAttribute inline = new(values);
            WValueDropDownAttribute method = new(
                typeof(Provider<float[]>),
                nameof(Provider<float[]>.Read)
            );
            Assert.AreEqual(0, BitConverter.SingleToInt32Bits((float)inline.Options[0]));
            Assert.AreEqual(0, BitConverter.SingleToInt32Bits((float)method.Options[0]));
            values[0] = BitConverter.Int32BitsToSingle(int.MinValue);
            Assert.AreEqual(int.MinValue, BitConverter.SingleToInt32Bits((float)inline.Options[0]));
            Assert.AreEqual(int.MinValue, BitConverter.SingleToInt32Bits((float)method.Options[0]));
        }

        [Test]
        public void TypedProviderKeepsExactDoubleBitsAcrossEditsAndResizes()
        {
            double[] source = { 1d, 2d, 3d, 4d, 0d };
            Provider<double[]>.Values = source;
            Func<double[]> read = DropDownValueProvider<double>.FromMethod(
                typeof(Provider<double[]>),
                nameof(Provider<double[]>.Read),
                nameof(WValueDropDownAttribute)
            );
            WValueDropDownAttribute attribute = new(
                typeof(Provider<double[]>),
                nameof(Provider<double[]>.Read)
            );
            object[] boxed = attribute.Options;
            Assert.AreSame(boxed, attribute.Options);
            double[] first = read();
            Assert.AreSame(first, read());
            source[4] = BitConverter.Int64BitsToDouble(long.MinValue);
            object[] updated = attribute.Options;
            Assert.AreNotSame(boxed, updated);
            Assert.AreSame(updated, attribute.Options);
            Assert.AreEqual(0L, BitConverter.DoubleToInt64Bits((double)boxed[4]));
            Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits((double)updated[4]));
            double[] changed = read();
            Assert.AreNotSame(first, changed);
            Assert.AreEqual(0L, BitConverter.DoubleToInt64Bits(first[4]));
            Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits(changed[4]));
            Assert.AreSame(changed, read());
            CollectionAssert.AreEqual(source, changed);
            Provider<double[]>.Values = new[] { 1d, 2d };
            CollectionAssert.AreEqual(Provider<double[]>.Values, read());
            Provider<double[]>.Values = source;
            CollectionAssert.AreEqual(source, read());
            Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits(changed[4]));
        }

        [Test]
        public void DerivedListUsesItsOwnEnumerationOncePerRequest()
        {
            CustomList source = new() { "first", "last" };
            Provider<IEnumerable<string>>.Values = source;
            WValueDropDownAttribute attribute = new(
                typeof(Provider<IEnumerable<string>>),
                nameof(Provider<IEnumerable<string>>.Read)
            );
            CollectionAssert.AreEqual(new[] { "last", "first" }, attribute.Options);
            source[0] = "updated";
            CollectionAssert.AreEqual(new[] { "last", "updated" }, attribute.Options);
            Assert.AreEqual(2, source.enumerations);
        }

        [Test]
        public void StringProjectionRechecksAnInstanceArray()
        {
            Instance source = new();
            StringInListAttribute strings = new(typeof(Instance), nameof(Instance.Read));
            string[] first = strings.GetOptions(source);
            source.values[0] = "new";
            CollectionAssert.AreEqual(new[] { "new" }, strings.GetOptions(source));
            CollectionAssert.AreEqual(new[] { "old" }, first);
            strings.GetOptions(source)[0] = "edited";
            CollectionAssert.AreEqual(new[] { "new" }, strings.GetOptions(source));
        }

        [Test]
        public void AStaticProviderOnTheContextKeepsEarlierChoicesIntact()
        {
            Instance owner = new();
            Instance.Choices = new[] { "old" };
            WValueDropDownAttribute options = new(nameof(Instance.ReadChoices), typeof(string));
            object[] first = options.GetOptions(owner);
            Assert.AreSame(first, options.GetOptions(owner));
            Instance.Choices[0] = "new";
            object[] after = options.GetOptions(owner);
            Assert.AreEqual("old", first[0]);
            Assert.AreEqual("new", after[0]);
            Assert.AreEqual(typeof(string[]), after.GetType());
            after[0] = "edited";
            Assert.AreEqual("new", Instance.Choices[0]);
            Assert.AreEqual("new", options.GetOptions(owner)[0]);
        }

        [Test]
        public void FailedConversionsRetryAndWarnAgainAfterRecovery()
        {
            string warning =
                $"{nameof(WValueDropDownAttribute)}: Unable to convert value at index 1 to {typeof(int).FullName}.";
            object[] source = { 1, "bad", 3 };
            LogAssert.Expect(LogType.Warning, warning);
            WValueDropDownAttribute options = new(typeof(int), source);
            CollectionAssert.AreEqual(new[] { 1, 3 }, options.Options);
            CollectionAssert.AreEqual(new[] { 1, 3 }, options.Options);
            source[1] = "2";
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, options.Options);
            source[1] = null;
            LogAssert.Expect(LogType.Warning, warning);
            CollectionAssert.AreEqual(new[] { 1, 3 }, options.Options);
        }

        [Test]
        public void ProviderRecoversAfterThrowAndNullWithTheSameList()
        {
            List<string> source = new() { "old" };
            Provider<List<string>>.Values = source;
            StringInListAttribute attribute = new(
                typeof(Provider<List<string>>),
                nameof(Provider<List<string>>.Read)
            );
            Assert.AreEqual("old", attribute.List[0]);
            LogAssert.Expect(
                LogType.Warning,
                $"{nameof(WValueDropDownAttribute)}: Invocation of '{typeof(Provider<List<string>>).FullName}.{nameof(Provider<List<string>>.Read)}' threw {nameof(InvalidOperationException)}."
            );
            Provider<List<string>>.FailNext = true;
            CollectionAssert.IsEmpty(attribute.List);
            source[0] = "recovered";
            Assert.AreEqual("recovered", attribute.List[0]);
            Provider<List<string>>.Values = null;
            CollectionAssert.IsEmpty(attribute.List);
            source[0] = "restored";
            Provider<List<string>>.Values = source;
            Assert.AreEqual("restored", attribute.List[0]);
        }

        [TestCase(
            Inferred,
            nameof(IEnumerable.GetEnumerator),
            TestName = "LazyOptions.Inferred.Acquire"
        )]
        [TestCase(Explicit, nameof(IEnumerator.Current), TestName = "LazyOptions.Explicit.Current")]
        [TestCase(
            StringList,
            nameof(IEnumerator.MoveNext),
            TestName = "LazyOptions.StringList.Advance"
        )]
        [TestCase(Typed, nameof(IDisposable.Dispose), TestName = "LazyOptions.Typed.Dispose")]
        [TestCase(
            ContextStatic,
            nameof(IEnumerator.MoveNext),
            TestName = "LazyOptions.Context.Static"
        )]
        [TestCase(
            ContextInstance,
            nameof(IEnumerator.Current),
            TestName = "LazyOptions.Context.Instance"
        )]
        public void EnumerationFailureDiscardsPartialOutputAndRetries(int route, string failure)
        {
            FailingSequence sequence = new();
            Provider<IEnumerable<string>>.Values = sequence;
            Type type = typeof(Provider<IEnumerable<string>>);
            string method = nameof(Provider<IEnumerable<string>>.Read);
            if (route == ContextStatic || route == ContextInstance)
            {
                type = typeof(Instance);
                method =
                    route == ContextStatic
                        ? nameof(Instance.ReadStaticSequence)
                        : nameof(Instance.ReadSequence);
            }
            Func<object[]> read = CreateReader(route, type, method);
            object[] initial = read();
            CollectionAssert.AreEqual(new[] { "A", "B" }, initial);

            sequence.values[0] = "changed";
            sequence.failure = failure;
            LogAssert.Expect(
                LogType.Warning,
                $"{nameof(WValueDropDownAttribute)}: Invocation of '{type.FullName}.{method}' threw {nameof(InvalidOperationException)}."
            );
            CollectionAssert.IsEmpty(read());
            sequence.failure = null;
            sequence.values[1] = "recovered";
            CollectionAssert.AreEqual(new[] { "changed", "recovered" }, read());
            CollectionAssert.AreEqual(new[] { "A", "B" }, initial);
            Assert.AreEqual(
                string.Equals(failure, nameof(IEnumerable.GetEnumerator), StringComparison.Ordinal)
                    ? 2
                    : 3,
                sequence.disposals
            );
        }

        private Func<object[]> CreateReader(int route, Type type, string method)
        {
            switch (route)
            {
                case Inferred:
                    WValueDropDownAttribute inferred = new(type, method);
                    return () => inferred.Options;
                case Explicit:
                    WValueDropDownAttribute explicitType = new(type, method, typeof(string));
                    return () => explicitType.GetOptions(this);
                case StringList:
                    StringInListAttribute strings = new(type, method);
                    return () => strings.List;
                case Typed:
                    return DropDownValueProvider<string>.FromMethod(
                        type,
                        method,
                        nameof(WValueDropDownAttribute)
                    );
                case ContextStatic:
                case ContextInstance:
                    Instance owner = new();
                    WValueDropDownAttribute onContext = new(method, typeof(string));
                    return () => onContext.GetOptions(owner);
                default:
                    throw new ArgumentOutOfRangeException(nameof(route));
            }
        }

        [Preserve]
        private static class Provider<T>
        {
            internal static T Values { get; set; }
            internal static bool FailNext { get; set; }

            [Preserve]
            internal static T Read()
            {
                if (FailNext)
                {
                    FailNext = false;
                    throw new InvalidOperationException();
                }
                return Values;
            }
        }

        private sealed class Instance
        {
            internal static string[] Choices { get; set; }

            internal readonly string[] values = { "old" };

            [Preserve]
            internal static string[] ReadChoices()
            {
                return Choices;
            }

            [Preserve]
            internal static IEnumerable<string> ReadStaticSequence()
            {
                return Provider<IEnumerable<string>>.Values;
            }

            [Preserve]
            internal IEnumerable<string> ReadSequence()
            {
                return Provider<IEnumerable<string>>.Values;
            }

            [Preserve]
            internal string[] Read()
            {
                return values;
            }
        }

        private sealed class FailingSequence : IEnumerable<string>, IEnumerator<string>
        {
            public string Current
            {
                get
                {
                    if (_index == 1)
                    {
                        ThrowIfRequested(nameof(Current));
                    }
                    return values[_index];
                }
            }

            object IEnumerator.Current => Current;

            internal readonly string[] values = { "A", "B" };
            internal string failure;
            internal int disposals;
            private int _index;

            public IEnumerator<string> GetEnumerator()
            {
                ThrowIfRequested(nameof(GetEnumerator));
                Reset();
                return this;
            }

            public bool MoveNext()
            {
                ++_index;
                if (_index == 1)
                {
                    ThrowIfRequested(nameof(MoveNext));
                }
                return _index < values.Length;
            }

            public void Reset()
            {
                _index = -1;
            }

            public void Dispose()
            {
                ++disposals;
                ThrowIfRequested(nameof(Dispose));
            }

            private void ThrowIfRequested(string operation)
            {
                if (string.Equals(operation, failure, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException();
                }
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }

        private sealed class CustomList : List<string>, IEnumerable
        {
            internal int enumerations;

            IEnumerator IEnumerable.GetEnumerator()
            {
                ++enumerations;
                for (int index = Count - 1; 0 <= index; --index)
                {
                    yield return this[index];
                }
            }
        }
    }
}
