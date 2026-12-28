// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using UnityEngine;

    // Its text is read while its field is drawn, so this counts as an edit of that field.
    public struct WButtonEditedValue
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
    }
}
