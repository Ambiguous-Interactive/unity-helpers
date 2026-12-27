// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [Category("Fast")]
    public sealed class ImplementedGenericInterfaceTests
    {
        [TestCase(
            typeof(Listener<int>),
            typeof(IHandler<,>),
            2,
            TestName = "Interfaces.Multiple.PreserveOrder"
        )]
        [TestCase(
            typeof(Listener<int>),
            typeof(ITag<>),
            1,
            TestName = "Interfaces.OtherDefinition.SameType"
        )]
        [TestCase(
            typeof(Listener<string>),
            typeof(ITag<>),
            1,
            TestName = "Interfaces.OtherOwner.SameDefinition"
        )]
        [TestCase(
            typeof(ITextHandler),
            typeof(IHandler<,>),
            1,
            TestName = "Interfaces.Inherited.Interface"
        )]
        [TestCase(
            typeof(int),
            typeof(IComparable<>),
            1,
            TestName = "Interfaces.ValueType.Comparable"
        )]
        [TestCase(
            typeof(Dictionary<string, int[]>),
            typeof(IEnumerable<>),
            1,
            TestName = "Interfaces.Nested.Arguments"
        )]
        public void MatchesAndArgumentsFollowReflection(Type owner, Type definition, int count)
        {
            List<Type> expected = new();
            foreach (Type candidate in owner.GetInterfaces())
            {
                if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == definition)
                {
                    expected.Add(candidate);
                }
            }

            Assert.AreEqual(count, expected.Count);
            for (int pass = 0; pass < 2; ++pass)
            {
                ReadOnlySpan<Type> matches = ReflectionHelpers.GetImplementedGenericInterfaces(
                    owner,
                    definition
                );
                Assert.AreEqual(count, matches.Length);
                int index = 0;
                foreach (Type match in matches)
                {
                    Assert.AreEqual(expected[index], match);
                    CollectionAssert.AreEqual(
                        match.GetGenericArguments(),
                        ReflectionHelpers.GetGenericArguments(match).ToArray()
                    );
                    ++index;
                }

                Assert.IsTrue(
                    ReflectionHelpers.TryGetImplementedGenericInterface(
                        owner,
                        definition,
                        out Type first
                    )
                );
                Assert.AreEqual(expected[0], first);
                Type[] arguments = first.GetGenericArguments();
                for (int argumentIndex = 0; argumentIndex < arguments.Length; ++argumentIndex)
                {
                    Assert.IsTrue(
                        ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                            owner,
                            definition,
                            argumentIndex,
                            out Type argument
                        )
                    );
                    Assert.AreEqual(arguments[argumentIndex], argument);
                }
            }
        }

        [TestCase(null, typeof(IHandler<,>), TestName = "Interfaces.Null.Owner")]
        [TestCase(typeof(Listener<int>), null, TestName = "Interfaces.Null.Definition")]
        [TestCase(
            typeof(Listener<>),
            typeof(IHandler<,>),
            TestName = "Interfaces.OpenOwner.ClosedBase"
        )]
        [TestCase(
            typeof(Listener<>),
            typeof(ITag<>),
            TestName = "Interfaces.OpenOwner.OpenInterface"
        )]
        [TestCase(
            typeof(Listener<int>),
            typeof(IHandler<string, int>),
            TestName = "Interfaces.ClosedDefinition.Rejected"
        )]
        [TestCase(
            typeof(Listener<int>),
            typeof(ITextHandler),
            TestName = "Interfaces.NonGeneric.Rejected"
        )]
        [TestCase(
            typeof(Listener<int>),
            typeof(Listener<>),
            TestName = "Interfaces.GenericClass.Rejected"
        )]
        [TestCase(
            typeof(IHandler<string, int>),
            typeof(IHandler<,>),
            TestName = "Interfaces.Self.Excluded"
        )]
        [TestCase(typeof(Listener<int>), typeof(IList<>), TestName = "Interfaces.Missing.Empty")]
        [TestCase(typeof(object), typeof(IList<>), TestName = "Interfaces.None.Empty")]
        public void InvalidAndAbsentLookupsReturnNoResult(Type owner, Type definition)
        {
            Assert.IsTrue(
                ReflectionHelpers.GetImplementedGenericInterfaces(owner, definition).IsEmpty
            );
            Assert.IsFalse(
                ReflectionHelpers.TryGetImplementedGenericInterface(
                    owner,
                    definition,
                    out Type match
                )
            );
            Assert.IsTrue(match == null);
            Assert.IsFalse(
                ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                    owner,
                    definition,
                    0,
                    out Type argument
                )
            );
            Assert.IsTrue(argument == null);
        }

        [TestCase(int.MinValue)]
        [TestCase(-1)]
        [TestCase(2)]
        [TestCase(int.MaxValue)]
        public void ArgumentOutsideArityReturnsNoResult(int argumentIndex)
        {
            Assert.IsFalse(
                ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                    typeof(Listener<int>),
                    typeof(IHandler<,>),
                    argumentIndex,
                    out Type result
                )
            );
            Assert.IsTrue(result == null);
        }

        [Test]
        public void ArgumentViewsMatchOpenSignaturesAndEmptyInputs()
        {
            Assert.IsTrue(ReflectionHelpers.GetGenericArguments(null).IsEmpty);
            Assert.IsTrue(ReflectionHelpers.GetGenericArguments(typeof(int)).IsEmpty);
            Type open = typeof(IHandler<,>);
            CollectionAssert.AreEqual(
                open.GetGenericArguments(),
                ReflectionHelpers.GetGenericArguments(open).ToArray()
            );
        }

        [Test]
        public void CustomTypeProjectionDoesNotKeepStaleOrFailedMetadata()
        {
            ProjectedType projection = new();
            Type definition = typeof(ITag<>);
            Assert.IsFalse(
                ReflectionHelpers.TryGetImplementedGenericInterface(projection, definition, out _)
            );
            Assert.IsTrue(ReflectionHelpers.GetGenericArguments(projection).IsEmpty);
            projection.projectedInterface = typeof(ITag<>);
            Assert.IsFalse(
                ReflectionHelpers.TryGetImplementedGenericInterface(projection, definition, out _)
            );
            projection.projectedInterface = typeof(ITag<long>);
            Assert.AreEqual(typeof(long), ReflectionHelpers.GetGenericArguments(projection)[0]);
            Assert.IsTrue(
                ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                    projection,
                    definition,
                    0,
                    out Type first
                )
            );
            Assert.AreEqual(typeof(long), first);
            projection.projectedInterface = typeof(ITag<float>);
            Assert.AreEqual(typeof(float), ReflectionHelpers.GetGenericArguments(projection)[0]);
            Assert.IsTrue(
                ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                    projection,
                    definition,
                    0,
                    out Type second
                )
            );
            Assert.AreEqual(typeof(float), second);
            Assert.IsTrue(
                ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                    typeof(Listener<int>),
                    definition,
                    0,
                    out Type actual
                )
            );
            Assert.AreEqual(typeof(int), actual);
        }

        [Test]
        public void StaticAndInstanceProvidersInferInheritedEnumerableArguments()
        {
            WValueDropDownAttribute numbers = new(typeof(Providers), nameof(Providers.Numbers));
            Assert.AreEqual(typeof(int), numbers.ValueType);
            CollectionAssert.AreEqual(new[] { 3, 5 }, numbers.Options);
            WValueDropDownAttribute pairs = new(typeof(Providers), nameof(Providers.Pairs));
            Assert.AreEqual(typeof(KeyValuePair<int, string>), pairs.ValueType);
            object[] options = pairs.GetOptions(new Providers());
            Assert.AreEqual(1, options.Length);
            Assert.AreEqual(new KeyValuePair<int, string>(7, "seven"), options[0]);
        }

        [Test]
        public void ProviderKeepsOpenSignaturesAndNonGenericFallback()
        {
            Assert.IsTrue(
                DropDownValueProvider.TryGetElementType(typeof(ArrayList), out Type item)
            );
            Assert.AreEqual(typeof(object), item);
            Type open = typeof(Dictionary<,>);
            Assert.IsTrue(DropDownValueProvider.TryGetElementType(open, out Type pair));
            Assert.AreEqual(typeof(KeyValuePair<,>), pair.GetGenericTypeDefinition());
            CollectionAssert.AreEqual(open.GetGenericArguments(), pair.GetGenericArguments());
            Assert.IsFalse(
                ReflectionHelpers.TryGetImplementedGenericInterface(
                    open,
                    typeof(IEnumerable<>),
                    out _
                )
            );
        }

        [Test]
        public void WarmHitsMissesAndTraversalDoNotAllocate()
        {
            const int calls = 64;
            const int capacity = 4096;
            const int warmup = 16;
            Type owner = typeof(Listener<int>);
            Type definition = typeof(IHandler<,>);
            byte[] retained = null;
            long control = ProfilerAllocationCounter.Measure(
                () => retained = new byte[64],
                calls,
                capacity
            );
            GC.KeepAlive(retained);
            if (control < calls)
            {
                Assert.Ignore($"The recorder saw only {control} of {calls} retained allocations.");
            }

            int total = 0;
            long events = ProfilerAllocationCounter.Measure(
                () =>
                {
                    foreach (
                        Type match in ReflectionHelpers.GetImplementedGenericInterfaces(
                            owner,
                            definition
                        )
                    )
                    {
                        total += ReflectionHelpers.GetGenericArguments(match).Length;
                    }

                    if (
                        ReflectionHelpers.TryGetImplementedGenericInterface(
                            owner,
                            definition,
                            out _
                        )
                        && ReflectionHelpers.TryGetImplementedGenericInterfaceArgument(
                            owner,
                            definition,
                            1,
                            out _
                        )
                        && !ReflectionHelpers.TryGetImplementedGenericInterface(
                            owner,
                            typeof(IList<>),
                            out _
                        )
                    )
                    {
                        ++total;
                    }
                },
                calls,
                capacity,
                warmup: warmup
            );
            Assert.AreEqual(
                5 * (warmup + calls * ProfilerAllocationCounter.MinimumSampleCount),
                total
            );
            Assert.That(events, Is.Zero);
        }

        [UnityEngine.Scripting.Preserve]
        private interface IHandler<TInput, TOutput> { }

        [UnityEngine.Scripting.Preserve]
        private interface ITag<T> { }

        [UnityEngine.Scripting.Preserve]
        private interface ITextHandler : IHandler<string, int> { }

        [UnityEngine.Scripting.Preserve]
        private class BaseListener : ITextHandler { }

        [UnityEngine.Scripting.Preserve]
        private sealed class Listener<T> : BaseListener, IHandler<int, float>, ITag<T> { }

        private sealed class ProjectedType : TypeDelegator
        {
            public override bool ContainsGenericParameters => false;
            public override bool IsGenericType => true;

            internal Type projectedInterface;

            internal ProjectedType()
                : base(typeof(Listener<int>)) { }

            public override Type[] GetGenericArguments()
            {
                if (projectedInterface == null)
                {
                    throw new NotSupportedException();
                }
                return projectedInterface.GetGenericArguments();
            }

            public override Type[] GetInterfaces()
            {
                if (projectedInterface == null)
                {
                    throw new NotSupportedException();
                }
                return new[] { projectedInterface };
            }
        }

        private sealed class NumberList : List<int> { }

        private sealed class Providers
        {
            [UnityEngine.Scripting.Preserve]
            public static NumberList Numbers()
            {
                return new NumberList { 3, 5 };
            }

            [UnityEngine.Scripting.Preserve]
            public Dictionary<int, string> Pairs()
            {
                return new Dictionary<int, string> { [7] = "seven" };
            }
        }
    }
}
