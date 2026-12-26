// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Math
{
    using System;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Math;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    public sealed class SecondOrderStateTests
    {
        [TestCase(float.NaN, 3f, 1f, 0f, TestName = "Settings.NaN.UsesDefaults")]
        [TestCase(
            float.PositiveInfinity,
            1000f,
            100f,
            10f,
            TestName = "Settings.Infinity.UsesUpperLimits"
        )]
        [TestCase(
            float.NegativeInfinity,
            0.01f,
            0f,
            -10f,
            TestName = "Settings.NegativeInfinity.UsesLowerLimits"
        )]
        [TestCase(-200f, 0.01f, 0f, -10f, TestName = "Settings.BelowRange.Clamps")]
        [TestCase(2000f, 1000f, 100f, 10f, TestName = "Settings.AboveRange.Clamps")]
        [TestCase(0.5f, 0.5f, 0.5f, 0.5f, TestName = "Settings.Valid.Unchanged")]
        public void SharedSettingsLimitReadsAndRemainReusable(
            float value,
            float frequency,
            float damping,
            float response
        )
        {
            SecondOrderSettings settings = new()
            {
                Frequency = value,
                Damping = value,
                Response = value,
            };
            SecondOrderFloat actual = default;
            SecondOrderFloat expected = default;
            actual.Step(settings, 0.125f, 1f);
            expected.Step(new SecondOrderSettings(frequency, damping, response), 0.125f, 1f);
            Assert.AreEqual(expected, actual);
            Assert.AreEqual(frequency, settings.Frequency);
            Assert.AreEqual(damping, settings.Damping);
            Assert.AreEqual(response, settings.Response);
        }

        [TestCase(0f, TestName = "Time.Zero.NoChange")]
        [TestCase(-1f, TestName = "Time.Negative.NoChange")]
        [TestCase(float.NaN, TestName = "Time.NaN.NoChange")]
        [TestCase(float.PositiveInfinity, TestName = "Time.Infinity.NoChange")]
        [TestCase(float.NegativeInfinity, TestName = "Time.NegativeInfinity.NoChange")]
        public void InvalidTimePreservesPositionVelocityAndTargetHistory(float duration)
        {
            SecondOrderSettings settings = new();
            SecondOrderFloat spring = default;
            spring.Kick(2f);
            spring.Step(settings, 0.1f, 3f);
            SecondOrderFloat copy = spring;
            Assert.AreEqual(copy.Position, spring.Step(settings, duration, -9f));
            Assert.AreEqual(copy.Position, spring.Step(settings, duration, -9f, 5f));
            Assert.AreEqual(copy.Position, spring.Step(null, 0.1f, 4f));
            Assert.AreEqual(copy, spring);
            Assert.AreEqual(copy.Step(settings, 0.2f, 7f), spring.Step(settings, 0.2f, 7f));
        }

        [TestCase(float.NaN, TestName = "Inputs.NaN.NoPartialChanges")]
        [TestCase(float.PositiveInfinity, TestName = "Inputs.Infinity.NoPartialChanges")]
        [TestCase(float.NegativeInfinity, TestName = "Inputs.NegativeInfinity.NoPartialChanges")]
        public void InvalidComponentsCannotPartiallyMutateState(float invalid)
        {
            SecondOrderSettings settings = new();
            SecondOrderVector3 spatial = default;
            spatial.Step(settings, 0.1f, new Vector3(1f, -2f, 3f));
            SecondOrderVector3 copy = spatial;
            Vector3 bad = new(5f, 4f, invalid);
            spatial.Reset(bad);
            spatial.Kick(bad);
            spatial.Confine(Vector3.zero, bad);
            Assert.AreEqual(copy.Position, spatial.Step(settings, 0.1f, bad));
            Assert.AreEqual(copy.Position, spatial.Step(settings, 0.1f, Vector3.zero, bad));
            Assert.AreEqual(copy, spatial);

            SecondOrderVector2 planar = default;
            planar.Kick(Vector2.one);
            SecondOrderVector2 planarCopy = planar;
            planar.Reset(new Vector2(invalid, 3f));
            planar.Kick(new Vector2(1f, invalid));
            planar.Confine(new Vector2(invalid, 2f), Vector2.zero);
            planar.Step(settings, 0.1f, new Vector2(1f, invalid));
            planar.Step(settings, 0.1f, Vector2.one, new Vector2(invalid, 2f));
            Assert.AreEqual(planarCopy, planar);

            SecondOrderAngle angle = default;
            angle.Reset(-15f);
            SecondOrderAngle angleCopy = angle;
            angle.Reset(invalid);
            angle.Kick(invalid);
            angle.Confine(0f, invalid);
            angle.Step(settings, 0.1f, invalid);
            angle.Step(settings, 0.1f, 20f, invalid);
            Assert.AreEqual(angleCopy, angle);

            SecondOrderFloat scalar = default;
            scalar.Reset(4f);
            scalar.Kick(invalid);
            scalar.Reset(invalid);
            scalar.Confine(invalid, 2f);
            scalar.Step(settings, 0.1f, invalid);
            scalar.Step(settings, 0.1f, 5f, invalid);
            Assert.AreEqual(4f, scalar.Position);
            Assert.AreEqual(0f, scalar.Velocity);
        }

        [Test]
        public void OverflowResetsEveryAxisAndStartsTheNextSegmentAtTheTarget()
        {
            SecondOrderSettings settings = new(1000f, 1f, 10f);
            SecondOrderVector3 spatial = default;
            Vector3 target = new(3f, -7f, float.MaxValue);
            Assert.AreEqual(target, spatial.Step(settings, 0.0001f, target));
            Assert.AreEqual(Vector3.zero, spatial.Velocity);
            Assert.AreEqual(target, spatial.Step(settings, 0.02f, target));
            Assert.AreEqual(Vector3.zero, spatial.Velocity);

            SecondOrderVector2 planar = default;
            planar.Kick(new Vector2(2f, float.MaxValue));
            planar.Kick(new Vector2(3f, float.MaxValue));
            Assert.AreEqual(new Vector2(2f, float.MaxValue), planar.Velocity);
            Vector2 limit = new(float.MinValue, 3f);
            Assert.AreEqual(limit, planar.Step(settings, 0.0001f, limit, Vector2.zero));
            Assert.AreEqual(Vector2.zero, planar.Velocity);
        }

        [Test]
        public void ConfineStopsOnlyOutwardVelocityOnContact()
        {
            SecondOrderVector3 spring = default;
            spring.Reset(new Vector3(-2f, 1f, 4f));
            spring.Kick(new Vector3(3f, 1f, -2f));
            spring.Kick(Vector3.one);
            spring.Confine(-Vector3.one, Vector3.one);
            Assert.AreEqual(new Vector3(-1f, 1f, 1f), spring.Position);
            Assert.AreEqual(new Vector3(4f, 0f, -1f), spring.Velocity);
            spring.Confine(Vector3.zero, new Vector3(1f, 1f, -1f));
            Assert.AreEqual(new Vector3(-1f, 1f, 1f), spring.Position);
            spring.Confine(Vector3.zero, Vector3.zero);
            Assert.AreEqual(Vector3.zero, spring.Position);
            Assert.AreEqual(Vector3.zero, spring.Velocity);

            SecondOrderVector2 planar = default;
            planar.Kick(new Vector2(-3f, 4f));
            planar.Confine(Vector2.zero, Vector2.one);
            Assert.AreEqual(new Vector2(0f, 4f), planar.Velocity);
        }

        [Test]
        public void AngleLimitsCanCrossZeroWithoutChangingTheTarget()
        {
            SecondOrderAngle angle = default;
            angle.Reset(20f);
            angle.Kick(5f);
            angle.Confine(350f, 370f);
            Assert.AreEqual(10f, angle.Position);
            Assert.AreEqual(0f, angle.Velocity);
            angle.Confine(-10f, -10f);
            Assert.AreEqual(350f, angle.Position);
            SecondOrderSettings settings = new(3f, 0.3f, 0.5f);
            Assert.AreEqual(18.61938f, angle.Step(settings, 0.1f, 20f), 0.0001f);
            angle.Reset(-10f);
            angle.Kick(4f);
            angle.Confine(-10f, 10f);
            Assert.AreEqual(350f, angle.Position);
            Assert.AreEqual(4f, angle.Velocity);
        }

        [Test]
        public void CopiesAdvanceIndependentlyAndEqualityIncludesTargetHistory()
        {
            SecondOrderFloat moved = default;
            moved.Reset(9f);
            moved.Confine(0f, 0f);
            SecondOrderFloat fresh = default;
            Assert.AreEqual(fresh.Position, moved.Position);
            Assert.AreEqual(fresh.Velocity, moved.Velocity);
            Assert.IsFalse(fresh.Equals(moved));
            SecondOrderFloat copy = moved;
            Assert.AreEqual(moved.GetHashCode(), copy.GetHashCode());
            Assert.IsTrue(moved.Equals((object)copy));
            copy.Step(new SecondOrderSettings(), 0.1f, 9f);
            Assert.AreNotEqual(copy.Position, moved.Position);
            copy.Reset(9f);
            Assert.AreEqual(9f, copy.Step(new SecondOrderSettings(), 0.1f, 9f));
            Assert.AreEqual(0f, copy.Velocity);
        }

        [Test]
        public void WarmedStepOverloadsAllocateNothing()
        {
            SecondOrderSettings settings = new(3f, 0.3f, 0.5f);
            SecondOrderFloat scalar = default;
            SecondOrderVector2 planar = default;
            SecondOrderVector3 spatial = default;
            SecondOrderAngle angle = default;
            Action sample = () =>
            {
                for (int index = 0; index < AllocationProbe.Iterations; ++index)
                {
                    float duration = index % 2 == 0 ? 0.001f : 0.01f;
                    scalar.Step(settings, duration, 2f);
                    scalar.Step(settings, duration, 1f, 0f);
                    planar.Step(settings, duration, Vector2.left);
                    planar.Step(settings, duration, Vector2.right, Vector2.zero);
                    spatial.Step(settings, duration, Vector3.up);
                    spatial.Step(settings, duration, Vector3.forward, Vector3.back);
                    angle.Step(settings, duration, 355f);
                    angle.Step(settings, duration, 5f, 10f);
                }
            };
            sample();
            if (ThreadAllocationCounter.IsAvailable)
            {
                Assert.AreEqual(0L, ThreadAllocationCounter.MinimumAllocatedBytes(sample));
            }
            else
            {
                const int capacity = 4096;
                byte[] retained = null;
                long control = ProfilerAllocationCounter.Measure(
                    () => retained = new byte[4096],
                    1,
                    capacity,
                    1
                );
                GC.KeepAlive(retained);
                if (control == 0)
                {
                    Assert.Ignore("The GC.Alloc recorder missed the retained control array.");
                }
                Assert.AreEqual(0L, ProfilerAllocationCounter.Measure(sample, 1, capacity, 1));
            }
            Assert.AreNotEqual(0f, scalar.Position);
            Assert.AreNotEqual(0f, planar.Position.x);
            Assert.AreNotEqual(0f, spatial.Position.z);
            Assert.AreNotEqual(0f, angle.Position);
        }
    }
}
