// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>Reports the sprites that need a larger canvas, or that received one.</summary>
    public sealed class SpriteCanvasResult
    {
        /// <summary>Gets the new canvas size in pixels by asset path, including planned changes in a preview.</summary>
        public IReadOnlyDictionary<string, Vector2Int> Changes => _changes;

        /// <summary>Gets the number of files that already fit the size rule.</summary>
        public int Unchanged { get; internal set; }

        /// <summary>Gets the reasons that some files could not be processed.</summary>
        public IReadOnlyList<string> Errors => _errors;

        private readonly Dictionary<string, Vector2Int> _changes = new(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly List<string> _errors = new();

        internal void AddChange(string path, Vector2Int size)
        {
            _changes.Add(path, size);
        }

        internal void AddError(string error)
        {
            _errors.Add(error);
        }
    }
#endif
}
