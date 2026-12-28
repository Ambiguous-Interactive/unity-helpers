// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public sealed class WButtonChestValue
    {
        public ICollection<int> Items { get; } = new List<int>();

        public HashSet<int> Tags { get; } = new();

        public WButtonLootValue Loot { get; } = new();

        // Text cannot change the members below.
        public IReadOnlyList<int> Prices { get; } = new List<int>();

        public SerializableList<int> Weights { get; } = new();

        public Version Edition { get; } = new(1, 0);
    }
}
