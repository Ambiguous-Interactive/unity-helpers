// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

#if UNITY_EDITOR
namespace WallstopStudios.UnityHelpers.Tests.Editor.Utils.WButton
{
    using System.Reflection;
    using UnityEngine;

    internal static class CompositeParameterTestTarget
    {
        internal static void TakesVector2(Vector2 value) { }

        internal static void TakesVector3(Vector3 value) { }

        internal static void TakesVector4(Vector4 value) { }

        internal static void TakesRect(Rect value) { }

        internal static void TakesBounds(Bounds value) { }

        internal static void TakesQuaternion(Quaternion value) { }

        internal static ParameterInfo GetParameterInfo(string methodName)
        {
            MethodInfo method = typeof(CompositeParameterTestTarget).GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
            );
            return method.GetParameters()[0];
        }
    }
}
#endif
