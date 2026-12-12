// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using System.Threading;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Random;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SquirrelRandomTests : RandomTestBase
    {
#if !SINGLE_THREADED
        [Test]
        public void InstanceIsPerThread()
        {
            SquirrelRandom mainInstance = SquirrelRandom.Instance;
            SquirrelRandom workerInstance = null;
            using ManualResetEventSlim completed = new ManualResetEventSlim();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                workerInstance = SquirrelRandom.Instance;
                completed.Set();
            });
            Assert.That(completed.Wait(TimeSpan.FromSeconds(30)), Is.True);
            Assert.That(workerInstance, Is.Not.SameAs(mainInstance));
        }
#endif

        protected override IRandom NewRandom()
        {
            return new SquirrelRandom(DeterministicSeedInt);
        }

        protected override double GetDeviationFor(string caller)
        {
            return 0.075;
        }
    }
}
