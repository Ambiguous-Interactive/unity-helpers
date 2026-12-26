// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;

    /// <summary>A serializable collection that tests create by kind.</summary>
    public enum SavedCollectionKind
    {
        [Obsolete("Choose a collection.")]
        None = 0,
        HashSet = 1,
        SortedSet = 2,
        Dictionary = 3,
        SortedDictionary = 4,
    }
}
