// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// One inventory entry: what a backend restores for one type when the payload omits every field.
    /// </summary>
    internal sealed class OmittedValueRow
    {
        /// <summary>Unique, underscore-free test case name.</summary>
        internal string Name { get; }

        internal Type ValueType { get; }

        internal OmittedValueBackend Backend { get; }

        internal OmittedValueDisposition Disposition { get; }

        /// <summary>The empty payload as written for this backend.</summary>
        internal string EmptyPayload { get; }

        /// <summary>The field values <c>default(T)</c> (or Unity's own constructor for a class) holds.</summary>
        internal string ConstructionDefault { get; }

        /// <summary>What the backend restores today from <see cref="EmptyPayload"/>.</summary>
        internal string EmptyPayloadResult { get; }

        /// <summary>The row variant, such as <c>ScalarRoot</c>, or <c>null</c>.</summary>
        internal string Variant { get; }

        /// <summary>A default the wire contract declares on purpose, or <c>none</c>.</summary>
        internal string WireDefault { get; }

        internal string SupportLimits { get; }

        /// <summary>Why the row is not <see cref="OmittedValueDisposition.Matches"/>, or why it does.</summary>
        internal string Reason { get; }

        /// <summary>The correct outcome is a refusal, not a value.</summary>
        internal bool RefusesEmptyPayload { get; }

        /// <summary>The correct decoded value; unused when <see cref="RefusesEmptyPayload"/>.</summary>
        internal Func<object> Expected { get; }

        internal Func<object, object, bool> Equivalent { get; }

        internal IReadOnlyList<OmittedValueEntryPoint> EntryPoints { get; }

        /// <summary>The <see cref="OmittedValueVolume"/> member a member case reads, or <c>null</c>.</summary>
        internal Func<OmittedValueVolume, object> Member { get; }

        /// <summary>Decodes a volume whose payload lacks the field, as a reader that skipped it would.</summary>
        internal Func<OmittedValueVolume> SkippedFieldVolume { get; }

        internal OmittedValueRow(
            Type valueType,
            OmittedValueBackend backend,
            OmittedValueDisposition disposition,
            string emptyPayload,
            string constructionDefault,
            string emptyPayloadResult,
            string wireDefault,
            string supportLimits,
            string reason,
            bool refusesEmptyPayload,
            Func<object> expected,
            Func<object, object, bool> equivalent,
            IReadOnlyList<OmittedValueEntryPoint> entryPoints,
            string variant = null,
            Func<OmittedValueVolume, object> member = null,
            Func<OmittedValueVolume> skippedFieldVolume = null
        )
        {
            ValueType = valueType;
            Backend = backend;
            Disposition = disposition;
            EmptyPayload = emptyPayload;
            ConstructionDefault = constructionDefault;
            EmptyPayloadResult = emptyPayloadResult;
            WireDefault = wireDefault;
            SupportLimits = supportLimits;
            Reason = reason;
            RefusesEmptyPayload = refusesEmptyPayload;
            Expected = expected;
            Equivalent = equivalent;
            EntryPoints = entryPoints;
            Variant = variant;
            Member = member;
            SkippedFieldVolume = skippedFieldVolume;
            Name =
                "OmittedValue."
                + backend
                + "."
                + OmittedValueInventory.DisplayName(valueType)
                + (string.IsNullOrWhiteSpace(variant) ? string.Empty : "." + variant);
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
