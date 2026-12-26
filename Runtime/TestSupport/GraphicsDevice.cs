// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;
    using System.Security;
    using NUnit.Framework;
    using NUnit.Framework.Interfaces;
    using UnityEngine;
    using UnityEngine.Rendering;

    /// <summary>Guards a branch of a Unity test that needs a graphics device.</summary>
    public static class GraphicsDevice
    {
        internal const string MissingReason =
            "Unity reports GraphicsDeviceType.Null. Remove -nographics and run with a graphics device and a display.";
        internal const string RequiredReason = RequiredSwitch + " was specified. " + MissingReason;

        private const string RequiredSwitch = "-requireGraphicsDevice";

        internal static RunState State => GetRunState(SystemInfo.graphicsDeviceType, Required);

        private static bool Required { get; } = ReadRequirement();

        /// <summary>Ignores this test if Unity has no graphics device, or fails it with <c>-requireGraphicsDevice</c>.</summary>
        /// <remarks>
        /// Call before the first graphics operation. Use <see cref="RequiresGraphicsDeviceAttribute"/>
        /// on a method or fixture to protect setup as well.
        /// </remarks>
        public static void IgnoreWhenMissing()
        {
            Enforce(State);
        }

        internal static RunState GetRunState(GraphicsDeviceType device, bool required)
        {
            if (device != GraphicsDeviceType.Null)
            {
                return RunState.Runnable;
            }
            return required ? RunState.NotRunnable : RunState.Ignored;
        }

        internal static void Enforce(RunState state)
        {
            if (state == RunState.NotRunnable)
            {
                Assert.Fail(RequiredReason);
            }
            else if (state == RunState.Ignored)
            {
                Assert.Ignore(MissingReason);
            }
        }

        internal static bool HasRequiredSwitch(string[] arguments)
        {
            if (arguments == null)
            {
                return false;
            }

            foreach (string argument in arguments)
            {
                if (string.Equals(argument, RequiredSwitch, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool ReadRequirement()
        {
            try
            {
                return HasRequiredSwitch(Environment.GetCommandLineArgs());
            }
            catch (Exception exception)
                when (exception
                        is NotSupportedException
                            or NotImplementedException
                            or SecurityException
                )
            {
                return false;
            }
        }
    }
#endif
}
