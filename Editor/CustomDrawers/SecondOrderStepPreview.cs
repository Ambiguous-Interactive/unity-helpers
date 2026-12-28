// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.CustomDrawers
{
#if UNITY_EDITOR
    using System.Globalization;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Math;

    /// <summary>Samples a unit step at a cadence independent of the Inspector width.</summary>
    internal sealed class SecondOrderStepPreview
    {
        internal const int Intervals = 120;
        private const float Target = 1f;

        internal float Duration { get; private set; }
        internal float Minimum { get; private set; }
        internal float Maximum { get; private set; }
        internal bool Limited { get; private set; }
        internal GUIContent DurationLabel { get; } = new();
        internal GUIContent MinimumLabel { get; } = new();
        internal GUIContent MaximumLabel { get; } = new();

        private readonly SecondOrderSettings _settings = new();
        private readonly float[] _positions = new float[Intervals + 1];
        private readonly Vector3[] _points = new Vector3[Intervals + 1];
        private (float frequency, float damping, float response)? _inputs;

        private static float GetDuration(SecondOrderSettings settings)
        {
            // Allow at least two periods, stretching the window for the slow decay of an overdamped spring.
            float seconds = 2f * Mathf.Max(1f, settings.Damping) / settings.Frequency;
            float logarithm = Mathf.Log10(seconds);
            float exponent = Mathf.Floor(logarithm);
            float decade = Mathf.Pow(10f, exponent);
            if (seconds <= decade)
            {
                return decade;
            }
            if (seconds <= 2f * decade)
            {
                return 2f * decade;
            }
            return seconds <= 5f * decade ? 5f * decade : 10f * decade;
        }

        internal void Sample(float frequency, float damping, float response)
        {
            (float frequency, float damping, float response) inputs = (
                frequency,
                damping,
                response
            );
            if (_inputs.HasValue && _inputs.Value.Equals(inputs))
            {
                return;
            }

            _settings.Frequency = frequency;
            _settings.Damping = damping;
            _settings.Response = response;
            Limited =
                _settings.Frequency != frequency
                || _settings.Damping != damping
                || _settings.Response != response;
            Duration = GetDuration(_settings);
            float interval = Duration / Intervals;
            SecondOrderFloat spring = default;
            Minimum = 0f;
            Maximum = Target;
            for (int index = 1; index <= Intervals; ++index)
            {
                // The first sample moves the target. Supplying zero velocity would hide Response.
                float position = spring.Step(_settings, interval, Target);
                _positions[index] = position;
                Minimum = Mathf.Min(Minimum, position);
                Maximum = Mathf.Max(Maximum, position);
            }

            CultureInfo culture = CultureInfo.InvariantCulture;
            MinimumLabel.text = Minimum.ToString("0.##", culture);
            MaximumLabel.text = Maximum.ToString("0.##", culture);
            DurationLabel.text =
                Duration < 1f
                    ? (Duration * 1000f).ToString("0", culture) + " ms"
                    : Duration.ToString("0", culture) + " s";
            _inputs = inputs;
        }

        internal float GetY(Rect plot, float position)
        {
            float fraction = (position - Minimum) / (Maximum - Minimum);
            return Mathf.Lerp(plot.yMax, plot.yMin, fraction);
        }

        internal Vector3[] Project(Rect plot)
        {
            for (int index = 0; index <= Intervals; ++index)
            {
                float fraction = (float)index / Intervals;
                float x = Mathf.Lerp(plot.xMin, plot.xMax, fraction);
                float y = GetY(plot, _positions[index]);
                _points[index] = new Vector3(x, y);
            }
            return _points;
        }
    }
#endif
}
