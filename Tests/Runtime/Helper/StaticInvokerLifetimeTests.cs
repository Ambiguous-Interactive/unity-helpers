// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Reflection;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
#if !ENABLE_IL2CPP && (!UNITY_WEBGL || UNITY_EDITOR)
    using System.Reflection.Emit;
    using System.Runtime.CompilerServices;
#endif
#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
    using System.Threading;
    using System.Threading.Tasks;
#endif

    [TestFixture]
    [Category("Fast")]
    [Parallelizable(ParallelScope.None)]
    public sealed class StaticInvokerLifetimeTests
    {
#if !ENABLE_IL2CPP && (!UNITY_WEBGL || UNITY_EDITOR)
        private const int MethodsPerGroup = 16;
        private static int _lastValue;

        private static void Store(int value)
        {
            _lastValue = value;
        }

        private static DynamicMethod CreateMethod(int value, bool action)
        {
            DynamicMethod method = new(
                nameof(CreateMethod),
                action ? typeof(void) : typeof(int),
                Type.EmptyTypes,
                typeof(StaticInvokerLifetimeTests).Module,
                true
            );
            ILGenerator generator = method.GetILGenerator();
            generator.Emit(OpCodes.Ldc_I4, value);
            if (action)
            {
                Action<int> store = Store;
                generator.Emit(OpCodes.Call, store.Method);
            }
            generator.Emit(OpCodes.Ret);
            return method;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference[] CollectReferences(bool action, bool cached)
        {
            WeakReference[] references = new WeakReference[MethodsPerGroup];
            for (int index = 0; index < MethodsPerGroup; ++index)
            {
                DynamicMethod method = CreateMethod(index, action);
                references[index] = new WeakReference(method);
                if (action)
                {
                    Action write = cached
                        ? ReflectionHelpers.GetStaticActionInvoker(method)
                        : (Action)method.CreateDelegate(typeof(Action));
                    if (cached)
                    {
                        Assert.AreSame(write, ReflectionHelpers.GetStaticActionInvoker(method));
                    }
                    write();
                    Assert.AreEqual(index, _lastValue);
                }
                else
                {
                    Func<int> read = cached
                        ? ReflectionHelpers.GetStaticMethodInvoker<int>(method)
                        : (Func<int>)method.CreateDelegate(typeof(Func<int>));
                    Assert.AreEqual(index, read());
                }

                if (cached)
                {
                    Func<object[], object> preferred = ReflectionHelpers.GetStaticMethodInvoker(
                        method
                    );
                    Assert.AreSame(preferred, ReflectionHelpers.GetStaticMethodInvoker(method));

                    // A missing declaring type exercises the failed Dynamic IL entry and reflection fallback.
                    using ReflectionCapabilityScope capabilities = new(false, true);
                    Func<object[], object> boxed = ReflectionHelpers.GetStaticMethodInvoker(method);
                    object value = boxed(Array.Empty<object>());
                    if (action)
                    {
                        Assert.IsTrue(value == null);
                    }
                    else
                    {
                        Assert.AreEqual(index, value);
                    }
                }
            }
            return references;
        }

        private static void AssertCollected(WeakReference[] references, string group)
        {
            int live = 0;
            foreach (WeakReference reference in references)
            {
                if (reference.IsAlive)
                {
                    ++live;
                }
            }

            // Conservative collectors can still see a few addresses on a retired stack frame.
            Assert.That(live, Is.LessThanOrEqualTo(MethodsPerGroup / 4), group);
        }
#endif

        [Test]
        public void ConcreteMethodsReuseInvokersAndRejectWrongSignatures()
        {
            Func<int, int> absolute = System.Math.Abs;
            MethodInfo method = absolute.Method;
            MethodInfo alias = typeof(System.Math).GetMethod(
                nameof(System.Math.Abs),
                new[] { typeof(int) }
            );
            Func<int, int> typed = ReflectionHelpers.GetStaticMethodInvoker<int, int>(method);
            Assert.AreSame(typed, ReflectionHelpers.GetStaticMethodInvoker<int, int>(alias));
            Assert.AreEqual(9, typed(-9));
            Assert.Throws<ArgumentException>(() =>
                ReflectionHelpers.GetStaticMethodInvoker<int>(method)
            );
            Assert.Throws<ArgumentException>(() =>
                ReflectionHelpers.GetStaticActionInvoker<int>(alias)
            );
            Assert.AreEqual(9, ReflectionHelpers.InvokeStaticMethod(alias, -9));
            Assert.AreSame(typed, ReflectionHelpers.GetStaticMethodInvoker<int, int>(method));

            Action<Array, int, int> clear = Array.Clear;
            int[] data = { 1, 2, 3 };
            Action<Array, int, int> writer = ReflectionHelpers.GetStaticActionInvoker<
                Array,
                int,
                int
            >(clear.Method);
            writer(data, 1, 1);
            CollectionAssert.AreEqual(new[] { 1, 0, 3 }, data);
            Assert.AreSame(
                writer,
                ReflectionHelpers.GetStaticActionInvoker<Array, int, int>(clear.Method)
            );
        }

        [Test]
        public void ClearingDoesNotInvalidateReturnedInvokers()
        {
            using ReflectionCapabilityScope capabilities = new(false, false);
            Func<int, int> absolute = System.Math.Abs;
            MethodInfo method = absolute.Method;
            Func<object[], object> first = ReflectionHelpers.GetStaticMethodInvoker(method);
            Assert.AreSame(first, ReflectionHelpers.GetStaticMethodInvoker(method));
            ReflectionHelpers.ClearMethodCache();
            Func<object[], object> second = ReflectionHelpers.GetStaticMethodInvoker(method);
            Assert.AreNotSame(first, second);
            Assert.AreEqual(10, first(new object[] { -10 }));
            Assert.AreEqual(11, second(new object[] { -11 }));
            Assert.IsTrue(
                ReflectionHelpers.TryGetDelegateStrategy(
                    first,
                    out ReflectionHelpers.ReflectionDelegateStrategy strategy
                )
            );
            Assert.AreEqual(ReflectionHelpers.ReflectionDelegateStrategy.Reflection, strategy);
        }

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        [Test]
        public void ConcurrentFirstUsePublishesOneTrackedInvoker()
        {
            using ReflectionCapabilityScope capabilities = new(false, false);
            Func<int, int> absolute = System.Math.Abs;
            MethodInfo method = absolute.Method;
            ReflectionHelpers.ClearMethodCache();
            const int Workers = 4;
            Func<object[], object>[] invokers = new Func<object[], object>[Workers];
#if !ENABLE_IL2CPP
            DynamicMethod generated = CreateMethod(45, false);
            Func<object[], object>[] generatedInvokers = new Func<object[], object>[Workers];
#endif
            bool[] tracked = new bool[Workers];
            Task[] tasks = new Task[Workers];
            using Barrier ready = new(Workers);
            for (int index = 0; index < Workers; ++index)
            {
                int slot = index;
                tasks[slot] = Task.Run(() =>
                {
                    if (!ready.SignalAndWait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException();
                    }
                    Func<object[], object> invoker = ReflectionHelpers.GetStaticMethodInvoker(
                        method
                    );
                    invokers[slot] = invoker;
#if !ENABLE_IL2CPP
                    generatedInvokers[slot] = ReflectionHelpers.GetStaticMethodInvoker(generated);
#endif
                    tracked[slot] =
                        ReflectionHelpers.TryGetDelegateStrategy(
                            invoker,
                            out ReflectionHelpers.ReflectionDelegateStrategy strategy
                        )
                        && strategy == ReflectionHelpers.ReflectionDelegateStrategy.Reflection;
                });
            }

            Assert.IsTrue(Task.WaitAll(tasks, TimeSpan.FromSeconds(15)));
            for (int index = 0; index < Workers; ++index)
            {
                Assert.IsTrue(tracked[index]);
                Assert.AreSame(invokers[0], invokers[index]);
                Assert.AreEqual(index, invokers[index](new object[] { -index }));
#if !ENABLE_IL2CPP
                Assert.AreSame(generatedInvokers[0], generatedInvokers[index]);
                Assert.AreEqual(45, generatedInvokers[index](Array.Empty<object>()));
#endif
            }
        }
#endif

#if !ENABLE_IL2CPP && (!UNITY_WEBGL || UNITY_EDITOR)
        [Test]
        public void SameNameMethodsKeepDistinctInvokersAcrossStrategiesAndReset()
        {
            DynamicMethod first = CreateMethod(1, false);
            DynamicMethod second = CreateMethod(2, false);
            Func<int> read = ReflectionHelpers.GetStaticMethodInvoker<int>(first);
            Assert.AreSame(read, ReflectionHelpers.GetStaticMethodInvoker<int>(first));
            Assert.AreEqual(2, ReflectionHelpers.GetStaticMethodInvoker<int>(second)());
            Assert.Throws<ArgumentException>(() =>
                ReflectionHelpers.GetStaticMethodInvoker<int, int>(first)
            );

            Func<object[], object> fallback;
            using (new ReflectionCapabilityScope(false, false))
            {
                fallback = ReflectionHelpers.GetStaticMethodInvoker(first);
            }
            using (new ReflectionCapabilityScope(true, false))
            {
                Func<object[], object> compiled = ReflectionHelpers.GetStaticMethodInvoker(first);
                Assert.AreNotSame(fallback, compiled);
                Assert.AreSame(compiled, ReflectionHelpers.GetStaticMethodInvoker(first));
                Assert.AreEqual(1, compiled(Array.Empty<object>()));
            }
            using (new ReflectionCapabilityScope(false, true))
            {
                Assert.AreSame(fallback, ReflectionHelpers.GetStaticMethodInvoker(first));
                ReflectionHelpers.ClearMethodCache();
                Assert.AreNotSame(fallback, ReflectionHelpers.GetStaticMethodInvoker(first));
            }

            Assert.AreEqual(1, read());
            Assert.AreEqual(1, fallback(Array.Empty<object>()));
        }

        [Test]
        public void CacheDoesNotKeepUnreferencedDynamicMethodsAlive()
        {
            Func<int> retained = ReflectionHelpers.GetStaticMethodInvoker<int>(
                CreateMethod(42, false)
            );
            Func<object[], object> boxed = ReflectionHelpers.GetStaticMethodInvoker(
                CreateMethod(43, false)
            );
            DynamicMethod heldKey = CreateMethod(44, false);
            WeakReference heldValue = new(ReflectionHelpers.GetStaticMethodInvoker<int>(heldKey));
            WeakReference[] directFunctions = CollectReferences(false, false);
            WeakReference[] directActions = CollectReferences(true, false);
            WeakReference[] cachedFunctions = CollectReferences(false, true);
            WeakReference[] cachedActions = CollectReferences(true, true);

            for (int cycle = 0; cycle < 3; ++cycle)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.AreEqual(42, retained());
            Assert.AreEqual(43, boxed(Array.Empty<object>()));
            Assert.AreSame(
                heldValue.Target,
                ReflectionHelpers.GetStaticMethodInvoker<int>(heldKey)
            );
            AssertCollected(directFunctions, nameof(directFunctions));
            AssertCollected(directActions, nameof(directActions));
            AssertCollected(cachedFunctions, nameof(cachedFunctions));
            AssertCollected(cachedActions, nameof(cachedActions));
        }
#endif
    }
}
