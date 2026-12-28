// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using UnityEngine;

    // Its text is read while its field is drawn, so this counts as an edit of that field.
    public struct WButtonEditedValue : IEquatable<WButtonEditedValue>
    {
        public int Amount
        {
            get
            {
                GUI.changed = true;
                return 7;
            }
            set { }
        }

        public bool Equals(WButtonEditedValue other)
        {
            return true;
        }

        public override bool Equals(object obj)
        {
            return obj is WButtonEditedValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            return 0;
        }
    }
}
