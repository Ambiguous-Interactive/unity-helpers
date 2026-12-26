// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;

    /// <summary>A spring in degrees that follows the shortest path between sampled target angles.</summary>
    /// <remarks>
    /// The default spring starts at zero. Half-turn ties move in the positive direction.
    /// Missing settings, invalid times and nonfinite inputs leave the spring unchanged.
    /// If a step overflows, the spring resets to the target.
    /// </remarks>
    public struct SecondOrderAngle : IEquatable<SecondOrderAngle>
    {
        /// <summary>Gets the angle in degrees in [0, 360).</summary>
        public readonly float Position => _axis.Angle;

        /// <summary>Gets the current velocity in degrees per second.</summary>
        public readonly float Velocity => _axis.Velocity;

        private SecondOrderAxis _axis;

        /// <summary>Sets the angle and previous target to rest in degrees and clears angular velocity.</summary>
        public void Reset(float rest)
        {
            if (float.IsFinite(rest))
            {
                _axis.ResetAngle(rest);
            }
        }

        /// <summary>Adds velocity without changing the position or target.</summary>
        /// <remarks>An overflowing kick is ignored.</remarks>
        public void Kick(float velocity)
        {
            if (_axis.CanKick(velocity))
            {
                _axis.Kick(velocity);
            }
        }

        /// <summary>Clamps to a degree interval and removes outward velocity.</summary>
        /// <remarks>Use [350, 370] for an arc crossing zero.</remarks>
        public void Confine(float lowest, float highest)
        {
            if (float.IsFinite(lowest) && float.IsFinite(highest) && lowest <= highest)
            {
                _axis.ConfineAngle(lowest, highest);
            }
        }

        /// <summary>Follows the shortest arc for deltaTime seconds.</summary>
        /// <remarks>
        /// A jump spans the frame, so its result depends on frame length.
        /// Use <see cref="Reset"/> to snap or <see cref="Kick"/> for an impulse.
        /// </remarks>
        public float Step(SecondOrderSettings settings, float deltaTime, float target)
        {
            return Advance(settings, deltaTime, target, null);
        }

        /// <summary>Follows an arc ending at target at the supplied degrees per second, including complete turns.</summary>
        public float Step(
            SecondOrderSettings settings,
            float deltaTime,
            float target,
            float targetVelocity
        )
        {
            return Advance(settings, deltaTime, target, targetVelocity);
        }

        /// <summary>Compares the complete spring state, including the previous target.</summary>
        public readonly bool Equals(SecondOrderAngle other)
        {
            return _axis.Equals(other._axis);
        }

        /// <inheritdoc />
        public override readonly bool Equals(object obj)
        {
            return obj is SecondOrderAngle other && Equals(other);
        }

        /// <inheritdoc />
        public override readonly int GetHashCode()
        {
            return _axis.GetHashCode();
        }

        private float Advance(
            SecondOrderSettings settings,
            float deltaTime,
            float target,
            float? targetVelocity
        )
        {
            if (
                !SecondOrderSolver.CanStep(settings, deltaTime)
                || !float.IsFinite(target)
                || !float.IsFinite(targetVelocity.GetValueOrDefault())
            )
            {
                return Position;
            }
            SecondOrderSolver solver = new(settings, deltaTime);
            if (!_axis.TryAdvance(in solver, target, targetVelocity, angular: true))
            {
                Reset(target);
            }
            return Position;
        }
    }
}
