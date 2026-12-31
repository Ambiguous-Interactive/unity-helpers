// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using UnityEngine;
#if UNITY_2023_2_OR_NEWER
    using RegisteredTag = UnityEngine.TagHandle;
#else
    using RegisteredTag = System.String;
#endif

    /// <summary>Checks a live Unity tag against a snapshot of registered tag names.</summary>
    /// <remarks>
    /// Create and use this filter on the main thread. Rebuild after a reload or a change to
    /// the list or the project's tag definitions. A target can change its tag at any time.
    /// For a null literal, use a typed argument such as <c>Matches((GameObject)null)</c>.
    /// </remarks>
    /// <example>
    /// <code>
    /// string[] names = { "Player", "Respawn" };
    /// GameObjectTagFilter filter = new GameObjectTagFilter(names);
    /// int invalidNames = filter.InvalidTagCount;
    /// bool acceptsObject = filter.Matches(gameObject);
    /// bool acceptsComponent = filter.Matches(transform);
    /// </code>
    /// </example>
    public sealed class GameObjectTagFilter
    {
        /// <summary>Counts the entries skipped during setup.</summary>
        /// <remarks>Each null, empty, malformed or unregistered name counts once per occurrence.</remarks>
        public int InvalidTagCount => _tags.Length - _count;

        private readonly RegisteredTag[] _tags;
        private readonly int _count;

        /// <summary>Resolves tag names in order, including duplicates.</summary>
        /// <param name="tags">Exact names, including whitespace. Keep the list stable during setup.</param>
        /// <remarks>
        /// A null or empty list matches nothing. Embedded null characters and unpaired surrogates
        /// make a name invalid. Setup allocates storage and skips invalid names.
        /// Before Unity 2023.2, setup calls <see cref="GameObject.FindWithTag"/> for each
        /// well-formed name and discards the result.
        /// </remarks>
        public GameObjectTagFilter(IReadOnlyList<string> tags)
        {
            int count = tags?.Count ?? 0;
            if (count <= 0)
            {
                _tags = Array.Empty<RegisteredTag>();
                return;
            }

            _tags = new RegisteredTag[count];
            for (int index = 0; index < count; ++index)
            {
                string name = tags[index];
                if (!IsWellFormed(name))
                {
                    continue;
                }
                try
                {
#if UNITY_2023_2_OR_NEWER
                    RegisteredTag tag = TagHandle.GetExistingTag(name);
#else
                    _ = GameObject.FindWithTag(name);
                    RegisteredTag tag = name;
#endif
                    _tags[_count++] = tag;
                }
                catch (UnityException)
                {
                    // Unity throws for names removed from the project's tag definitions.
                }
            }
        }

        private static bool IsWellFormed(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            int length = name.Length;
            for (int index = 0; index < length; ++index)
            {
                char value = name[index];
                if (value == '\0')
                {
                    return false;
                }
                if (char.IsSurrogate(value))
                {
                    if (!char.IsSurrogatePair(name, index))
                    {
                        return false;
                    }
                    ++index;
                }
            }
            return true;
        }

        /// <summary>Checks the object's current tag.</summary>
        /// <param name="target">The object to check.</param>
        /// <returns>True on the first match. A null or destroyed object returns false.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Matches(GameObject target)
        {
            return 0 < _count && target != null && MatchesTag(target);
        }

        /// <summary>Checks the current tag of the component's GameObject.</summary>
        /// <param name="target">The component to check.</param>
        /// <returns>True on the first match. A null or destroyed component returns false.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Matches(Component target)
        {
            return 0 < _count && target != null && MatchesTag(target.gameObject);
        }

        private bool MatchesTag(GameObject target)
        {
            for (int index = 0; index < _count; ++index)
            {
                if (target.CompareTag(_tags[index]))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
