// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using Math = System.Math;

    /// <summary>Exact coefficients for one linear target segment, shared by every axis of a spring.</summary>
    internal readonly struct SecondOrderSolver
    {
        private const double ShortStep = 0.025d;
        private const int MaximumTerms = 36;

        internal readonly double Duration;

        private readonly bool _fromPosition;
        private readonly double _leadSeconds;
        private readonly double _attraction;
        private readonly double _retainedPosition;
        private readonly double _positionFromMovement;
        private readonly double _spread;
        private readonly double _velocityFromOffset;
        private readonly double _velocityFromMovement;
        private readonly double _retainedVelocity;

        internal SecondOrderSolver(SecondOrderSettings settings, float deltaTime)
        {
            Duration = deltaTime;
            double cyclesPerSecond = settings.Frequency;
            double frequency = 2d * Math.PI * cyclesPerSecond;
            double damping = settings.Damping;
            double response = settings.Response;
            double time = frequency * Duration;
            double decay = damping * time;

            // Integrate the target's displacement directly. Its estimated velocity can be enormous on short frames.
            _fromPosition = time < ShortStep;
            _leadSeconds = (response - 2d) * damping / frequency;
            double impulse;
            if (_fromPosition)
            {
                IntegrateShortStep(time, decay, out impulse, out _attraction, out double ramp);
                _retainedPosition = 1d - _attraction;
                _positionFromMovement = ramp + response * damping * _attraction / time;
                _retainedVelocity = _retainedPosition - 2d * decay * impulse;
            }
            else
            {
                if (1d < damping)
                {
                    // Evaluate the two decaying roots separately. The reciprocal avoids subtracting similar rates.
                    double root = damping + Math.Sqrt(damping * damping - 1d);
                    double slowRate = time / root;
                    double fastRate = time * root;
                    double slow = Math.Exp(-slowRate);
                    double fast = Math.Exp(-fastRate);
                    impulse = (slow - fast) / (fastRate - slowRate);
                    _retainedPosition = slow + slowRate * impulse;
                    _attraction = 1d - _retainedPosition;
                    _retainedVelocity = fast - slowRate * impulse;
                }
                else
                {
                    double envelope = Math.Exp(-decay);
                    double ratio = Math.Sqrt(1d - damping * damping);
                    double phase = time * ratio;
                    double sine;
                    double cosine;
                    if (damping < 0.01d)
                    {
                        // Keep the phase correction even when sqrt(1 - damping²) rounds to 1.
                        double correction = decay * damping / (1d + ratio);
                        (sine, cosine) = ReducedRotation(cyclesPerSecond * Duration, correction);
                    }
                    else
                    {
                        sine = Math.Sin(phase);
                        cosine = Math.Cos(phase);
                    }
                    double carry = envelope * cosine;
                    impulse = phase == 0d ? envelope : envelope * sine / phase;
                    _retainedPosition = carry + decay * impulse;
                    if (decay < 1e-4d && 0d < cosine)
                    {
                        // Near a whole turn, both 1 - exp(-decay) and 1 - cos(phase) can round to zero.
                        double loss = decay * (1d - 0.5d * decay * (1d - decay / 3d));
                        _attraction =
                            loss + envelope * sine * sine / (1d + cosine) - decay * impulse;
                    }
                    else
                    {
                        _attraction = 1d - _retainedPosition;
                    }
                    _retainedVelocity = carry - decay * impulse;
                }

                // Anchor at the endpoint so a settled spring can reach a small target from a very large position.
                _positionFromMovement = (response - 2d) * damping * _attraction / time - impulse;
            }

            _spread = Duration * impulse;
            _velocityFromOffset = frequency * time * impulse;
            _velocityFromMovement = frequency * (_attraction / time + response * damping * impulse);
        }

        internal static bool CanStep(SecondOrderSettings settings, float deltaTime)
        {
            return settings != null && 0f < deltaTime && float.IsFinite(deltaTime);
        }

        private static (double sine, double cosine) ReducedRotation(double turns, double correction)
        {
            // Two float inputs multiply exactly in double. Remove complete quadrants before introducing pi.
            double quarters = 4d * turns;
            double nearest = Math.Round(quarters);
            double phase = (quarters - nearest) * (0.5d * Math.PI) - correction;
            double sine = Math.Sin(phase);
            double cosine = Math.Cos(phase);
            return (int)(nearest % 4d) switch
            {
                0 => (sine, cosine),
                1 => (cosine, -sine),
                2 => (-sine, -cosine),
                _ => (-cosine, sine),
            };
        }

        private static void IntegrateShortStep(
            double time,
            double decay,
            out double impulse,
            out double attraction,
            out double ramp
        )
        {
            /*
                In natural time t, the impulse g solves g'' + 2 damping g' + g = 0 with g(0) = 0 and g'(0) = 1.
                Sum g(t)/t and its two integrals directly. Subtracting the closed forms loses the leading
                terms t²/2 and t²/6. Here 2 damping t is at most 5, so even the largest damping converges.
            */
            double squared = time * time;
            double previous = 0d;
            double term = 1d;
            double sum = 1d;
            double integral = 0.5d;
            double average = 1d / 6d;
            for (int degree = 2; degree <= MaximumTerms; ++degree)
            {
                double next = -(2d * decay * term + squared * previous / (degree - 1)) / degree;
                previous = term;
                term = next;
                sum += term;
                double integrated = term / (degree + 1);
                integral += integrated;
                average += integrated / (degree + 2);
                if (Math.Abs(term) + Math.Abs(previous) < 1e-18d)
                {
                    break;
                }
            }
            impulse = sum;
            attraction = integral * squared;
            ramp = average * squared;
        }

        internal void Advance(
            ref double position,
            ref double velocity,
            double target,
            double offset,
            double movement,
            double movementRemainder
        )
        {
            double frameVelocity = 0d;
            double frameMovement = velocity * Duration;
            double residual = movement - frameMovement;
            if (
                movement != 0d
                && Math.Abs(residual) <= Math.Min(Math.Abs(movement), Math.Abs(frameMovement))
            )
            {
                /*
                    When the relative travel exceeds neither displacement, the subtraction
                    is exact. Integrate in the frame moving at the initial spring speed to avoid
                    cancellation, retaining the low part of sampled motion. This frame shifts the
                    target by (response - 2) * damping * speed / angular frequency.
                */
                frameVelocity = velocity;
                velocity = 0d;
                movement = residual + movementRemainder;
                position =
                    Math.Abs(frameMovement) <= Math.Abs(offset)
                        ? position + frameMovement
                        : target - offset - movement;
                double shift = _leadSeconds * frameVelocity;
                target += shift;
                offset += shift;
            }

            double origin = target;
            double offsetWeight = -_retainedPosition;
            if (_fromPosition)
            {
                origin = position;
                offsetWeight = _attraction;
            }
            else if (_attraction < 0.5d)
            {
                /*
                    Near a full turn, start from the spring's position plus the target movement.
                    Adding the movement and subtracting the offset are equivalent. Use the smaller
                    correction so a distant endpoint cannot erase a small displacement.
                */
                origin =
                    Math.Abs(movement) <= Math.Abs(offset) ? position + movement : target - offset;
                offsetWeight = _attraction;
            }
            position =
                origin
                + (offsetWeight * offset + _spread * velocity + _positionFromMovement * movement);
            velocity =
                frameVelocity
                + (
                    _retainedVelocity * velocity
                    + _velocityFromOffset * offset
                    + _velocityFromMovement * movement
                );
        }
    }
}
