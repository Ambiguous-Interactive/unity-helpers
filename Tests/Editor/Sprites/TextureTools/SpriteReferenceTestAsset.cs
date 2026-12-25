// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;

    internal sealed class SpriteReferenceTestAsset : ScriptableObject
    {
        public int[] numbers = { 1, 2, 3 };
        public string text = "text";
        public Sprite direct;

        [HideInInspector]
        public Sprite hidden;
        public List<Sprite> list = new();
        public List<GameObject> prefabs = new();
        public List<SpriteReferenceTestNode> nested = new();

        [SerializeReference]
        public SpriteReferenceTestNode managed;
    }
}
