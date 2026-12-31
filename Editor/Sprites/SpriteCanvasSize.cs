// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;

    /// <summary>Determines how much clear space to add above and to the right of a sprite.</summary>
    public enum SpriteCanvasSize
    {
        /// <summary>Choose an explicit size rule.</summary>
        [Obsolete("Use Exact to keep the original dimensions.")]
        None = 0,

        /// <summary>Keep the exact size after cropping and explicit padding.</summary>
        Exact = 1,

        /// <summary>Round each side up to a multiple of four pixels.</summary>
        BlockAligned = 2,

        /// <summary>Round each side up to a power of two, with a minimum of four pixels.</summary>
        PowerOfTwo = 3,

        /// <summary>Use powers of two with mipmaps and multiples of four without them.</summary>
        Automatic = 4,
    }
#endif
}
