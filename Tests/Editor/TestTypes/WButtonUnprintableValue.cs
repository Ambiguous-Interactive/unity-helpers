// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;

    public struct WButtonUnprintableValue : IEquatable<WButtonUnprintableValue>
    {
        public int amount;

        public bool Equals(WButtonUnprintableValue other)
        {
            return amount == other.amount;
        }

        public override bool Equals(object obj)
        {
            return obj is WButtonUnprintableValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            return amount;
        }

        public override string ToString()
        {
            throw new InvalidOperationException(nameof(ToString));
        }
    }
}
