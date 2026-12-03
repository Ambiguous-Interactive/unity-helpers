// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Buffers;
    using System.Text;
    using System.Text.Json;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;

    internal static class SpriteSheetAnimationCreatorSession
    {
        // The legacy payload contained EditorWindow geometry, chrome and UI state.
        private static readonly string[] LayoutFields =
        {
            "m_MinSize",
            "m_MaxSize",
            "m_TitleContent",
            "m_Pos",
            "m_SerializedDataModeController",
            "m_ViewDataDictionary",
            "m_OverlayCanvas",
        };

        internal static bool TryCapture(SpriteSheetAnimationCreator window, out string data)
        {
            using SerializedObject layout = new(window);
            ArrayBufferWriter<byte> bytes = new();
            using Utf8JsonWriter writer = new(bytes);
            writer.WriteStartObject();
            foreach (string field in LayoutFields)
            {
                using SerializedProperty property = layout.FindProperty(field);
                if (property == null)
                {
                    continue;
                }

                writer.WritePropertyName(field);
                if (!TryWriteProperty(writer, property))
                {
                    data = null;
                    return false;
                }
            }
            writer.WriteEndObject();
            writer.Flush();
            data = Encoding.UTF8.GetString(bytes.WrittenSpan);
            return true;
        }

        internal static bool TryRestore(SpriteSheetAnimationCreator window, string data)
        {
            if (string.IsNullOrWhiteSpace(data))
            {
                return false;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(data);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                using SerializedObject layout = new(window);
                foreach (string field in LayoutFields)
                {
                    if (!root.TryGetProperty(field, out JsonElement value))
                    {
                        continue;
                    }

                    using SerializedProperty property = layout.FindProperty(field);
                    if (property != null && !TryReadProperty(property, value))
                    {
                        return false;
                    }
                }

                layout.ApplyModifiedPropertiesWithoutUndo();
                return true;
            }
            catch (Exception exception)
                when (exception is JsonException or ArgumentException or InvalidOperationException)
            {
                return false;
            }
        }

        private static bool TryWriteProperty(Utf8JsonWriter writer, SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Generic:
                    return TryWriteChildren(writer, property);
                case SerializedPropertyType.Boolean:
                    writer.WriteBooleanValue(property.boolValue);
                    return true;
                case SerializedPropertyType.Integer:
                    writer.WriteNumberValue(property.longValue);
                    return true;
                case SerializedPropertyType.Enum:
                    writer.WriteNumberValue(property.intValue);
                    return true;
                case SerializedPropertyType.Float:
                    double number = property.doubleValue;
                    if (!WallMath.IsFinite(number))
                    {
                        return false;
                    }
                    writer.WriteNumberValue(number);
                    return true;
                case SerializedPropertyType.String:
                    writer.WriteStringValue(property.stringValue);
                    return true;
                case SerializedPropertyType.Vector2:
                    Vector2 vector = property.vector2Value;
                    if (!vector.IsFinite())
                    {
                        return false;
                    }
                    Vector2Converter.Instance.Write(writer, vector, null);
                    return true;
                case SerializedPropertyType.Rect:
                    Rect rect = property.rectValue;
                    if (
                        !WallMath.IsFinite(rect.x)
                        || !WallMath.IsFinite(rect.y)
                        || !WallMath.IsFinite(rect.width)
                        || !WallMath.IsFinite(rect.height)
                    )
                    {
                        return false;
                    }
                    writer.WriteStartObject();
                    writer.WriteString("serializedVersion", "2");
                    writer.WriteNumber(nameof(Rect.x), rect.x);
                    writer.WriteNumber(nameof(Rect.y), rect.y);
                    writer.WriteNumber(nameof(Rect.width), rect.width);
                    writer.WriteNumber(nameof(Rect.height), rect.height);
                    writer.WriteEndObject();
                    return true;
                case SerializedPropertyType.ObjectReference:
                    writer.WriteStartObject();
#if UNITY_6000_6_OR_NEWER
                    writer.WriteNumber(
                        "instanceID",
                        EntityId.ToULong(property.objectReferenceEntityIdValue)
                    );
#else
                    writer.WriteNumber("instanceID", property.objectReferenceInstanceIDValue);
#endif
                    writer.WriteEndObject();
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryWriteChildren(Utf8JsonWriter writer, SerializedProperty property)
        {
            if (property.isArray)
            {
                writer.WriteStartArray();
                int length = property.arraySize;
                for (int index = 0; index < length; ++index)
                {
                    using SerializedProperty element = property.GetArrayElementAtIndex(index);
                    if (!TryWriteProperty(writer, element))
                    {
                        return false;
                    }
                }
                writer.WriteEndArray();
                return true;
            }

            writer.WriteStartObject();
            using SerializedProperty child = property.Copy();
            int parentDepth = property.depth;
            bool enterChildren = true;
            while (child.Next(enterChildren) && parentDepth < child.depth)
            {
                enterChildren = false;
                writer.WritePropertyName(child.name);
                if (!TryWriteProperty(writer, child))
                {
                    return false;
                }
            }
            writer.WriteEndObject();
            return true;
        }

        private static bool TryReadProperty(SerializedProperty property, JsonElement value)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Generic:
                    return TryReadChildren(property, value);
                case SerializedPropertyType.Boolean
                    when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    property.boolValue = value.GetBoolean();
                    return true;
                case SerializedPropertyType.Integer
                    when value.ValueKind == JsonValueKind.Number
                        && value.TryGetInt64(out long integer):
                    property.longValue = integer;
                    return true;
                case SerializedPropertyType.Enum
                    when value.ValueKind == JsonValueKind.Number
                        && value.TryGetInt32(out int enumerator):
                    property.intValue = enumerator;
                    return true;
                case SerializedPropertyType.Float
                    when value.ValueKind == JsonValueKind.Number
                        && value.TryGetDouble(out double number)
                        && WallMath.IsFinite(number):
                    property.doubleValue = number;
                    return true;
                case SerializedPropertyType.String
                    when value.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                    property.stringValue = value.GetString() ?? string.Empty;
                    return true;
                case SerializedPropertyType.Vector2
                    when value.ValueKind == JsonValueKind.Object
                        && TryReadComponent(value, nameof(Vector2.x), out float x)
                        && TryReadComponent(value, nameof(Vector2.y), out float y):
                    property.vector2Value = new Vector2(x, y);
                    return true;
                case SerializedPropertyType.Rect
                    when value.ValueKind == JsonValueKind.Object
                        && TryReadComponent(value, nameof(Rect.x), out float left)
                        && TryReadComponent(value, nameof(Rect.y), out float top)
                        && TryReadComponent(value, nameof(Rect.width), out float width)
                        && TryReadComponent(value, nameof(Rect.height), out float height):
                    property.rectValue = new Rect(left, top, width, height);
                    return true;
                case SerializedPropertyType.ObjectReference
                    when value.ValueKind == JsonValueKind.Object
                        && value.TryGetProperty("instanceID", out JsonElement reference)
                        && reference.ValueKind == JsonValueKind.Number:
                    return TryReadReference(property, reference);
                default:
                    return false;
            }
        }

        private static bool TryReadChildren(SerializedProperty property, JsonElement value)
        {
            if (property.isArray)
            {
                if (value.ValueKind != JsonValueKind.Array)
                {
                    return false;
                }

                int index = 0;
                property.arraySize = value.GetArrayLength();
                foreach (JsonElement element in value.EnumerateArray())
                {
                    using SerializedProperty child = property.GetArrayElementAtIndex(index);
                    ++index;
                    if (!TryReadProperty(child, element))
                    {
                        return false;
                    }
                }
                return true;
            }

            if (value.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (JsonProperty field in value.EnumerateObject())
            {
                using SerializedProperty child = property.FindPropertyRelative(field.Name);
                if (child != null && !TryReadProperty(child, field.Value))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool TryReadReference(SerializedProperty property, JsonElement reference)
        {
#if UNITY_6000_6_OR_NEWER
            if (!reference.TryGetUInt64(out ulong rawId))
            {
                return false;
            }
            property.objectReferenceEntityIdValue = EntityId.FromULong(rawId);
#else
            if (!reference.TryGetInt32(out int instanceId))
            {
                return false;
            }
            property.objectReferenceInstanceIDValue = instanceId;
#endif
            return true;
        }

        private static bool TryReadComponent(JsonElement value, string name, out float component)
        {
            if (
                value.TryGetProperty(name, out JsonElement part)
                && part.ValueKind == JsonValueKind.Number
                && part.TryGetSingle(out float number)
                && WallMath.IsFinite(number)
            )
            {
                component = number;
                return true;
            }

            component = default;
            return false;
        }
    }
#endif
}
