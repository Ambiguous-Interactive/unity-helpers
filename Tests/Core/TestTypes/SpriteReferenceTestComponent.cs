// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core.TestTypes
{
    using System.Collections.Generic;
    using UnityEngine;

    public sealed class SpriteReferenceTestComponent : MonoBehaviour
    {
        public Sprite direct;
        public ScriptableObject related;
        public List<Sprite> list = new();
        public List<SpriteReferenceTestNode> nested = new();
    }
}
