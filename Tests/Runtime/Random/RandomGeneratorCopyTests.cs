// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine.Scripting;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class RandomGeneratorCopyTests
    {
        private static readonly Guid Seed = new("00010203-0405-0607-0809-0a0b0c0d0e0f");

        [Preserve]
        private static IEnumerable<TestCaseData> CopyCases()
        {
            List<TestCaseData> cases = new();

            void Register<T>(Func<T> create, Func<RandomState, T> restore)
                where T : AbstractRandom
            {
                void Add(string scenario, Action assertion)
                {
                    cases.Add(
                        new TestCaseData(assertion).SetName($"{typeof(T).Name}.Copy{scenario}")
                    );
                }

                Add("DefaultState", () => AssertIndependent(restore(default), restore));
                Add("CachedDraws", () =>
                {
                    T source = create();
                    Prime(source);
                    AssertIndependent(source, restore);
                });
                Add("Allocation", () => AssertAllocation(create));
            }

            Register(() => new BlastCircuitRandom(Seed), state => new BlastCircuitRandom(state));
            Register(() => new FlurryBurstRandom(Seed), state => new FlurryBurstRandom(state));
            Register(() => new IllusionFlow(Seed), state => new IllusionFlow(state));
            Register(() => new Philox4x32(Seed), state => new Philox4x32(state));
            Register(() => new PhotonSpinRandom(Seed), state => new PhotonSpinRandom(state));
            Register(() => new Sfc64Random(Seed), state => new Sfc64Random(state));
            Register(() => new StormDropRandom(Seed), state => new StormDropRandom(state));
            Register(() => new SystemRandom(42), state => new SystemRandom(state));
            Register(() => new Xoshiro256StarStar(Seed), state => new Xoshiro256StarStar(state));
            return cases;
        }

        private static void Prime(IRandom source)
        {
            source.NextByte();
            source.NextBool();
            source.NextGaussian();
        }

        private static void AssertIndependent(IRandom source, Func<RandomState, IRandom> restore)
        {
            RandomState before = source.InternalState;
            RandomState expected = restore(before).InternalState;
            IRandom copy = source.Copy();
            Assert.AreNotSame(source, copy);
            Assert.AreEqual(source.GetType(), copy.GetType());
            Assert.AreEqual(expected, source.InternalState);
            RandomState after = copy.InternalState;
            Assert.AreEqual(expected, after);
            Assert.AreNotSame(before.Payload, after.Payload);

            for (int index = 0; index < 8; ++index)
            {
                AssertMixedDraws(source, copy);
                AssertMixedDraws(copy, source);
            }

            Assert.AreEqual(expected, before);
            Assert.AreEqual(expected, after);
        }

        private static void AssertMixedDraws(IRandom first, IRandom second)
        {
            RandomState untouched = second.InternalState;
            bool bit = first.NextBool();
            byte octet = first.NextByte();
            double gaussian = first.NextGaussian();
            Guid guid = first.NextGuid();
            ulong raw = first.NextUlong();
            Assert.AreEqual(untouched, second.InternalState);
            Assert.AreEqual(bit, second.NextBool());
            Assert.AreEqual(octet, second.NextByte());
            Assert.AreEqual(gaussian, second.NextGaussian());
            Assert.AreEqual(guid, second.NextGuid());
            Assert.AreEqual(raw, second.NextUlong());
            Assert.AreEqual(first.InternalState, second.InternalState);
        }

        private static void AssertAllocation(Func<IRandom> create)
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            IRandom source = create();
            Prime(source);
            RandomState before = source.InternalState;
            IRandom[] retained = new IRandom[16];
            Action construct = () =>
            {
                for (int index = 0; index < retained.Length; ++index)
                {
                    retained[index] = create();
                }
            };
            Action copy = () =>
            {
                for (int index = 0; index < retained.Length; ++index)
                {
                    retained[index] = source.Copy();
                }
            };
            construct();
            copy();
            long constructed = ThreadAllocationCounter.MinimumAllocatedBytes(construct);
            long copied = ThreadAllocationCounter.MinimumAllocatedBytes(copy);
            Assert.Greater(constructed, 0L);
            Assert.Greater(copied, 0L);
            Assert.LessOrEqual(copied, constructed);
            Assert.AreNotSame(retained[0], retained[1]);
            Assert.AreEqual(before, retained[0].InternalState);
            Assert.AreEqual(before, source.InternalState);
        }

        [TestCaseSource(nameof(CopyCases))]
        public void CopyOwnsIndependentReplayState(Action assertion)
        {
            assertion();
        }

        [Test]
        public void Sfc64CopyPreservesTheLiveZeroStateAfterCounterWrap()
        {
            byte[] payload = new byte[2 * sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(sizeof(ulong)), ulong.MaxValue);
            Sfc64Random source = new(new RandomState(1, payload: payload));
            // The last counter value cancels the first state word and leaves all four words zero.
            Assert.AreEqual(0UL, source.NextUlong());
            IRandom copy = source.Copy();
            for (int index = 0; index < 32; ++index)
            {
                Assert.AreEqual(source.NextUlong(), copy.NextUlong(), $"Draw {index}");
            }
        }

        [Test]
        public void PhiloxCopyPreservesPendingDrawsAndTheLastWordBeforeWrap()
        {
            const ulong key = 17;
            const ulong stream = 23;
            Philox4x32 source = new(key, stream, ulong.MaxValue - 2);
            source.NextByte();
            source.NextBool();
            Philox4x32 copy = (Philox4x32)source.Copy();
            Assert.AreEqual(source.NextByte(), copy.NextByte());
            Assert.AreEqual(source.NextBool(), copy.NextBool());
            Assert.AreEqual(ulong.MaxValue, copy.NextWordIndex);
            Assert.AreEqual(Philox4x32.Draw(key, stream, ulong.MaxValue), copy.NextUint());
            Assert.AreEqual(0UL, copy.NextWordIndex);
            Assert.AreEqual(Philox4x32.Draw(key, stream, 0), copy.NextUint());
            Assert.AreEqual(ulong.MaxValue, source.NextWordIndex);
        }
    }
}
