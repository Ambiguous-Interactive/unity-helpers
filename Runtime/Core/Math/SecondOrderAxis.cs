// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using Math = System.Math;

    /// <summary>Motion and target history for one component, retained in double precision across frames.</summary>
    internal struct SecondOrderAxis : IEquatable<SecondOrderAxis>
    {
        private const double Turn = 360d;
        private const double HalfTurn = Turn / 2d;

        internal readonly float Position => (float)_position;
        internal readonly float Velocity => (float)_velocity;
        internal readonly float Angle => Position == Turn ? 0f : Position;

        private double _position;
        private double _velocity;
        private double _previousTarget;

        private static double DeltaAngle(double delta)
        {
            // Match Mathf.DeltaAngle's positive half-turn tie without losing small negative angles.
            delta %= Turn;
            if (delta <= -HalfTurn)
            {
                return delta + Turn;
            }
            return HalfTurn < delta ? delta - Turn : delta;
        }

        private static double Difference(double end, double start, out double remainder)
        {
            // Recover the low part before a large movement cancels the separation.
            double difference = end - start;
            remainder =
                Math.Abs(end) < Math.Abs(start)
                    ? end - (difference + start)
                    : (end - difference) - start;
            return difference;
        }

        /// <summary>Compares the complete spring state, including the previous target.</summary>
        public readonly bool Equals(SecondOrderAxis other)
        {
            return _position.Equals(other._position)
                && _velocity.Equals(other._velocity)
                && _previousTarget.Equals(other._previousTarget);
        }

        /// <inheritdoc />
        public override readonly bool Equals(object obj)
        {
            return obj is SecondOrderAxis other && Equals(other);
        }

        /// <inheritdoc />
        public override readonly int GetHashCode()
        {
            return Objects.HashCode(_position, _velocity, _previousTarget);
        }

        internal void Reset(double rest)
        {
            _position = rest;
            _previousTarget = rest;
            _velocity = 0d;
        }

        internal void ResetAngle(float rest)
        {
            Reset(((double)rest).PositiveMod(Turn));
        }

        internal readonly bool CanKick(float velocity)
        {
            return float.IsFinite((float)(_velocity + velocity));
        }

        internal void Kick(float velocity)
        {
            _velocity += velocity;
        }

        internal void Confine(double lowest, double highest)
        {
            _position = Math.Clamp(_position, lowest, highest);
            if ((_position == lowest && _velocity < 0d) || (_position == highest && 0d < _velocity))
            {
                _velocity = 0d;
            }
        }

        internal void ConfineAngle(double lowest, double highest)
        {
            double width = highest - lowest;
            if (Turn <= width)
            {
                return;
            }
            double middle = lowest + width * 0.5d;
            _position = middle + DeltaAngle(_position - middle % Turn);
            Confine(lowest, highest);
            _position = _position.PositiveMod(Turn);
        }

        internal bool TryAdvance(
            in SecondOrderSolver solver,
            float target,
            float? targetVelocity,
            bool angular = false
        )
        {
            double end = angular ? ((double)target).PositiveMod(Turn) : target;
            double movement;
            double movementRemainder = 0d;
            double offset;
            if (targetVelocity.HasValue)
            {
                // Known velocity defines a segment ending at the supplied target, including a stationary jump.
                movement = targetVelocity.GetValueOrDefault() * solver.Duration;
                double separation = Difference(end, _position, out double remainder);
                offset = separation - (angular ? movement % Turn : movement) + remainder;
            }
            else
            {
                movement = Difference(end, _previousTarget, out movementRemainder);
                offset = _previousTarget - _position;
                if (angular)
                {
                    movement = DeltaAngle(movement);
                }
            }
            if (angular)
            {
                offset = DeltaAngle(offset);
            }

            solver.Advance(ref _position, ref _velocity, end, offset, movement, movementRemainder);
            if (!float.IsFinite(Position) || !float.IsFinite(Velocity))
            {
                return false;
            }
            if (angular)
            {
                _position = _position.PositiveMod(Turn);
            }
            _previousTarget = end;
            return true;
        }
    }
}
