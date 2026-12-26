// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Collections.Concurrent;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// The codecs built for one <see cref="JsonSerializerOptions"/> instance.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The package's own options are pinned and never change. A caller's options get a plan only once
    /// they are read-only, so a plan cannot go stale, and only from the second time they are seen, so
    /// code that creates options for each call does not pay for plans it never uses.
    /// </para>
    /// <para>
    /// The plans of a caller's options sit in a small table that holds the options weakly. A codec
    /// keeps no reference to the options either. When the table is full, further options use
    /// System.Text.Json.
    /// </para>
    /// </remarks>
    internal sealed class WJsonOptionsPlan
    {
        internal const int MaxCallerOptions = 8;

        private static readonly object Gate = new();

        private static volatile WJsonOptionsPlan[] _pinned = Array.Empty<WJsonOptionsPlan>();
        private static volatile WJsonOptionsPlan[] _callers = Array.Empty<WJsonOptionsPlan>();

        private readonly JsonSerializerOptions _pinnedOptions;
        private readonly WeakReference<JsonSerializerOptions> _callerOptions;
        private readonly ConcurrentDictionary<Type, Entry> _entries = new();

        private WJsonOptionsPlan(JsonSerializerOptions options, bool pinned)
        {
            if (pinned)
            {
                _pinnedOptions = options;
            }
            else
            {
                _callerOptions = new WeakReference<JsonSerializerOptions>(options);
            }
        }

        /// <summary>Gives options that never change a plan for the life of the domain.</summary>
        internal static void Pin(JsonSerializerOptions options)
        {
            lock (Gate)
            {
                _pinned = Append(_pinned, new WJsonOptionsPlan(options, pinned: true));
            }
        }

        internal static bool IsPackageConverter(JsonConverter converter)
        {
            foreach (WJsonOptionsPlan plan in _pinned)
            {
                foreach (JsonConverter known in plan._pinnedOptions.Converters)
                {
                    if (ReferenceEquals(known, converter))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        internal static bool TryFind(JsonSerializerOptions options, out WJsonOptionsPlan plan)
        {
            foreach (WJsonOptionsPlan candidate in _pinned)
            {
                if (ReferenceEquals(candidate._pinnedOptions, options))
                {
                    plan = candidate;
                    return true;
                }
            }

            WJsonOptionsPlan[] callers = _callers;
            bool hasRoom = callers.Length < MaxCallerOptions;
            foreach (WJsonOptionsPlan candidate in callers)
            {
                if (!candidate._callerOptions.TryGetTarget(out JsonSerializerOptions target))
                {
                    hasRoom = true;
                }
                else if (ReferenceEquals(target, options))
                {
                    plan = candidate;
                    return true;
                }
            }

            if (hasRoom && options.IsReadOnly)
            {
                Remember(options);
            }

            plan = null;
            return false;
        }

        private static void Remember(JsonSerializerOptions options)
        {
            lock (Gate)
            {
                WJsonOptionsPlan[] callers = Array.FindAll(_callers, caller =>
                    caller._callerOptions.TryGetTarget(out _)
                );
                bool known = Array.Exists(callers, caller =>
                    caller._callerOptions.TryGetTarget(out JsonSerializerOptions target)
                    && ReferenceEquals(target, options)
                );
                if (!known && callers.Length < MaxCallerOptions)
                {
                    _callers = Append(callers, new WJsonOptionsPlan(options, pinned: false));
                }
            }
        }

        private static WJsonOptionsPlan[] Append(WJsonOptionsPlan[] plans, WJsonOptionsPlan plan)
        {
            WJsonOptionsPlan[] grown = new WJsonOptionsPlan[plans.Length + 1];
            Array.Copy(plans, grown, plans.Length);
            grown[plans.Length] = plan;
            return grown;
        }

        internal bool TryGetCodec(Type type, JsonSerializerOptions options, out WJsonCodec codec)
        {
            int registered = WJsonCodecRegistry.Count;
            if (
                !_entries.TryGetValue(type, out Entry entry)
                || (entry.Codec == null && entry.Registered != registered)
            )
            {
                // A refusal can come from a nested type whose assembly had not registered yet.
                entry = new Entry(WJsonCodecs.Build(type, options), registered);
                // concurrent-overwrite: every thread builds an equivalent codec for the same options.
                _entries[type] = entry;
            }

            codec = entry.Codec;
            return codec != null;
        }

        private sealed class Entry
        {
            internal WJsonCodec Codec { get; }

            internal int Registered { get; }

            internal Entry(WJsonCodec codec, int registered)
            {
                Codec = codec;
                Registered = registered;
            }
        }
    }
}
