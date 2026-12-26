// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes.Odin.ShowIf
{
#if UNITY_EDITOR && WALLSTOP_UNITY_HELPERS_ODIN_INSPECTOR
    /// <summary>
    /// Test target that inherits a private conditional field.
    /// </summary>
    internal sealed class OdinShowIfPrivateBaseTarget : OdinShowIfPrivateBase { }
#endif
}
