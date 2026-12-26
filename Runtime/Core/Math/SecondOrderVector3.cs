// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>A three-dimensional spring that follows a target moving linearly between samples.</summary>
    /// <remarks>
    /// The default spring starts at zero. Missing settings, invalid times and nonfinite inputs leave
    /// the spring unchanged. If any component overflows, the whole spring resets to the target.
    /// </remarks>
    public struct SecondOrderVector3 : IEquatable<SecondOrderVector3>
    {
        /// <summary>Gets the current spring position.</summary>
        public readonly Vector3 Position => new(_x.Position, _y.Position, _z.Position);

        /// <summary>Gets the current velocity in units per second.</summary>
        public readonly Vector3 Velocity => new(_x.Velocity, _y.Velocity, _z.Velocity);

        private SecondOrderAxis _x;
        private SecondOrderAxis _y;
        private SecondOrderAxis _z;

        /// <summary>Sets the position and previous target to rest and clears velocity.</summary>
        public void Reset(Vector3 rest)
        {
            if (!rest.IsFinite())
            {
                return;
            }
            _x.Reset(rest.x);
            _y.Reset(rest.y);
            _z.Reset(rest.z);
        }

        /// <summary>Adds velocity without changing the position or target.</summary>
        /// <remarks>An overflowing kick is ignored.</remarks>
        public void Kick(Vector3 velocity)
        {
            if (!_x.CanKick(velocity.x) || !_y.CanKick(velocity.y) || !_z.CanKick(velocity.z))
            {
                return;
            }
            _x.Kick(velocity.x);
            _y.Kick(velocity.y);
            _z.Kick(velocity.z);
        }

        /// <summary>Clamps each axis to its inclusive limits and removes only outward velocity on that axis.</summary>
        public void Confine(Vector3 lowest, Vector3 highest)
        {
            if (
                !lowest.IsFinite()
                || !highest.IsFinite()
                || highest.x < lowest.x
                || highest.y < lowest.y
                || highest.z < lowest.z
            )
            {
                return;
            }
            _x.Confine(lowest.x, highest.x);
            _y.Confine(lowest.y, highest.y);
            _z.Confine(lowest.z, highest.z);
        }

        /// <summary>Follows a straight target segment for deltaTime seconds.</summary>
        /// <remarks>
        /// A jump spans the frame, so its result depends on frame length.
        /// Use <see cref="Reset"/> to snap or <see cref="Kick"/> for an impulse.
        /// </remarks>
        public Vector3 Step(SecondOrderSettings settings, float deltaTime, Vector3 target)
        {
            return Advance(settings, deltaTime, target, null);
        }

        /// <summary>Follows a segment ending at target at the given velocity in units per second.</summary>
        /// <remarks>Pass zero for a stationary target.</remarks>
        public Vector3 Step(
            SecondOrderSettings settings,
            float deltaTime,
            Vector3 target,
            Vector3 targetVelocity
        )
        {
            return Advance(settings, deltaTime, target, targetVelocity);
        }

        /// <summary>Compares the complete spring state, including the previous target.</summary>
        public readonly bool Equals(SecondOrderVector3 other)
        {
            return _x.Equals(other._x) && _y.Equals(other._y) && _z.Equals(other._z);
        }

        /// <inheritdoc />
        public override readonly bool Equals(object obj)
        {
            return obj is SecondOrderVector3 other && Equals(other);
        }

        /// <inheritdoc />
        public override readonly int GetHashCode()
        {
            return Objects.HashCode(_x, _y, _z);
        }

        private Vector3 Advance(
            SecondOrderSettings settings,
            float deltaTime,
            Vector3 target,
            Vector3? targetVelocity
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
                || !_z.TryAdvance(in solver, target.z, targetVelocity?.z)
            )
            {
                Reset(target);
            }
            return Position;
        }
    }
}
