// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Attributes
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Scripting;
    using WallstopStudios.UnityHelpers.Utils;
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    using Sirenix.OdinInspector;
#endif

    /// <summary>
    /// Comparison strategy applied when resolving <see cref="WShowIfAttribute"/> visibility.
    /// </summary>
    public enum WShowIfComparison
    {
        /// <summary>
        /// Reserved value. Prefer selecting a specific comparison mode.
        /// </summary>
        [Obsolete("WShowIfComparison.Unknown is reserved. Choose an explicit comparison mode.")]
        Unknown = 0,

        /// <summary>
        /// Shows the property when the condition evaluates to true or matches the provided expected values.
        /// </summary>
        Equal = 1,

        /// <summary>
        /// Shows the property when the condition evaluates to false or does not match the provided expected values.
        /// </summary>
        NotEqual = 2,

        /// <summary>
        /// Shows the property when the condition is greater than the expected value (numbers and comparable types).
        /// </summary>
        GreaterThan = 3,

        /// <summary>
        /// Shows the property when the condition is greater than or equal to the expected value (numbers and comparable types).
        /// </summary>
        GreaterThanOrEqual = 4,

        /// <summary>
        /// Shows the property when the condition is less than the expected value (numbers and comparable types).
        /// </summary>
        LessThan = 5,

        /// <summary>
        /// Shows the property when the condition is less than or equal to the expected value (numbers and comparable types).
        /// </summary>
        LessThanOrEqual = 6,

        /// <summary>
        /// Shows the property when the condition resolves to null (supports <see cref="UnityEngine.Object"/> semantics).
        /// </summary>
        IsNull = 7,

        /// <summary>
        /// Shows the property when the condition resolves to a non-null value (supports <see cref="UnityEngine.Object"/> semantics).
        /// </summary>
        IsNotNull = 8,

        /// <summary>
        /// Shows the property when the condition resolves to a null or empty string, or an empty collection.
        /// </summary>
        IsNullOrEmpty = 9,

        /// <summary>
        /// Shows the property when the condition resolves to a non-empty string or collection.
        /// </summary>
        IsNotNullOrEmpty = 10,
    }

    /// <summary>
    /// Conditionally hides or shows a serialized field based on the value of another property or field on the same object.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="WShowIfAttribute"/> works with booleans, numbers, enums, strings, <see cref="UnityEngine.Object"/> references, and even custom comparable types.
    /// You can specify comparison strategies such as <see cref="WShowIfComparison.GreaterThan"/> or <see cref="WShowIfComparison.IsNullOrEmpty"/> and
    /// optionally pass explicit expected values for equality checks.
    /// </para>
    /// <para>
    /// Stack several attributes on one field to require all of them: the field shows only when every condition holds. For an
    /// "any of" rule, point one attribute at a property that combines the conditions.
    /// </para>
    /// </remarks>
    /// <example>
    /// Basic boolean toggle:
    /// <code>
    /// public bool advancedMode;
    ///
    /// [WShowIf(nameof(advancedMode))]
    /// public float advancedSetting;
    /// </code>
    /// Numerical comparisons:
    /// <code>
    /// public int upgradeLevel;
    ///
    /// [WShowIf(nameof(upgradeLevel), WShowIfComparison.GreaterThanOrEqual, 3)]
    /// public Ability ultimateAbility;
    /// </code>
    /// Reference checks and inverse usage:
    /// <code>
    /// public GameObject overridePrefab;
    ///
    /// [WShowIf(nameof(overridePrefab), WShowIfComparison.IsNull)]
    /// public GameObject fallbackPrefab;
    ///
    /// [WShowIf(nameof(overridePrefab), inverse: true)]
    /// public AbilityOverrides overrideSettings;
    /// </code>
    /// </example>
    [Preserve]
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    // Only the collection owner can resolve the condition on the collection field.
    [DontApplyToListElements]
