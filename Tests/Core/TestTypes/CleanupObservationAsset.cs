// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// The fixture deliberately declares a shape Unity does not serialize.
#pragma warning disable WUH002

namespace WallstopStudios.UnityHelpers.Tests.Core.TestUtils
{
    using System;
    using UnityEngine;

    public sealed class CleanupObservationAsset : ScriptableObject
    {
        public Action Destroyed;

        private void OnDestroy()
        {
            Destroyed?.Invoke();
        }
    }
}
