// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;

    /// <summary>A scalar spring that follows a target moving linearly between samples.</summary>
    /// <remarks>
    /// The default spring starts at zero. Missing settings, invalid times and nonfinite inputs leave
    /// the spring unchanged. If a step overflows, the spring resets to the target.
    /// </remarks>
    public struct SecondOrderFloat : IEquatable<SecondOrderFloat>
    {
        /// <summary>Gets the current spring position.</summary>
        public readonly float Position => _axis.Position;

        /// <summary>Gets the current velocity in units per second.</summary>
        public readonly float Velocity => _axis.Velocity;

        private SecondOrderAxis _axis;

        /// <summary>Sets the position and previous target to rest and clears velocity.</summary>
        public void Reset(float rest)
        {
            if (float.IsFinite(rest))
            {
                _axis.Reset(rest);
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

        /// <summary>Clamps position to the inclusive interval and removes only outward velocity.</summary>
        public void Confine(float lowest, float highest)
        {
            if (float.IsFinite(lowest) && float.IsFinite(highest) && lowest <= highest)
            {
                _axis.Confine(lowest, highest);
            }
        }

        /// <summary>Follows a straight target segment for deltaTime seconds.</summary>
        /// <remarks>
        /// A jump spans the frame, so its result depends on frame length.
        /// Use <see cref="Reset"/> to snap or <see cref="Kick"/> for an impulse.
        /// </remarks>
        public float Step(SecondOrderSettings settings, float deltaTime, float target)
        {
            return Advance(settings, deltaTime, target, null);
        }

        /// <summary>Follows a segment ending at target at the given velocity in units per second.</summary>
        /// <remarks>Pass zero for a stationary target.</remarks>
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
        public readonly bool Equals(SecondOrderFloat other)
        {
            return _axis.Equals(other._axis);
        }

        /// <inheritdoc />
        public override readonly bool Equals(object obj)
        {
            return obj is SecondOrderFloat other && Equals(other);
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
            if (!_axis.TryAdvance(in solver, target, targetVelocity))
            {
                Reset(target);
            }
            return Position;
        }
    }
}
