// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator
{
    using System.Collections.Concurrent;
    using System.Text;

    /// <summary>Rents cleared builders to emitters that keep them inside one call.</summary>
    /// <remarks>
    /// Generators may run concurrently and emission re-enters through nested helpers, so a rental is
    /// never shared: <see cref="ConcurrentBag{T}"/> hands each rental its own builder, and
    /// <see cref="Return"/> clears before the builder can be rented again.
    /// </remarks>
    internal static class StringBuilderPool
    {
        private const int MaxRetainedCapacity = 4096;

        private static readonly ConcurrentBag<StringBuilder> Builders =
            new ConcurrentBag<StringBuilder>();

        internal static StringBuilder Rent()
        {
            if (Builders.TryTake(out StringBuilder builder))
            {
                return builder;
            }

            return new StringBuilder();
        }

        internal static void Return(StringBuilder builder)
        {
            if (builder == null || MaxRetainedCapacity < builder.Capacity)
            {
                return;
            }

            builder.Clear();
            Builders.Add(builder);
        }
    }
}
