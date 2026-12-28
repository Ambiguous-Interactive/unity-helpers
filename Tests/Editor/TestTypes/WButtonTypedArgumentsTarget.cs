// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    public sealed class WButtonTypedArgumentsTarget : ScriptableObject
    {
        [NonSerialized]
        public int calls;

        [NonSerialized]
        public object received;

        [WButton]
        public void ReceiveUint(uint value = 5)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveByte(byte value = 5)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveDecimal(decimal value = 1.5m)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveGuid(Guid value)
        {
            Receive(value.ToString());
        }

        [WButton]
        public void ReceiveMask(LayerMask value)
        {
            Receive(value.value);
        }

        [WButton]
        public void ReceiveRange(RangeInt value)
        {
            Receive(value.start);
        }

        [WButton]
        public void ReceiveNullable(uint? value = 5)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveNullableRange(RangeInt? value)
        {
            Receive(value?.start);
        }

        [WButton]
        public void ReceiveDay(DayOfWeek value = DayOfWeek.Friday)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveList(List<int> value)
        {
            Receive(value?.ToArray());
        }

        private void Receive(object value)
        {
            ++calls;
            received = value;
        }
    }
}
