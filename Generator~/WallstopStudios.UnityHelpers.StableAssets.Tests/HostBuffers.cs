// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Text;

    public static class Buffers
    {
        public static readonly HostPool<StringBuilder> StringBuilder = new(
            static () => new StringBuilder(),
            static builder => builder.Clear()
        );
    }
}
