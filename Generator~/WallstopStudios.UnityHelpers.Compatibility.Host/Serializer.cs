// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System.Text.Json;

    internal static class Serializer
    {
        internal static string JsonStringify<T>(T value)
        {
            return JsonSerializer.Serialize(value);
        }
    }
}
