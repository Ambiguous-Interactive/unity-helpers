// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core.TestTypes
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Utils;

    [ExcludeFromSingletonCreation]
    internal sealed class ValueEqualScriptableSingleton
        : ScriptableObjectSingleton<ValueEqualScriptableSingleton>,
            IEquatable<ValueEqualScriptableSingleton>
    {
        internal int setting;
        internal int comparisons;

        /// <summary>Counts each comparison and checks whether the settings match.</summary>
        public bool Equals(ValueEqualScriptableSingleton other)
        {
            ++comparisons;
            return other != null && setting == other.setting;
        }

        /// <summary>Compares the setting with that of another test singleton.</summary>
        public override bool Equals(object other)
        {
            return Equals(other as ValueEqualScriptableSingleton);
        }

        /// <summary>Uses the setting as the hash code for value equality.</summary>
        public override int GetHashCode()
        {
            return setting;
        }
    }
}