#endif
    // Explicit targets prevent Unity-version drift and include serialized properties.
    [AttributeUsage(
        AttributeTargets.Field | AttributeTargets.Property,
        AllowMultiple = true,
        Inherited = true
    )]
    public sealed class WShowIfAttribute : PropertyAttribute
    {
        /// <summary>
        /// Gets the name of the field or property that determines visibility.
        /// </summary>
        public readonly string conditionField;

        /// <summary>
        /// Gets a value indicating whether the visibility rule should be inverted.
        /// </summary>
        public readonly bool inverse;

        /// <summary>
        /// Gets the comparison strategy that should be applied to the condition value.
        /// </summary>
        public readonly WShowIfComparison comparison;

        /// <summary>
        /// Gets the explicit values that must match the condition field in order for the target to display.
        /// </summary>
        public object[] expectedValues;

        /// <summary>
        /// Configures a conditional visibility rule for an inspector field.
        /// </summary>
        /// <param name="conditionField">Nonblank name of the member used for evaluation, preserved exactly.</param>
        /// <param name="expectedValues">Optional explicit values that should evaluate as visible.</param>
        public WShowIfAttribute(string conditionField, params object[] expectedValues)
            : this(conditionField, false, WShowIfComparison.Equal, expectedValues) { }

        /// <summary>
        /// Configures a conditional visibility rule with explicit inversion for an inspector field.
        /// </summary>
        /// <remarks>
        /// The <c>bool</c> is not the value to match: <c>[WShowIf(nameof(flag), true)]</c> shows the field while
        /// <c>flag</c> is <b>false</b>. Write <c>[WShowIf(nameof(flag))]</c> to show it while <c>flag</c> is true, and
        /// <c>[WShowIf(nameof(flag), inverse: true)]</c> to show it while <c>flag</c> is false.
        /// </remarks>
        /// <param name="conditionField">Nonblank name of the member used for evaluation, preserved exactly.</param>
        /// <param name="inverse">Set to <c>true</c> to flip the visibility result.</param>
        /// <param name="expectedValues">Optional explicit values that should evaluate as visible.</param>
        public WShowIfAttribute(string conditionField, bool inverse, params object[] expectedValues)
            : this(conditionField, inverse, WShowIfComparison.Equal, expectedValues) { }

        /// <summary>
        /// Configures a conditional visibility rule with a specific comparison mode.
        /// </summary>
        /// <param name="conditionField">Nonblank name of the member used for evaluation, preserved exactly.</param>
        /// <param name="comparison">Comparison strategy applied to the condition value.</param>
        /// <param name="expectedValues">Optional explicit values that should evaluate as visible.</param>
        public WShowIfAttribute(
            string conditionField,
            WShowIfComparison comparison,
            params object[] expectedValues
        )
            : this(conditionField, false, comparison, expectedValues) { }

        /// <summary>
        /// Configures a conditional visibility rule for an inspector field.
        /// </summary>
        /// <param name="conditionField">Nonblank name of the member used for evaluation, preserved exactly.</param>
        /// <param name="inverse">Set to <c>true</c> to flip the visibility result.</param>
        /// <param name="comparison">Comparison strategy applied to the condition value.</param>
        /// <param name="expectedValues">Optional explicit values that should evaluate as visible.</param>
        public WShowIfAttribute(
            string conditionField,
            bool inverse,
            WShowIfComparison comparison,
            params object[] expectedValues
        )
        {
            if (string.IsNullOrWhiteSpace(conditionField))
            {
                throw new ArgumentException(
                    "Condition member name cannot be null, empty, or whitespace.",
                    nameof(conditionField)
                );
            }

            this.conditionField = conditionField;
            this.inverse = inverse;
            this.comparison = comparison;
            if (expectedValues == null || expectedValues.Length == 0)
            {
                this.expectedValues = Array.Empty<object>();
            }
            else
            {
                using (Buffers<object>.List.Get(out List<object> buffer))
                {
                    buffer.AddRange(expectedValues);
                    this.expectedValues = buffer.ToArray();
                }
            }
        }
    }
}
