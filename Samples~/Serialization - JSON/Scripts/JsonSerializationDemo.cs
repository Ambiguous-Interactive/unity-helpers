// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace Samples.UnityHelpers.Serialization.Json
{
    using System;
    using System.Text.Json.Serialization;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Stores the values used by the JSON example.</summary>
    [Serializable]
    [WJsonContract]
    public partial struct SampleSave : IEquatable<SampleSave>
    {
#pragma warning disable WPROTO028 // This sample demonstrates JSON, not WallstopProto serialization.
        [JsonInclude]
        public Vector3 position;

        [JsonInclude]
        public Quaternion rotation;

        [JsonInclude]
        public Color color;

        [JsonInclude]
        public Rect screenRect;
#pragma warning restore WPROTO028

        /// <summary>Compares the saved values.</summary>
        public bool Equals(SampleSave other)
        {
            return position.Equals(other.position)
                && rotation.Equals(other.rotation)
                && color.Equals(other.color)
                && screenRect.Equals(other.screenRect);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is SampleSave other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Objects.HashCode(position, rotation, color, screenRect);
        }
    }

    /// <summary>
    /// Demonstrates JSON serialization using Unity-aware converters and helper APIs.
    /// </summary>
    public sealed class JsonSerializationDemo : MonoBehaviour
    {
        private void Start()
        {
            SampleSave save = new SampleSave
            {
                position = new Vector3(1f, 2f, 3f),
                rotation = Quaternion.Euler(10f, 20f, 30f),
                color = new Color(1.2f, 0.5f, 0.3f, 1f),
                screenRect = new Rect(10f, 20f, 1920f, 1080f),
            };

            string json = Serializer.JsonStringify(save, pretty: true);
            Debug.Log("Serialized (pretty):\n" + json);

            SampleSave roundtrip = Serializer.JsonDeserialize<SampleSave>(json);
            // Fast omits ordinary fields. JsonInclude selects the four values in this save.
            byte[] bytes = Serializer.JsonSerializeFast(save);
            SampleSave fastDecoded = Serializer.JsonDeserializeFast<SampleSave>(bytes);
            if (!save.Equals(roundtrip) || !save.Equals(fastDecoded))
            {
                Debug.LogError("The text or Fast JSON round trip changed a saved value.");
                return;
            }

            Debug.Log($"Both saves reloaded all four fields. Fast JSON used {bytes.Length} bytes.");
        }
    }
}
