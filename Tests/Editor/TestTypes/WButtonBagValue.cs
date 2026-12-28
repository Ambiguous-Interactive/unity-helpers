// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    // The list is missing until something calls the constructor, which an untouched argument does not.
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public struct WButtonBagValue : IEquatable<WButtonBagValue>
    {
        public List<int> Items { get; }

        // Text cannot change an array or an object that the type creates itself.
        public int[] Sizes => new[] { amount };

        public WButtonLootValue Loot => new();

        public int amount;

        public WButtonBagValue(int amount)
        {
            this.amount = amount;
            Items = new List<int>();
        }

        public bool Equals(WButtonBagValue other)
        {
            return amount == other.amount && Equals(Items, other.Items);
        }

        public override bool Equals(object obj)
        {
            return obj is WButtonBagValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            return amount;
        }
    }
}
