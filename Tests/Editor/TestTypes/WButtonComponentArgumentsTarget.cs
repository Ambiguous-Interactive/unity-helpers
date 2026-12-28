// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    public sealed class WButtonComponentArgumentsTarget : ScriptableObject
    {
        [WButton]
        public void ReceiveVector2(Vector2 value, Vector2[] values) { }

        [WButton]
        public void ReceiveVector3(Vector3 value, Vector3[] values) { }

        [WButton]
        public void ReceiveVector4(Vector4 value, Vector4[] values) { }

        [WButton]
        public void ReceiveVector2Int(Vector2Int value, Vector2Int[] values) { }

        [WButton]
        public void ReceiveVector3Int(Vector3Int value, Vector3Int[] values) { }

        [WButton]
        public void ReceiveQuaternion(Quaternion value, Quaternion[] values) { }

        [WButton]
        public void ReceiveRect(Rect value, Rect[] values) { }

        [WButton]
        public void ReceiveBounds(Bounds value, Bounds[] values) { }

        [WButton]
        public void ReceiveRectInt(RectInt value, RectInt[] values) { }

        [WButton]
        public void ReceiveBoundsInt(BoundsInt value, BoundsInt[] values) { }

        [WButton]
        public void ReceiveOneRectInt(RectInt value) { }

        [WButton]
        public void ReceiveOneBoundsInt(BoundsInt value) { }

        [WButton]
        public void ReceiveNullable(Vector3? value) { }
    }
}
