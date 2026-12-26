// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// One path of a polygon collider, in the form that Unity can save as an element of a list.
    /// </summary>
    [Serializable]
    internal sealed class PolygonColliderPath
    {
        public List<Vector2> points = new();

        public PolygonColliderPath() { }

        public PolygonColliderPath(IEnumerable<Vector2> points)
        {
            this.points.AddRange(points);
        }
    }
}
