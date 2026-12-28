// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.DataStructure;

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
        public void ReceiveSeparator(char value = ',')
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveNullableLetter(char? value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveCircle(Circle value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveLoot(WButtonLootValue value)
        {
            Receive(value.Items);
        }

        [WButton]
        public void ReceiveBag(WButtonBagValue value)
        {
            Receive(value.amount);
        }

        [WButton]
        public void ReceiveChest(WButtonChestValue value)
        {
            Receive(value.Items);
        }

        [WButton]
        public void ReceivePair(KeyValuePair<int, bool> value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveCode(WButtonCodeValue value)
        {
            Receive(value.number);
        }

        [WButton]
        public void ReceiveCrop(WButtonCropValue value)
        {
            Receive(value.area);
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

        [WButton]
        public void ReceiveDuration(TimeSpan value)
        {
            Receive(value.ToString());
        }

        [WButton]
        public void ReceiveLetter(char value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveBytes(byte[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveUints(uint[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveNullables(uint?[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveGuids(Guid[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveRanges(RangeInt[] value)
        {
            Receive(Array.ConvertAll(value, range => range.start));
        }

        [WButton]
        public void ReceiveNested(int[][] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveObjects(object[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveDisposables(IDisposable[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveCurves(AnimationCurve[] value)
        {
            Receive(Array.ConvertAll(value, curve => curve.Evaluate(0.5f)));
        }

        [WButton]
        public void ReceiveAndEditCurves(AnimationCurve[] value)
        {
            Receive(value[0].length);
            value[0].AddKey(0.5f, 9f);
        }

        [WButton]
        public void ReceiveDates(DateTime[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveLetters(char[] value)
        {
            Receive(value);
        }

        [WButton]
        public void ReceiveUnprintables(WButtonUnprintableValue[] value)
        {
            Receive(Array.ConvertAll(value, unprintable => unprintable.amount));
        }

        private void Receive(object value)
        {
            ++calls;
            received = value;
        }
    }
}
