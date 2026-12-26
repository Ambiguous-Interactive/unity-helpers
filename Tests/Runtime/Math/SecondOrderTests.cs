// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Math
{
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Math;
    using Math = System.Math;

    [TestFixture]
    public sealed class SecondOrderTests
    {
        private static void AssertClose(double expected, float actual)
        {
            Assert.AreEqual(expected, actual, Math.Abs(expected) * 3e-6d);
        }

        /*
            Reference values come from the matrix exponential of the linear ODE for
            (position, velocity, target, target displacement) in high precision.
            Compare each subdivision independently to avoid two wrong implementations agreeing.
        */
        [TestCase(
            0f,
            0.14863466,
            3.9270511,
            1.309017,
            17.926993,
            0.35318580,
            -2.163119,
            TestName = "LinearTarget.Undamped"
        )]
        [TestCase(
            0.3f,
            0.13933601,
            3.1230243,
            0.95397943,
            10.936341,
            0.21546059,
            -2.114658,
            TestName = "LinearTarget.Underdamped"
        )]
        [TestCase(
            1f,
            0.12029109,
            2.1151870,
            0.56196046,
            5.3948134,
            0.10628506,
            -0.9405756,
            TestName = "LinearTarget.Critical"
        )]
        [TestCase(
            3f,
            0.09745919,
            1.3387863,
            0.25437219,
            2.4113596,
            0.04750702,
            -0.1535226,
            TestName = "LinearTarget.Overdamped"
        )]
        public void LinearMotionAndStationaryTargetsAgreeAcrossFrameLengths(
            float damping,
            double rampPosition,
            double rampVelocity,
            double fixedPosition,
            double fixedVelocity,
            double kickPosition,
            double kickVelocity
        )
        {
            SecondOrderSettings settings = new(3f, damping, 0.5f);
            for (int count = 1; count <= 100; count *= 10)
            {
                SecondOrderFloat scalar = default;
                SecondOrderVector2 planar = default;
                SecondOrderVector3 spatial = default;
                planar.Kick(new Vector2(0f, 7f));
                spatial.Kick(new Vector3(0f, 0f, -7f));
                float duration = 0.1f / count;
                for (int index = 1; index <= count; ++index)
                {
                    float target = 0.3f * index / count;
                    scalar.Step(settings, duration, target);
                    planar.Step(settings, duration, new Vector2(-target, 0f));
                    spatial.Step(
                        settings,
                        duration,
                        new Vector3(target, 1f, 0f),
                        new Vector3(3f, 0f, 0f)
                    );
                }

                AssertClose(rampPosition, scalar.Position);
                AssertClose(rampVelocity, scalar.Velocity);
                AssertClose(-rampPosition, planar.Position.x);
                AssertClose(-rampVelocity, planar.Velocity.x);
                AssertClose(kickPosition, planar.Position.y);
                AssertClose(kickVelocity, planar.Velocity.y);
                AssertClose(rampPosition, spatial.Position.x);
                AssertClose(rampVelocity, spatial.Velocity.x);
                AssertClose(fixedPosition, spatial.Position.y);
                AssertClose(fixedVelocity, spatial.Velocity.y);
                AssertClose(-kickPosition, spatial.Position.z);
                AssertClose(-kickVelocity, spatial.Velocity.z);
            }
        }

        [TestCase(1, 0.46445334, 10.410081, TestName = "Jump.OneFrame")]
        [TestCase(10, 0.98854826, 10.686807, TestName = "Jump.TenFrames")]
        [TestCase(100, 1.03594566, 10.146131, TestName = "Jump.HundredFrames")]
        public void EstimatedJumpSpansTheFirstFrame(int count, double position, double velocity)
        {
            SecondOrderSettings settings = new(3f, 0.3f, 0.5f);
            SecondOrderFloat spring = default;
            for (int index = 0; index < count; ++index)
            {
                Assert.AreEqual(spring.Step(settings, 0.1f / count, 1f), spring.Position);
            }
            AssertClose(position, spring.Position);
            AssertClose(velocity, spring.Velocity);
        }

        [TestCase(
            3f,
            0.3f,
            0.5f,
            1e-20f,
            1f,
            1.413716705e-20,
            2.8274335,
            TestName = "ShortFrame.PositiveResponse"
        )]
        [TestCase(
            3f,
            1f,
            0f,
            1e-12f,
            1f,
            5.92176259e-23,
            1.77652878e-10,
            TestName = "ShortFrame.NoResponse"
        )]
        [TestCase(
            3f,
            100f,
            -10f,
            1e-18f,
            1f,
            -9.42477839e-15,
            -18849.556,
            TestName = "ShortFrame.NegativeResponse"
        )]
        [TestCase(
            0.01f,
            100f,
            0f,
            1e-6f,
            1f,
            6.57971527e-16,
            1.9739125e-9,
            TestName = "ShortFrame.SlowSpring"
        )]
        [TestCase(
            3f,
            0.3f,
            0f,
            1e-35f,
            1e35f,
            5.92176309e-34,
            177.65289,
            TestName = "ShortFrame.ExtremeTarget"
        )]
        [TestCase(
            1000f,
            100f,
            10f,
            10f,
            1f,
            1.0127324,
            0.1,
            TestName = "LongFrame.MaximumSettings"
        )]
        public void ExtremeInputsPreserveFiniteMotion(
            float frequency,
            float damping,
            float response,
            float duration,
            float target,
            double position,
            double velocity
        )
        {
            SecondOrderFloat spring = default;
            SecondOrderSettings settings = new(frequency, damping, response);
            AssertClose(position, spring.Step(settings, duration, target));
            AssertClose(velocity, spring.Velocity);
        }

        [Test]
        public void ExactAndNearWholeTurnsDoNotCreateSpuriousVelocity()
        {
            SecondOrderFloat spring = default;
            SecondOrderSettings settings = new(1000f, 0f, 10f);
            spring.Reset(1e35f);
            Assert.AreEqual(1e35f, spring.Step(settings, 10f, 1f, 0f));
            Assert.AreEqual(0f, spring.Velocity);
            spring.Reset(0f);
            AssertClose(4.45318119e-14, spring.Step(settings, 0.001f, 1f, 0f));
            spring.Reset(0f);
            spring.Step(settings, 0.001f, 1f);
            AssertClose(4.45318088e-11, spring.Velocity);
        }

        [TestCase(
            1e-15f,
            10f,
            6.28318508e-11,
            -1.97392095e-22,
            TestName = "LightDamping.WholeTurns"
        )]
        [TestCase(1e-9f, 1e4f, 0.0608986318, -1.85371164e-7, TestName = "LightDamping.LongFrame")]
        public void LightDampingPreservesThePhaseAfterManyTurns(
            float damping,
            float duration,
            double position,
            double velocity
        )
        {
            SecondOrderFloat spring = default;
            SecondOrderSettings settings = new(1000f, damping, 0.5f);
            AssertClose(position, spring.Step(settings, duration, 1f, 0f));
            AssertClose(velocity, spring.Velocity);
        }

        [TestCase(1e16f, 0f, 11d, 0d, TestName = "WholeTurn.DistantEndpoint")]
        [TestCase(1e20f, 0f, 11d, 0d, TestName = "WholeTurn.LargerEndpoint")]
        [TestCase(1e30f, 0f, 11d, 0d, TestName = "WholeTurn.ExtremeEndpoint")]
        [TestCase(
            1e20f,
            1e-19f,
            73.831852337,
            -1.9110889434e-17,
            TestName = "WholeTurn.LightDamping"
        )]
        [TestCase(
            1e16f,
            1e-16f,
            17.283185584,
            -1.3456024593e-15,
            TestName = "WholeTurn.SmallDecay"
        )]
        public void WholeTurnsPreserveSmallMotionFarFromTheTarget(
            float target,
            float damping,
            double position,
            double velocity
        )
        {
            SecondOrderSettings settings = new(1f, damping);
            SecondOrderFloat spring = default;
            spring.Reset(10f);
            AssertClose(position, spring.Step(settings, 1f, target, 1f));
            AssertClose(velocity, spring.Velocity);
        }

        [TestCase(1f, 0f, 0d, 0d, TestName = "WholeTurn.SmallEndpoint")]
        [TestCase(1f, 1e-19f, -8.71681424e-19, 62.831852337, TestName = "WholeTurn.SmallRemainder")]
        [TestCase(1e20f, 1e-19f, 62.831852337, 62.831852337, TestName = "WholeTurn.LargeRemainder")]
        public void OpposingPositionAndMovementPreserveTheRemainingOffset(
            float target,
            float damping,
            double position,
            double velocity
        )
        {
            SecondOrderSettings settings = new(1f, damping);
            SecondOrderFloat spring = default;
            spring.Reset(-1e20f);
            AssertClose(position, spring.Step(settings, 1f, target, 1e20f));
            AssertClose(velocity, spring.Velocity);
        }

        [Test]
        public void EachAxisPreservesMotionAndRestoresTargetHistoryAfterAWholeTurn()
        {
            SecondOrderSettings settings = new(1f, 0f);
            SecondOrderVector3 spring = default;
            spring.Reset(new Vector3(10f, -10f, 0f));
            Vector3 kick = new(2f, -2f, 3f);
            spring.Kick(kick);
            Vector3 target = new(1e20f, -1e20f, 1f);
            Vector3 expected = new(11f, -11f, 1f);
            Assert.AreEqual(expected, spring.Step(settings, 1f, target, new Vector3(1f, -1f, 1f)));
            Assert.AreEqual(kick, spring.Velocity);
            Assert.AreEqual(expected, spring.Step(settings, 1f, target));
            Assert.AreEqual(kick, spring.Velocity);
        }

        [TestCase(0.1f, 0.3f, 0.03125f, TestName = "MatchingVelocity.Underdamped")]
        [TestCase(1000f, 100f, 1f / 262144f, TestName = "MatchingVelocity.Overdamped")]
        public void MatchedLinearMotionReachesTheEndpointEvenOnShortFrames(
            float frequency,
            float damping,
            float duration
        )
        {
            SecondOrderSettings settings = new(frequency, damping, 2f);
            SecondOrderVector2 inferred = default;
            Vector2 start = new(-1e30f, 1e16f);
            Vector2 velocity = -start / duration;
            inferred.Reset(start);
            inferred.Kick(velocity);
            SecondOrderVector2 supplied = inferred;
            Assert.AreEqual(Vector2.zero, inferred.Step(settings, duration, Vector2.zero));
            Assert.AreEqual(
                Vector2.zero,
                supplied.Step(settings, duration, Vector2.zero, velocity)
            );
            Assert.AreEqual(velocity, inferred.Velocity);
            Assert.AreEqual(velocity, supplied.Velocity);
        }

        [TestCase(1f, 2f, 0.4655839487, 0.7921204236, TestName = "MatchingVelocity.CriticalOffset")]
        [TestCase(
            3.9269907e-21f,
            0f,
            0.5000000071,
            -0.1366197653,
            TestName = "MatchingVelocity.Lag"
        )]
        [TestCase(
            3.9269907e-21f,
            10f,
            2.999999972,
            2.363380199,
            TestName = "MatchingVelocity.Lead"
        )]
        public void LargeMotionPreservesTheDifferenceBetweenSampledAndSuppliedSpeed(
            float damping,
            float response,
            double expectedSupplied,
            double expectedSampled
        )
        {
            SecondOrderSettings settings = new(0.25f, damping, response);
            SecondOrderFloat supplied = default;
            supplied.Reset(-1e20f);
            supplied.Kick(1e20f);
            SecondOrderFloat sampled = supplied;
            // The sampled target travels one unit farther, even though both speeds round to the same float.
            AssertClose(expectedSupplied, supplied.Step(settings, 1f, 1f, 1e20f));
            AssertClose(expectedSampled, sampled.Step(settings, 1f, 1f));
            Assert.AreEqual(1e20f, supplied.Velocity);
            Assert.AreEqual(1e20f, sampled.Velocity);
        }

        [TestCase(1e12f, TestName = "MatchingVelocity.ShortFrame")]
        [TestCase(1e20f, TestName = "MatchingVelocity.RoundedShortFrame")]
        public void MatchedSpeedRetainsASmallDisplacementOnAShortFrame(float distance)
        {
            const float duration = 1f / 262144f;
            float speed = distance / duration;
            SecondOrderSettings settings = new(1000f, 100f, 2f);
            SecondOrderFloat supplied = default;
            supplied.Reset(-distance);
            supplied.Kick(speed);
            SecondOrderFloat sampled = supplied;
            AssertClose(0.0000950462715, supplied.Step(settings, duration, 1f, speed));
            AssertClose(0.7931349504, sampled.Step(settings, duration, 1f));
            Assert.AreEqual(speed, supplied.Velocity);
            Assert.AreEqual(speed, sampled.Velocity);
        }

        [Test]
        public void ASlowerSpringPreservesItsOwnTravelOnAShortFrame()
        {
            const float duration = 1f / (1 << 30);
            const float target = 64f * (1L << 60);
            SecondOrderSettings settings = new(0.01f, 0f);
            SecondOrderFloat spring = default;
            spring.Reset(10f);
            spring.Kick(12000f / duration);
            AssertClose(12010.042, spring.Step(settings, duration, target, target / duration));
            AssertClose(1.2885037154e13, spring.Velocity);
        }

        [Test]
        public void SettledSpringRetainsSmallTargetAfterLargeTravel()
        {
            SecondOrderFloat spring = default;
            spring.Reset(1e30f);
            AssertClose(1.1061033, spring.Step(new SecondOrderSettings(), 1e30f, 1f));
            AssertClose(-1d, spring.Velocity);
        }

        [TestCase(0.99999994f, TestName = "Critical.JustBelow")]
        [TestCase(1.00000012f, TestName = "Critical.JustAbove")]
        public void NeighboringDampingRatiosApproachTheCriticalCurve(float damping)
        {
            SecondOrderSettings critical = new(3f, 1f, -0.5f);
            SecondOrderSettings nearby = new(3f, damping, -0.5f);
            SecondOrderFloat reference = default;
            SecondOrderFloat spring = default;
            for (int index = 0; index < 120; ++index)
            {
                float target = index < 40 ? 1f : -0.5f;
                float duration = index % 2 == 0 ? 0.001f : 0.01f;
                float expected = reference.Step(critical, duration, target);
                Assert.AreEqual(expected, spring.Step(nearby, duration, target), 1e-6f);
                Assert.AreEqual(reference.Velocity, spring.Velocity, 1e-5f);
            }
        }

        [Test]
        public void KnownSpeedUsesTheSegmentEndingAtTheTargetAndUpdatesHistory()
        {
            SecondOrderSettings settings = new(3f, 1f, 0.5f);
            SecondOrderFloat supplied = default;
            AssertClose(0.5136634d, supplied.Step(settings, 0.1f, 1f, 3f));
            AssertClose(5.8915564d, supplied.Velocity);
            SecondOrderFloat inferred = supplied;
            float expected = supplied.Step(settings, 0.25f, 1.5f, 2f);
            Assert.AreEqual(expected, inferred.Step(settings, 0.25f, 1.5f));
            Assert.AreEqual(supplied.Velocity, inferred.Velocity);
        }

        [TestCase(359f, 1f, 2f, TestName = "Angles.IncreasingAcrossZero")]
        [TestCase(1f, 359f, -2f, TestName = "Angles.DecreasingAcrossZero")]
        [TestCase(0f, -180f, 180f, TestName = "Angles.PositiveTie")]
        [TestCase(-721f, 721f, 2f, TestName = "Angles.ManyTurns")]
        public void AnglesTrackTheShortestArc(float start, float target, float displacement)
        {
            SecondOrderAngle angle = default;
            SecondOrderSettings settings = new(3f, 0.3f, 0.5f);
            angle.Reset(start);
            float initial = angle.Position;
            float actual = angle.Step(settings, 0.1f, target);
            Assert.AreEqual((initial + displacement * 0.46445334f + 360f) % 360f, actual, 0.0001f);
            Assert.AreEqual(displacement * 10.410081f, angle.Velocity, 0.001f);
            Assert.AreEqual(actual, angle.Position);
        }

        [TestCase(360f * (1L << 56), 0f, 2f, 45f, TestName = "Angles.MatchedWholeTurns")]
        [TestCase((float)(1L << 60), 0f, -2f, 197f, TestName = "Angles.MatchedPartialTurn")]
        [TestCase(-(float)(1L << 60), 0.3f, 2f, 253f, TestName = "Angles.MatchedReverseTurn")]
        [TestCase((float)(1L << 60), 100f, 2f, 197f, TestName = "Angles.MatchedOverdampedTurn")]
        public void MatchingAngularMotionLandsOnTheWrappedEndpoint(
            float speed,
            float damping,
            float response,
            float target
        )
        {
            SecondOrderSettings settings = new(1f, damping, response);
            SecondOrderAngle angle = default;
            angle.Reset(45f);
            angle.Kick(speed);
            Assert.AreEqual(target, angle.Step(settings, 1f / 60f, target, speed));
            Assert.AreEqual(speed, angle.Velocity);
        }

        [Test]
        public void MatchedAngularSpeedStillCorrectsAnInitialOffset()
        {
            const float speed = 1L << 60;
            SecondOrderSettings settings = new(1f, 1f, 2f);
            SecondOrderAngle angle = default;
            angle.Reset(45f);
            angle.Kick(speed);
            // A free turn would end at 197 degrees. The target begins one degree ahead of the spring.
            Assert.AreEqual(197.005114942, angle.Step(settings, 1f / 60f, 198f, speed), 1e-5d);
            Assert.AreEqual(speed, angle.Velocity);
        }

        [Test]
        public void ExplicitAngularVelocityKeepsCompleteTurns()
        {
            SecondOrderAngle angle = default;
            SecondOrderFloat scalar = default;
            SecondOrderSettings settings = new(2f, 0.3f, 0.5f);
            angle.Reset(10f);
            float expected = scalar.Step(settings, 0.5f, 360f, 720f);
            Assert.AreEqual(
                (expected + 10f) % 360f,
                angle.Step(settings, 0.5f, 10f, 720f),
                0.0001f
            );
            Assert.AreEqual(scalar.Velocity, angle.Velocity, 0.0001f);
        }
    }
}
