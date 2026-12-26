// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.ComponentModel;
    using System.Text.Json;

    /// <summary>
    /// The untyped base of every generated JSON codec.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class WJsonCodec
    {
        // System.Text.Json skips the per-element converter depth check only when a
        // collection can write its elements directly.
        internal virtual bool ChecksElementDepth(JsonSerializerOptions options) => false;

        private protected WJsonCodec() { }

        internal abstract object ReadObject(
            ref Utf8JsonReader reader,
            JsonSerializerOptions options
        );

        internal abstract void WriteObject(
            Utf8JsonWriter writer,
            object value,
            JsonSerializerOptions options
        );

        internal virtual void Bind(WJsonCodecContext context) { }
    }
}
