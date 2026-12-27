// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using UnityEngine;

    // Each clone precedes its own callbacks in the pooled list, even if no component starts.
    internal readonly struct CosmeticGrant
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
    }
}
