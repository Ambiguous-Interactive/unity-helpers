// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Attributes
{
    using System;

    /// <summary>Marks a type that is compiled only while editor-only symbols are defined.</summary>
    /// <remarks>
    /// The <c>WUH031</c> analyzer reports a player-assembly <c>using</c> of a namespace whose types
    /// all carry this marker. Metadata alone cannot show that an editor compile excluded a type, so
    /// a referenced assembly that hides types behind <c>UNITY_EDITOR</c> marks them here to make the
    /// player-build failure visible before the player build runs.
    /// </remarks>
    [AttributeUsage(
        AttributeTargets.Class
            | AttributeTargets.Struct
            | AttributeTargets.Interface
            | AttributeTargets.Enum
            | AttributeTargets.Delegate,
        Inherited = false,
        AllowMultiple = false
    )]
    public sealed class EditorOnlyTypeAttribute : Attribute { }
}
