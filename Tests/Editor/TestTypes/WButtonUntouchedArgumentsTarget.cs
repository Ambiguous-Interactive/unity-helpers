// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    public sealed class WButtonUntouchedArgumentsTarget : ScriptableObject
    {
        [NonSerialized]
        public int calls;

        [NonSerialized]
        public object received;

        [WButton]
        public void ReceiveInt(int value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveBool(bool value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveFloat(float value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveDay(DayOfWeek value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveVector(Vector3 value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveColor(Color value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveRotation(Quaternion value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveGuid(Guid value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceivePoint(Point value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveNullable(int? value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveCurve(AnimationCurve value)
        {
            Receive(value?.Evaluate(0.5f));
        }

        [WButton]
        public void ReceiveDefaultVector(Vector3 value = default)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveDefaultPoint(Point value = default)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveOptionalCurve(AnimationCurve value = null)
        {
            Receive(value);
        }

        private void Receive(object value)
        {
            ++calls;
            received = value;
        }

        public struct Point
        {
            public int x;
        }
    }
}
