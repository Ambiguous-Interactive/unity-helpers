// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core.TestTypes
{
    using System;
    using UnityEngine;

    [Serializable]
    public sealed class SpriteReferenceTestNode
    {
        public Sprite[] sprites = Array.Empty<Sprite>();

        [SerializeReference]
        public SpriteReferenceTestNode next;
    }
}
