// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation.Continuous
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.Collections;
    using System.Globalization;
    using System.Reflection;
    using System.Text;
    using System.Text.Json;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using UnityEditor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using Object = UnityEngine.Object;

    internal sealed class ValidationProjectRule : IValidationRule
    {
        private static readonly PropertyInfo GradientValueProperty =
            typeof(SerializedProperty).GetProperty(
                "gradientValue",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                returnType: typeof(Gradient),
                types: Type.EmptyTypes,
                modifiers: null
            );

        /// <inheritdoc />
        public string RuleId => _definition.id;

        /// <inheritdoc />
        public string DisplayName => _definition.name;

        private readonly ValidationWorkspaceSettings.RuleDefinition _definition;

        internal ValidationProjectRule(ValidationWorkspaceSettings.RuleDefinition definition)
        {
            if (!ValidateDefinition(definition, out string failure))
                throw new ArgumentException(failure, nameof(definition));
            _definition = ValidationWorkspaceSettings.Clone(definition);
            _definition.id ??= string.Empty;
            _definition.pathFilter ??= string.Empty;
            _definition.fixValue ??= string.Empty;
            foreach (ValidationWorkspaceSettings.RuleCondition condition in _definition.checks)
            {
                condition.value ??= string.Empty;
            }
        }

        internal static bool ValidateDefinition(
            ValidationWorkspaceSettings.RuleDefinition definition,
            out string failure
        )
        {
            string error = null;
            if (
                definition == null
                || string.IsNullOrWhiteSpace(definition.name)
                || string.IsNullOrWhiteSpace(definition.message)
            )
                error = "A rule needs a name and message.";
            else if (Array.IndexOf(ValidationWorkspaceSettings.Categories, definition.target) < 0)
                error = "Choose a supported target category.";
            else if (definition.checks == null || definition.checks.Count == 0)
                error = "Add at least one condition.";
            else
            {
                foreach (ValidationWorkspaceSettings.RuleCondition condition in definition.checks)
                {
                    if (
                        condition == null
                        || Array.IndexOf(ValidationWorkspaceSettings.Properties, condition.property)
                            < 0
                        || Array.IndexOf(
                            ValidationWorkspaceSettings.Conditions,
                            condition.comparison
                        ) < 0
                    )
                    {
                        error = "A condition has an unsupported property or comparison.";
                        break;
                    }
                    if (
                        string.Equals(condition.comparison, ">", System.StringComparison.Ordinal)
                        || string.Equals(condition.comparison, "<", System.StringComparison.Ordinal)
                    )
                    {
                        if (
                            !double.TryParse(
                                condition.value,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out double value
                            )
                            || double.IsNaN(value)
                            || double.IsInfinity(value)
                        )
                        {
                            error =
                                "Numeric comparisons need a finite number (use a decimal point).";
                            break;
                        }
                    }
                }
                if (
                    error == null
                    && Array.IndexOf(ValidationWorkspaceSettings.Fixes, definition.fix) < 0
                )
                    error = "Choose a supported fix.";
            }
            failure = error;
            return error == null;
        }

        internal static Type PrimaryComponentType(
            ValidationWorkspaceSettings.RuleDefinition definition
        )
        {
            foreach (ValidationWorkspaceSettings.RuleCondition condition in definition.checks)
            {
                if (condition.property.StartsWith("AudioSource.", StringComparison.Ordinal))
                    return typeof(AudioSource);
                if (condition.property.StartsWith("Rigidbody.", StringComparison.Ordinal))
                    return typeof(Rigidbody);
                if (condition.property.StartsWith("Renderer.", StringComparison.Ordinal))
                    return typeof(Renderer);
                if (condition.property.StartsWith("Collider.", StringComparison.Ordinal))
                    return typeof(Collider);
            }
            return null;
        }

        /// <summary>
        /// Replaces known serialized reference paths with stable identities while retaining all other values.
        /// </summary>
        internal static string NormalizeReferences(
            string json,
            IReadOnlyDictionary<string, string> references,
            bool hasEditorRoot = false
        )
        {
            if (string.IsNullOrEmpty(json) || references == null || references.Count == 0)
                return json;
            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                using PooledResource<PooledArrayBufferWriter> lease = PooledArrayBufferWriter.Rent(
                    out PooledArrayBufferWriter buffer
                );
                using Utf8JsonWriter writer = new Utf8JsonWriter(buffer);
                if (hasEditorRoot)
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        return json;
                    bool foundRoot = false;
                    JsonProperty root = default;
                    foreach (JsonProperty property in document.RootElement.EnumerateObject())
                    {
                        if (foundRoot || property.Value.ValueKind != JsonValueKind.Object)
                            return json;
                        root = property;
                        foundRoot = true;
                    }
                    if (!foundRoot)
                        return json;
                    writer.WriteStartObject();
                    writer.WritePropertyName(root.Name);
                    WriteNormalizedReferences(root.Value, string.Empty, references, writer);
                    writer.WriteEndObject();
                }
                else
                    WriteNormalizedReferences(
                        document.RootElement,
                        string.Empty,
                        references,
                        writer
                    );
                writer.Flush();
                return Encoding.UTF8.GetString(buffer.WrittenSpan);
            }
            catch (JsonException)
            {
                return json;
            }
        }

        /// <summary>Includes every reference path even when editor JSON stores it in a managed registry.</summary>
        internal static string FingerprintContent(
            string json,
            IReadOnlyDictionary<string, string> references
        )
        {
            string normalized = NormalizeReferences(json, references, hasEditorRoot: true);
            List<KeyValuePair<string, string>> ordered = new List<KeyValuePair<string, string>>();
            if (references != null)
                foreach (
                    KeyValuePair<
                        string,
                        string
                    > reference in references.AsValueDictionaryEnumerableRequired()
                )
                    ordered.Add(reference);
            ordered.Sort((left, right) => StringComparer.Ordinal.Compare(left.Key, right.Key));
            using PooledResource<PooledArrayBufferWriter> lease = PooledArrayBufferWriter.Rent(
                out PooledArrayBufferWriter buffer
            );
            using Utf8JsonWriter writer = new Utf8JsonWriter(buffer);
            writer.WriteStartArray();
            writer.WriteStringValue(normalized);
            writer.WriteStartObject();
            foreach (KeyValuePair<string, string> reference in ordered)
                writer.WriteString(reference.Key, reference.Value);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.Flush();
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        /// <summary>Captures scalar values and persistent or editor-local reference identities.</summary>
        internal static string Fingerprint(Object subject, string path)
        {
            if (subject == null)
            {
                return string.Empty;
            }

            try
            {
                if (subject is ISerializationCallbackReceiver receiver)
                {
                    try
                    {
                        receiver.OnBeforeSerialize();
                    }
                    catch
                    {
                        return string.Empty;
                    }
                }

                using PooledResource<PooledArrayBufferWriter> lease = PooledArrayBufferWriter.Rent(
                    out PooledArrayBufferWriter buffer
                );
                using (Utf8JsonWriter writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    writer.WriteString("$name", subject.name);
                    writer.WriteString("$type", subject.GetType().FullName);
                    using (SerializedObject serialized = new SerializedObject(subject))
                    {
                        serialized.Update();
                        SerializedProperty property = serialized.GetIterator();
                        HashSet<long> visited = new HashSet<long>();
                        bool enterChildren = true;
                        while (property.Next(enterChildren))
                        {
                            enterChildren = true;
                            if (property.propertyType == SerializedPropertyType.ManagedReference)
                            {
                                long referenceId = ValidationManagedReferences.GetId(property);
                                enterChildren = 0 <= referenceId && visited.Add(referenceId);
                            }
                            else if (
                                property.propertyType == SerializedPropertyType.ObjectReference
                            )
                            {
                                enterChildren = false;
                            }
                            writer.WriteStartArray(property.propertyPath);
                            writer.WriteNumberValue((int)property.propertyType);
                            WriteFingerprintValue(writer, property);
                            writer.WriteEndArray();
                        }
                    }
                    writer.WriteEndObject();
                    writer.Flush();
                }
                string content = Encoding.UTF8.GetString(buffer.WrittenSpan);
                return Hash128.Compute(content).ToString()
                    + ":"
                    + AssetDatabase.GetAssetDependencyHash(path);
            }
            catch
            {
                return string.Empty;
            }
        }

        internal static bool Matches(object actual, string comparison, string expected)
        {
            bool isNull = actual == null || actual is Object unityObject && unityObject == null;
            if (
                string.Equals(comparison, "is null", System.StringComparison.Ordinal)
                || string.Equals(comparison, "is missing", System.StringComparison.Ordinal)
            )
                return isNull;
            if (string.Equals(comparison, "contains", System.StringComparison.Ordinal))
                return !isNull
                    && Convert
                        .ToString(actual, CultureInfo.InvariantCulture)
                        .IndexOf(expected ?? string.Empty, StringComparison.Ordinal) != -1;
            if (isNull)
                return string.Equals(comparison, "==", System.StringComparison.Ordinal)
                        && string.Equals(expected, "null", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(comparison, "!=", System.StringComparison.Ordinal)
                        && !string.Equals(expected, "null", StringComparison.OrdinalIgnoreCase);
            string text = Convert.ToString(actual, CultureInfo.InvariantCulture);
            if (
                double.TryParse(
                    text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double number
                )
                && double.TryParse(
                    expected,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double wanted
                )
            )
            {
                switch (comparison)
                {
                    case "==":
                        return number == wanted;
                    case "!=":
                        return number != wanted;
                    case ">":
                        return wanted < number;
                    case "<":
                        return number < wanted;
                }
            }
            if (string.Equals(comparison, "==", System.StringComparison.Ordinal))
                return string.Equals(text, expected, StringComparison.OrdinalIgnoreCase);
            if (string.Equals(comparison, "!=", System.StringComparison.Ordinal))
                return !string.Equals(text, expected, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        private static void WriteFingerprintValue(
            Utf8JsonWriter writer,
            SerializedProperty property
        )
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    writer.WriteNumberValue(property.longValue);
                    break;
                case SerializedPropertyType.Enum:
                    writer.WriteNumberValue(property.intValue);
                    break;
                case SerializedPropertyType.ArraySize:
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.FixedBufferSize:
                    writer.WriteNumberValue(property.intValue);
                    break;
                case SerializedPropertyType.Boolean:
                    writer.WriteBooleanValue(property.boolValue);
                    break;
                case SerializedPropertyType.Float:
                    WriteFingerprintNumber(writer, property.doubleValue);
                    break;
                case SerializedPropertyType.String:
                    if (property.stringValue == null)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        writer.WriteStringValue(property.stringValue);
                    }
                    break;
                case SerializedPropertyType.Character:
                    writer.WriteNumberValue(property.intValue);
                    break;
                case SerializedPropertyType.Color:
                    WriteColor(writer, property.colorValue);
                    break;
                case SerializedPropertyType.Vector2:
                    WriteVector(writer, property.vector2Value.x, property.vector2Value.y);
                    break;
                case SerializedPropertyType.Vector3:
                    WriteVector(
                        writer,
                        property.vector3Value.x,
                        property.vector3Value.y,
                        property.vector3Value.z
                    );
                    break;
                case SerializedPropertyType.Vector4:
                    WriteVector(
                        writer,
                        property.vector4Value.x,
                        property.vector4Value.y,
                        property.vector4Value.z,
                        property.vector4Value.w
                    );
                    break;
                case SerializedPropertyType.Vector2Int:
                    WriteVector(writer, property.vector2IntValue.x, property.vector2IntValue.y);
                    break;
                case SerializedPropertyType.Vector3Int:
                    WriteVector(
                        writer,
                        property.vector3IntValue.x,
                        property.vector3IntValue.y,
                        property.vector3IntValue.z
                    );
                    break;
                case SerializedPropertyType.Quaternion:
                    WriteVector(
                        writer,
                        property.quaternionValue.x,
                        property.quaternionValue.y,
                        property.quaternionValue.z,
                        property.quaternionValue.w
                    );
                    break;
                case SerializedPropertyType.Rect:
                    WriteVector(
                        writer,
                        property.rectValue.x,
                        property.rectValue.y,
                        property.rectValue.width,
                        property.rectValue.height
                    );
                    break;
                case SerializedPropertyType.RectInt:
                    WriteVector(
                        writer,
                        property.rectIntValue.x,
                        property.rectIntValue.y,
                        property.rectIntValue.width,
                        property.rectIntValue.height
                    );
                    break;
                case SerializedPropertyType.Bounds:
                    Bounds bounds = property.boundsValue;
                    WriteVector(writer, bounds.center.x, bounds.center.y, bounds.center.z);
                    WriteVector(writer, bounds.size.x, bounds.size.y, bounds.size.z);
                    break;
                case SerializedPropertyType.BoundsInt:
                    BoundsInt boundsInt = property.boundsIntValue;
                    WriteVector(
                        writer,
                        boundsInt.position.x,
                        boundsInt.position.y,
                        boundsInt.position.z
                    );
                    WriteVector(writer, boundsInt.size.x, boundsInt.size.y, boundsInt.size.z);
                    break;
                case SerializedPropertyType.ObjectReference:
                    WriteObjectIdentity(writer, property.objectReferenceValue);
                    break;
                case SerializedPropertyType.ExposedReference:
                    WriteObjectIdentity(writer, property.exposedReferenceValue);
                    break;
                case SerializedPropertyType.ManagedReference:
                    writer.WriteNumberValue(ValidationManagedReferences.GetId(property));
                    if (string.IsNullOrEmpty(property.managedReferenceFullTypename))
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        writer.WriteStringValue(property.managedReferenceFullTypename);
                    }
                    break;
                case SerializedPropertyType.AnimationCurve:
                    WriteAnimationCurve(writer, property.animationCurveValue);
                    break;
                case SerializedPropertyType.Gradient:
                    WriteGradient(writer, ReadGradient(property));
                    break;
                case SerializedPropertyType.Hash128:
                    writer.WriteStringValue(property.hash128Value.ToString());
                    break;
                case SerializedPropertyType.Generic:
                    writer.WriteStringValue(property.type);
                    break;
                default:
                    writer.WriteStringValue(property.type);
                    WriteUnknownNumericValue(writer, property);
                    break;
            }
        }

        private static void WriteUnknownNumericValue(
            Utf8JsonWriter writer,
            SerializedProperty property
        )
        {
            try
            {
                writer.WriteNumberValue(property.longValue);
            }
            catch
            {
                writer.WriteNullValue();
            }
        }

        private static void WriteObjectIdentity(Utf8JsonWriter writer, Object reference)
        {
            if (reference == null)
            {
                writer.WriteNullValue();
                return;
            }

            GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(reference);
            if (
                id.targetObjectId != 0
                && !string.Equals(
                    id.assetGUID.ToString(),
                    "00000000000000000000000000000000",
                    StringComparison.Ordinal
                )
            )
            {
                writer.WriteStringValue(id.ToString());
                return;
            }

            writer.WriteStringValue(
                "transient:" + reference.GetUnityObjectId().ToString(CultureInfo.InvariantCulture)
            );
        }

        private static void WriteAnimationCurve(Utf8JsonWriter writer, AnimationCurve curve)
        {
            if (curve == null)
            {
                writer.WriteNullValue();
                return;
            }

            Keyframe[] keys = curve.keys;
            int keyCount = keys.Length;
            writer.WriteStartArray();
            WriteFingerprintNumber(writer, (int)curve.preWrapMode);
            WriteFingerprintNumber(writer, (int)curve.postWrapMode);
            for (int index = 0; index < keyCount; ++index)
            {
                Keyframe key = keys[index];
                writer.WriteStartArray();
                WriteFingerprintNumber(writer, key.time);
                WriteFingerprintNumber(writer, key.value);
                WriteFingerprintNumber(writer, key.inTangent);
                WriteFingerprintNumber(writer, key.outTangent);
                WriteFingerprintNumber(writer, key.inWeight);
                WriteFingerprintNumber(writer, key.outWeight);
                WriteFingerprintNumber(writer, (int)key.weightedMode);
                WriteFingerprintNumber(
                    writer,
                    (int)AnimationUtility.GetKeyLeftTangentMode(curve, index)
                );
                WriteFingerprintNumber(
                    writer,
                    (int)AnimationUtility.GetKeyRightTangentMode(curve, index)
                );
                writer.WriteEndArray();
            }
            writer.WriteEndArray();
        }

        private static Gradient ReadGradient(SerializedProperty property)
        {
            if (GradientValueProperty == null)
            {
                return null;
            }

            try
            {
                return GradientValueProperty.GetValue(property, null) as Gradient;
            }
            catch
            {
                return null;
            }
        }

        private static void WriteGradient(Utf8JsonWriter writer, Gradient gradient)
        {
            if (gradient == null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStartArray();
            foreach (GradientColorKey key in gradient.colorKeys)
            {
                WriteVector(writer, key.time, key.color.r, key.color.g, key.color.b, key.color.a);
            }
            foreach (GradientAlphaKey key in gradient.alphaKeys)
            {
                WriteVector(writer, key.time, key.alpha);
            }
            writer.WriteNumberValue((int)gradient.mode);
            writer.WriteEndArray();
        }

        private static void WriteColor(Utf8JsonWriter writer, Color color)
        {
            WriteVector(writer, color.r, color.g, color.b, color.a);
        }

        private static void WriteVector(Utf8JsonWriter writer, double x, double y)
        {
            writer.WriteStartArray();
            WriteFingerprintNumber(writer, x);
            WriteFingerprintNumber(writer, y);
            writer.WriteEndArray();
        }

        private static void WriteVector(Utf8JsonWriter writer, double x, double y, double z)
        {
            writer.WriteStartArray();
            WriteFingerprintNumber(writer, x);
            WriteFingerprintNumber(writer, y);
            WriteFingerprintNumber(writer, z);
            writer.WriteEndArray();
        }

        private static void WriteVector(
            Utf8JsonWriter writer,
            double x,
            double y,
            double z,
            double w
        )
        {
            writer.WriteStartArray();
            WriteFingerprintNumber(writer, x);
            WriteFingerprintNumber(writer, y);
            WriteFingerprintNumber(writer, z);
            WriteFingerprintNumber(writer, w);
            writer.WriteEndArray();
        }

        private static void WriteVector(
            Utf8JsonWriter writer,
            double x,
            double y,
            double z,
            double w,
            double v
        )
        {
            writer.WriteStartArray();
            WriteFingerprintNumber(writer, x);
            WriteFingerprintNumber(writer, y);
            WriteFingerprintNumber(writer, z);
            WriteFingerprintNumber(writer, w);
            WriteFingerprintNumber(writer, v);
            writer.WriteEndArray();
        }

        private static void WriteFingerprintNumber(Utf8JsonWriter writer, double value)
        {
            if (double.IsNaN(value))
            {
                writer.WriteStringValue("NaN");
            }
            else if (double.IsPositiveInfinity(value))
            {
                writer.WriteStringValue("Infinity");
            }
            else if (double.IsNegativeInfinity(value))
            {
                writer.WriteStringValue("-Infinity");
            }
            else
            {
                writer.WriteNumberValue(value);
            }
        }

        private static string Identity(Object subject, Transform transform)
        {
            GlobalObjectId id = GlobalObjectId.GetGlobalObjectIdSlow(subject);
            if (
                !string.Equals(
                    id.assetGUID.ToString(),
                    "00000000000000000000000000000000",
                    System.StringComparison.Ordinal
                )
            )
                return id.ToString();
            string path = transform.GetSiblingIndex().ToString(CultureInfo.InvariantCulture);
            for (Transform parent = transform.parent; parent != null; parent = parent.parent)
                path = parent.GetSiblingIndex().ToString(CultureInfo.InvariantCulture) + "/" + path;
            if (subject is Component component)
            {
                Component[] siblings = transform.GetComponents(component.GetType());
                path +=
                    ":" + Array.IndexOf(siblings, component).ToString(CultureInfo.InvariantCulture);
            }
            return "transient:" + path;
        }

        private static void WriteNormalizedReferences(
            JsonElement element,
            string path,
            IReadOnlyDictionary<string, string> references,
            Utf8JsonWriter writer
        )
        {
            if (references.TryGetValue(path, out string identity))
            {
                writer.WriteStringValue(identity);
                return;
            }
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    writer.WriteStartObject();
                    foreach (JsonProperty property in element.EnumerateObject())
                    {
                        writer.WritePropertyName(property.Name);
                        string childPath = string.IsNullOrWhiteSpace(path)
                            ? property.Name
                            : path + "." + property.Name;
                        WriteNormalizedReferences(property.Value, childPath, references, writer);
                    }
                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    int index = 0;
                    foreach (JsonElement child in element.EnumerateArray())
                    {
                        string childPath =
                            path
                            + ".Array.data["
                            + index.ToString(CultureInfo.InvariantCulture)
                            + "]";
                        WriteNormalizedReferences(child, childPath, references, writer);
                        ++index;
                    }
                    writer.WriteEndArray();
                    break;
                default:
                    writer.WriteRawValue(element.GetRawText());
                    break;
            }
        }

        private static bool RequiredFields(Object subject, ref bool found)
        {
            for (
                Type type = subject.GetType();
                type != null && type != typeof(Object);
                type = type.BaseType
            )
            {
                foreach (
                    FieldInfo field in type.GetFields(
                        BindingFlags.Instance
                            | BindingFlags.Public
                            | BindingFlags.NonPublic
                            | BindingFlags.DeclaredOnly
                    )
                )
                {
                    if (!field.IsDefined(typeof(WNotNullAttribute), true))
                        continue;
                    found = true;
                    object value = field.GetValue(subject);
                    if (value is IEnumerable collection && !(value is string))
                    {
                        foreach (object element in collection)
                            if (EmptyRequirement(element))
                                return true;
                    }
                    else if (
                        !typeof(IEnumerable).IsAssignableFrom(field.FieldType)
                        || field.FieldType == typeof(string)
                    )
                    {
                        if (EmptyRequirement(value))
                            return true;
                    }
                }
            }
            return false;
        }

        private static bool EmptyRequirement(object value)
        {
            return value == null
                || value is Object unityObject && unityObject == null
                || value is string text && string.IsNullOrEmpty(text);
        }

        private static bool TryRead(Object subject, string path, string property, out object value)
        {
            GameObject gameObject = subject is Component subjectComponent
                ? subjectComponent.gameObject
                : subject as GameObject;
            switch (property)
            {
                case "[Required] fields":
                    bool found = false;
                    if (gameObject != null)
                    {
                        foreach (
                            MonoBehaviour component in gameObject.GetComponents<MonoBehaviour>()
                        )
                        {
                            if (component != null && RequiredFields(component, ref found))
                            {
                                value = null;
                                return true;
                            }
                        }
                    }
                    else if (subject != null && RequiredFields(subject, ref found))
                    {
                        value = null;
                        return true;
                    }
                    value = found ? "assigned" : null;
                    return found;
                case "AudioSource.spatialBlend":
                case "AudioSource.clip.channels":
                    AudioSource audio = subject as AudioSource;
                    if (
                        audio == null
                        && (gameObject == null || !gameObject.TryGetComponent(out audio))
                    )
                    {
                        value = null;
                        return false;
                    }
                    object audioValue = null;
                    if (
                        string.Equals(
                            property,
                            "AudioSource.spatialBlend",
                            System.StringComparison.Ordinal
                        )
                    )
                        audioValue = audio.spatialBlend;
                    else if (audio.clip != null)
                        audioValue = audio.clip.channels;
                    value = audioValue;
                    return true;
                case "Rigidbody.mass":
                    Rigidbody body = subject as Rigidbody;
                    if (
                        body == null
                        && (gameObject == null || !gameObject.TryGetComponent(out body))
                    )
                    {
                        value = null;
                        return false;
                    }
                    value = body.mass;
                    return true;
                case "Renderer.sharedMaterial":
                    Renderer renderer = subject as Renderer;
                    if (
                        renderer == null
                        && (gameObject == null || !gameObject.TryGetComponent(out renderer))
                    )
                    {
                        value = null;
                        return false;
                    }
                    value = renderer.sharedMaterial;
                    return true;
                case "Transform.localScale.y":
                    if (gameObject == null)
                    {
                        value = null;
                        return false;
                    }
                    value = gameObject.transform.localScale.y;
                    return true;
                case "Collider.isTrigger":
                    Collider collider = subject as Collider;
                    if (
                        collider == null
                        && (gameObject == null || !gameObject.TryGetComponent(out collider))
                    )
                    {
                        value = null;
                        return false;
                    }
                    value = collider.isTrigger;
                    return true;
                case "Texture.maxSize":
                    if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
                    {
                        value = null;
                        return false;
                    }
                    value = importer.maxTextureSize;
                    return true;
                default:
                    value = null;
                    return false;
            }
        }

        /// <inheritdoc />
        public bool AppliesTo(in ValidationTarget target)
        {
            if (
                !string.Equals(
                    ValidationWorkspaceSettings.CategoryFor(target.AssetPath),
                    _definition.target,
                    System.StringComparison.Ordinal
                )
            )
            {
                return false;
            }
            string filter = (_definition.pathFilter ?? string.Empty).TrimEnd('/', '\\');
            return filter.Length == 0
                || string.Equals(target.AssetPath, filter, StringComparison.Ordinal)
                || target.AssetPath.StartsWith(filter + "/", StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public void Validate(
            in ValidationTarget target,
            Object asset,
            List<ValidationFinding> findings
        )
        {
            if (_definition.checks == null || _definition.checks.Count == 0 || findings == null)
            {
                return;
            }
            if (asset is SceneAsset)
            {
                Scene previous = SceneManager.GetActiveScene();
                Scene scene = SceneManager.GetSceneByPath(target.AssetPath);
                bool opened = !scene.IsValid() || !scene.isLoaded;
                if (opened)
                    scene = EditorSceneManager.OpenScene(target.AssetPath, OpenSceneMode.Additive);
                try
                {
                    foreach (GameObject root in scene.GetRootGameObjects())
                        ValidateHierarchy(in target, root, findings);
                }
                finally
                {
                    if (opened)
                        EditorSceneManager.CloseScene(scene, true);
                    if (previous.IsValid() && previous.isLoaded)
                        SceneManager.SetActiveScene(previous);
                }
            }
            else if (asset is GameObject gameObject)
            {
                ValidateHierarchy(in target, gameObject, findings);
            }
            else
            {
                ValidateObject(in target, asset, string.Empty, findings);
            }
        }

        internal bool MatchesSubject(Object subject, string path)
        {
            foreach (ValidationWorkspaceSettings.RuleCondition condition in _definition.checks)
                if (
                    !TryRead(subject, path, condition.property, out object value)
                    || !Matches(value, condition.comparison, condition.value)
                )
                    return false;
            return 0 < _definition.checks.Count;
        }

        private void ValidateHierarchy(
            in ValidationTarget target,
            GameObject root,
            List<ValidationFinding> findings
        )
        {
            Type componentType = PrimaryComponentType(_definition);
            foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (componentType != null)
                {
                    foreach (Component component in transform.GetComponents(componentType))
                        ValidateObject(
                            in target,
                            component,
                            Identity(component, transform),
                            findings
                        );
                }
                else
                    ValidateObject(
                        in target,
                        transform.gameObject,
                        Identity(transform.gameObject, transform),
                        findings
                    );
            }
        }

        private void ValidateObject(
            in ValidationTarget target,
            Object subject,
            string discriminator,
            List<ValidationFinding> findings
        )
        {
            if (!MatchesSubject(subject, target.AssetPath))
                return;
            if (string.IsNullOrWhiteSpace(discriminator) && subject != null)
                discriminator = GlobalObjectId.GetGlobalObjectIdSlow(subject).ToString();
            findings.Add(
                new ValidationFinding(
                    RuleId,
                    _definition.severity,
                    subject,
                    target.AssetGuid,
                    target.AssetPath,
                    discriminator,
                    _definition.message,
                    subject == null ? string.Empty : Fingerprint(subject, target.AssetPath)
                )
            );
        }
    }
#endif
}
