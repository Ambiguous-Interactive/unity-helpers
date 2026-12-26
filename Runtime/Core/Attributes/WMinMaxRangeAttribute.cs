// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Attributes
{
    using System;
    using UnityEngine;
    using UnityEngine.Scripting;

    /// <summary>
    /// Draws a <see cref="Vector2"/> or <see cref="Vector2Int"/> as a range: a slider with two ends and a number field for each.
    /// </summary>
    /// <remarks>
    /// <c>x</c> is the lower end and <c>y</c> the upper end. Only the inspector uses the bounds: values set by code or
    /// loaded from an asset stay as they are until someone edits them.
    /// A <see cref="Vector2Int"/> needs at least one 32-bit integer between the bounds, inclusive.
    /// Otherwise the inspector shows a warning and the normal field.
    /// </remarks>
    /// <example>
    /// <code>
    /// [WMinMaxRange(0f, 60f)]
    /// public Vector2 spawnDelaySeconds = new(2f, 5f);
    /// </code>
    /// </example>
    [Preserve]
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class WMinMaxRangeAttribute : PropertyAttribute
    {
        /// <summary>
        /// Gets the smallest value that the inspector allows.
        /// </summary>
        public float Min { get; }

        /// <summary>
        /// Gets the largest value that the inspector allows.
        /// </summary>
        public float Max { get; }

        /// <summary>
        /// Sets the bounds of the slider.
        /// </summary>
        /// <param name="min">The smallest value. If it is larger than <paramref name="max"/>, the two are swapped.</param>
        /// <param name="max">The largest value.</param>
        public WMinMaxRangeAttribute(float min, float max)
        {
            // This drawer renders the field itself. Let WShowIf and WReadOnly wrap it first.
            order = 1;
            bool reversed = max < min;
            Min = reversed ? max : min;
            Max = reversed ? min : max;
        }
    }
}
