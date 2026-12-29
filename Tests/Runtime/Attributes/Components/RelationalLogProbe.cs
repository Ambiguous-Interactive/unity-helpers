// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes.Components
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    public sealed class RelationalLogProbe : MonoBehaviour
    {
        [ParentComponent(OnlyAncestors = true)]
        [SiblingComponent]
        [ChildComponent(OnlyDescendants = true)]
        public SpriteRenderer single;

        [ParentComponent(OnlyAncestors = true)]
        [SiblingComponent]
        [ChildComponent(OnlyDescendants = true)]
        public List<SpriteRenderer> matches;

        [ParentComponent(OnlyAncestors = true, Optional = true, SkipIfAssigned = true)]
        [SiblingComponent(Optional = true, SkipIfAssigned = true)]
        [ChildComponent(OnlyDescendants = true, Optional = true, SkipIfAssigned = true)]
        public SpriteRenderer optional;
    }
}
