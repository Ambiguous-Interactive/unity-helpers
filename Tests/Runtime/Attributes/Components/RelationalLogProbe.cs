// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes.Components
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    public sealed class RelationalLogProbe : MonoBehaviour
    {
        /// <summary>The required reference a log callback can repair.</summary>
        [ParentComponent(OnlyAncestors = true)]
        [SiblingComponent]
        [ChildComponent(OnlyDescendants = true)]
        public SpriteRenderer single;

        /// <summary>All matches collected after the single reference is assigned.</summary>
        [ParentComponent(OnlyAncestors = true)]
        [SiblingComponent]
        [ChildComponent(OnlyDescendants = true)]
        public List<SpriteRenderer> matches;

        /// <summary>A preassigned reference that a later lookup should keep.</summary>
        [ParentComponent(OnlyAncestors = true, Optional = true, SkipIfAssigned = true)]
        [SiblingComponent(Optional = true, SkipIfAssigned = true)]
        [ChildComponent(OnlyDescendants = true, Optional = true, SkipIfAssigned = true)]
        public SpriteRenderer optional;
    }
}
