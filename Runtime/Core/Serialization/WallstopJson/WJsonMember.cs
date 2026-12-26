// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.ComponentModel;

    /// <summary>One row of a generated codec's member table.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly struct WJsonMember : IEquatable<WJsonMember>
    {
        /// <summary>The C# name of the member.</summary>
        public string Name { get; }

        /// <summary>The name from <c>[JsonPropertyName]</c>, or <c>null</c>.</summary>
        public string JsonName { get; }

        /// <summary>The value of <c>[JsonPropertyOrder]</c>, or zero.</summary>
        public int Order { get; }

        /// <summary>What kind of member this is.</summary>
        public WJsonMemberTraits Traits { get; }

        /// <summary>Creates one row of the member table.</summary>
        public WJsonMember(string name, string jsonName, int order, WJsonMemberTraits traits)
        {
            Name = name;
            JsonName = jsonName;
            Order = order;
            Traits = traits;
        }

        /// <inheritdoc />
        public bool Equals(WJsonMember other)
        {
            return string.Equals(Name, other.Name, StringComparison.Ordinal)
                && string.Equals(JsonName, other.JsonName, StringComparison.Ordinal)
                && Order == other.Order
                && Traits == other.Traits;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is WJsonMember other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
        }

        internal bool Has(WJsonMemberTraits trait)
        {
            return (Traits & trait) != 0;
        }
    }
}
