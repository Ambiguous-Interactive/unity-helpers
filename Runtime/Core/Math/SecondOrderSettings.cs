// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    using System;
    using UnityEngine;
    using Math = System.Math;

    /// <summary>Shared tuning for second-order springs.</summary>
    /// <remarks>
    /// Each spring keeps its own motion state. Reading a value applies its limits without changing the serialized fields.
    /// Expand the settings in the Inspector to preview the response to a target step from zero to one.
    /// </remarks>
    [Serializable]
    public sealed class SecondOrderSettings
    {
        internal const string FrequencyFieldName = nameof(_frequency);
        internal const string DampingFieldName = nameof(_damping);
        internal const string ResponseFieldName = nameof(_response);

        private const float DefaultFrequency = 3f;
        private const float DefaultDamping = 1f;
        private const float DefaultResponse = 0f;

        /// <summary>Natural frequency in hertz.</summary>
        /// <remarks>Values are limited to [0.01, 1000]. NaN reads as 3.</remarks>
        public float Frequency
        {
            get =>
                float.IsNaN(_frequency) ? DefaultFrequency : Math.Clamp(_frequency, 0.01f, 1000f);
            set => _frequency = value;
        }

        /// <summary>Damping ratio.</summary>
        /// <remarks>
        /// Values are limited to [0, 100]. Zero sustains oscillations and 1 is critical. NaN reads as 1.
        /// </remarks>
        public float Damping
        {
            get => float.IsNaN(_damping) ? DefaultDamping : Math.Clamp(_damping, 0f, 100f);
            set => _damping = value;
        }

        /// <summary>Response to target velocity.</summary>
        /// <remarks>Values are limited to [-10, 10]. Negative values initially pull back. NaN reads as 0.</remarks>
        public float Response
        {
            get => float.IsNaN(_response) ? DefaultResponse : Math.Clamp(_response, -10f, 10f);
            set => _response = value;
        }

        [SerializeField]
        [Tooltip("Natural frequency in hertz, from 0.01 to 1000.")]
        private float _frequency;

        [SerializeField]
        [Tooltip("Zero rings forever, 1 is critical and higher values settle more slowly.")]
        private float _damping;

        [SerializeField]
        [Tooltip("Response to target velocity. Negative values initially pull back.")]
        private float _response;

        /// <summary>Creates a 3 Hz critically damped spring with no velocity response.</summary>
        public SecondOrderSettings()
            : this(DefaultFrequency) { }

        /// <summary>Sets the natural frequency in hertz, damping ratio and response to target velocity.</summary>
        public SecondOrderSettings(
            float frequency,
            float damping = DefaultDamping,
            float response = DefaultResponse
        )
        {
            _frequency = frequency;
            _damping = damping;
            _response = response;
        }
    }
}
