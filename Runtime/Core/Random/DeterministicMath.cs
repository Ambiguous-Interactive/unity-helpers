// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;

    /// <summary>
    /// Transcendentals evaluated with only correctly rounded IEEE operations and bit manipulation,
    /// so seeded random sequences produce identical bits on every platform.
    /// </summary>
    internal static class DeterministicMath
    {
        private const double Ln2High = 6.93147180369123816490e-01d;
        private const double Ln2Low = 1.90821492927058770002e-10d;
        private const double Sqrt2 = 1.4142135623730951d;
        private const double SubnormalScale = 18446744073709551616d;

        /// <summary>
        /// Computes the natural logarithm of <paramref name="value"/> without <see cref="Math.Log(double)"/>,
        /// whose last-bit result varies between libm implementations.
        /// </summary>
        /// <param name="value">The value to take the logarithm of.</param>
        /// <returns>
        /// The natural logarithm, or the same non-finite outcome <see cref="Math.Log(double)"/> gives for
        /// zero, negative and non-finite inputs (a NaN result carries no input payload).
        /// </returns>
        /// <remarks>
        /// The mantissa is reduced into [sqrt(2)/2, sqrt(2)) and evaluated with the atanh series in
        /// s = (m - 1)/(m + 1); only addition, subtraction, multiplication and division touch the value,
        /// each correctly rounded under IEEE 754, so the result is bit-identical wherever the inputs are.
        /// Accuracy is within a few ulp of <see cref="Math.Log(double)"/>.
        /// </remarks>
        internal static double Log(double value)
        {
            if (double.IsNaN(value) || value < 0d)
            {
                return double.NaN;
            }

            if (value == 0d)
            {
                return double.NegativeInfinity;
            }

            if (double.IsPositiveInfinity(value))
            {
                return double.PositiveInfinity;
            }

            long bits = BitConverter.DoubleToInt64Bits(value);
            int exponent = (int)((bits >> 52) & 0x7FFL) - 1023;
            if (exponent == -1023)
            {
                value *= SubnormalScale;
                bits = BitConverter.DoubleToInt64Bits(value);
                exponent = (int)((bits >> 52) & 0x7FFL) - 1023 - 64;
            }

            ulong mantissaBits = (ulong)(bits & 0x000FFFFFFFFFFFFFL) | 0x3FF0000000000000UL;
            double mantissa = BitConverter.Int64BitsToDouble(unchecked((long)mantissaBits));
            if (Sqrt2 <= mantissa)
            {
                mantissa *= 0.5d;
                ++exponent;
            }

            double s = (mantissa - 1d) / (mantissa + 1d);
            double s2 = s * s;
            double poly = 1d / 23d;
            poly = poly * s2 + 1d / 21d;
            poly = poly * s2 + 1d / 19d;
            poly = poly * s2 + 1d / 17d;
            poly = poly * s2 + 1d / 15d;
            poly = poly * s2 + 1d / 13d;
            poly = poly * s2 + 1d / 11d;
            poly = poly * s2 + 1d / 9d;
            poly = poly * s2 + 1d / 7d;
            poly = poly * s2 + 1d / 5d;
            poly = poly * s2 + 1d / 3d;
            poly = poly * s2 + 1d;
            double logMantissa = 2d * s * poly;
            return exponent * Ln2High + (exponent * Ln2Low + logMantissa);
        }
    }
}
