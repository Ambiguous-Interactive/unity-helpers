// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using Core.Helper;
    using UnityEngine;

    // Each clone precedes its own callbacks in the pooled list, even if no component starts.
    internal readonly struct CosmeticGrant : IEquatable<CosmeticGrant>
    {
        internal bool StartsInstance => _entry is GameObject;
        internal GameObject Instance => _entry as GameObject;
        internal CosmeticEffectComponent Component => _entry as CosmeticEffectComponent;

        private readonly UnityEngine.Object _entry;

        internal CosmeticGrant(GameObject instance)
        {
            _entry = instance;
        }

        internal CosmeticGrant(CosmeticEffectComponent component)
        {
            _entry = component;
        }

        // A destroyed component and its replacement still own different cleanup callbacks.
        public bool Equals(CosmeticGrant other)
        {
            return ReferenceEquals(_entry, other._entry);
        }

        public override bool Equals(object obj)
        {
            return obj is CosmeticGrant other && Equals(other);
        }

        public override int GetHashCode()
        {
            return ReferenceIdentityComparer<UnityEngine.Object>.Instance.GetHashCode(_entry);
        }
    }
}
