// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Text;

    /// <summary>Host-test pool surface matching the production Buffers entry points.</summary>
    public static class Buffers
    {
        /// <summary>Pool for reusable string builders.</summary>
        public static readonly HostPool<StringBuilder> StringBuilder = new(
            static () => new StringBuilder(),
            static builder => builder.Clear()
        );

        internal static PooledResource<StringBuilder> GetStringBuilder(
            int capacity,
            out StringBuilder builder
        )
        {
            PooledResource<StringBuilder> lease = StringBuilder.Get(out StringBuilder result);
            try
            {
                result.EnsureCapacity(capacity);
                builder = result;
                return lease;
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }
    }
}
