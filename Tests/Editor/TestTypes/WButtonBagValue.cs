// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;

    // The list is missing until something calls the constructor, which an untouched argument does not.
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public struct WButtonBagValue
    {
        public List<int> Items { get; }

        public int amount;

        public WButtonBagValue(int amount)
        {
            this.amount = amount;
            Items = new List<int>();
        }
    }
}
