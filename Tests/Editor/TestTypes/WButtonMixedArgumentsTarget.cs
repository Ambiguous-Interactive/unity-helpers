// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    public sealed class WButtonMixedArgumentsTarget : ScriptableObject
    {
        [NonSerialized]
        public object[] receivedArguments;

        [WButton]
        public void ReceiveMixed(int? amount, List<int> draft, string[] names)
        {
            receivedArguments = new object[] { amount, draft, names };
        }

        [WButton]
        public void ReceiveFlags(bool untouched, bool flag)
        {
            receivedArguments = new object[] { untouched, flag };
        }

        [WButton]
        public void ReceiveAmount(int? amount)
        {
            receivedArguments = new object[] { amount };
        }

        [WButton]
        public void ReceiveDraft(List<int> draft)
        {
            receivedArguments = new object[] { draft };
        }

        [WButton]
        public void ReceiveNames(string[] names)
        {
            receivedArguments = new object[] { names };
        }

        [WButton]
        public void ReceiveSwitches(bool[] switches)
        {
            receivedArguments = new object[] { switches };
        }

        [WButton]
        public void ReceiveCount(uint? count = 5)
        {
            receivedArguments = new object[] { count };
        }

        [WButton]
        public void ReceiveEdited(WButtonEditedValue? value)
        {
            receivedArguments = new object[] { value };
        }

        [WButton]
        public void ReceiveObjects(object[] values)
        {
            receivedArguments = new object[] { values };
        }
    }
}
