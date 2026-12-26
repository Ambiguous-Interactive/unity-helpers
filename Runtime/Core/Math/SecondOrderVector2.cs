// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>A two-dimensional spring that follows a target moving linearly between samples.</summary>
    /// <remarks>
    /// The default spring starts at zero. Missing settings, invalid times and nonfinite inputs leave
    /// the spring unchanged. If any component overflows, the whole spring resets to the target.
    /// </remarks>
    public struct SecondOrderVector2 : IEquatable<SecondOrderVector2>
    {
        /// <summary>Gets the current spring position.</summary>
        public readonly Vector2 Position => new(_x.Position, _y.Position);

        /// <summary>Gets the current velocity in units per second.</summary>
        public readonly Vector2 Velocity => new(_x.Velocity, _y.Velocity);

        private SecondOrderAxis _x;
        private SecondOrderAxis _y;

        /// <summary>Sets the position and previous target to rest and clears velocity.</summary>
        public void Reset(Vector2 rest)
        {
            if (!rest.IsFinite())
            {
                return;
            }
            _x.Reset(rest.x);
            _y.Reset(rest.y);
        }

        /// <summary>Adds velocity without changing the position or target.</summary>
        /// <remarks>An overflowing kick is ignored.</remarks>
        public void Kick(Vector2 velocity)
        {
            if (!_x.CanKick(velocity.x) || !_y.CanKick(velocity.y))
            {
                return;
            }
            _x.Kick(velocity.x);
            _y.Kick(velocity.y);
        }

        /// <summary>Clamps each axis to its inclusive limits and removes only outward velocity on that axis.</summary>
        public void Confine(Vector2 lowest, Vector2 highest)
        {
            if (
                !lowest.IsFinite()
                || !highest.IsFinite()
                || highest.x < lowest.x
                || highest.y < lowest.y
            )
            {
                return;
            }
            _x.Confine(lowest.x, highest.x);
            _y.Confine(lowest.y, highest.y);
        }

        /// <summary>Follows a straight target segment for deltaTime seconds.</summary>
        /// <remarks>
        /// A jump spans the frame, so its result depends on frame length.
        /// Use <see cref="Reset"/> to snap or <see cref="Kick"/> for an impulse.
        /// </remarks>
        public Vector2 Step(SecondOrderSettings settings, float deltaTime, Vector2 target)
        {
            return Advance(settings, deltaTime, target, null);
        }

        /// <summary>Follows a segment ending at target at the given velocity in units per second.</summary>
        /// <remarks>Pass zero for a stationary target.</remarks>
        public Vector2 Step(
            SecondOrderSettings settings,
            float deltaTime,
            Vector2 target,
            Vector2 targetVelocity
        )
        {
            return Advance(settings, deltaTime, target, targetVelocity);
        }

        /// <summary>Compares the complete spring state, including the previous target.</summary>
        public readonly bool Equals(SecondOrderVector2 other)
        {
            return _x.Equals(other._x) && _y.Equals(other._y);
        }

        /// <inheritdoc />
        public override readonly bool Equals(object obj)
        {
            return obj is SecondOrderVector2 other && Equals(other);
        }

        /// <inheritdoc />
        public override readonly int GetHashCode()
        {
            return Objects.HashCode(_x, _y);
        }

        private Vector2 Advance(
            SecondOrderSettings settings,
            float deltaTime,
            Vector2 target,
            Vector2? targetVelocity
        )
        {
            if (
                !SecondOrderSolver.CanStep(settings, deltaTime)
                || !target.IsFinite()
                || !targetVelocity.GetValueOrDefault().IsFinite()
            )
            {
                return Position;
            }
            SecondOrderSolver solver = new(settings, deltaTime);
            if (
                !_x.TryAdvance(in solver, target.x, targetVelocity?.x)
                || !_y.TryAdvance(in solver, target.y, targetVelocity?.y)
            )
            {
                Reset(target);
            }
            return Position;
        }
    }
}
