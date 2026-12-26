// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;
    using NUnit.Framework;
    using NUnit.Framework.Interfaces;
    using NUnit.Framework.Internal;
    // Unity's NUnit fork takes the context interface. Upstream NUnit takes its concrete type.
#if WALLSTOP_UNITY_HELPERS_TEST_FRAMEWORK && !WALLSTOP_EDITOR_CHECK
    using ExecutionContext = NUnit.Framework.Internal.ITestExecutionContext;
#else
    using ExecutionContext = NUnit.Framework.Internal.TestExecutionContext;
#endif

    /// <summary>Requires a graphics device before NUnit runs a test method or fixture and its setup.</summary>
    /// <remarks>
    /// NUnit ignores the test when Unity reports a null device. Pass <c>-requireGraphicsDevice</c>
    /// to fail the test instead. Apply to the class if one-time setup uses graphics.
    /// </remarks>
    [AttributeUsage(
        AttributeTargets.Class | AttributeTargets.Method,
        AllowMultiple = false,
        Inherited = true
    )]
    public sealed class RequiresGraphicsDeviceAttribute
        : NUnitAttribute,
            IApplyToTest,
            IApplyToContext
    {
        /// <summary>The NUnit category for tests that require a graphics device.</summary>
        public const string Category = nameof(GraphicsDevice);

        internal static void ApplyRequirement(Test test, RunState state)
        {
            if (!test.Properties[PropertyNames.Category].Contains(Category))
            {
                test.Properties.Add(PropertyNames.Category, Category);
            }
            if (state == RunState.Runnable || test.RunState is RunState.Ignored or RunState.Skipped)
            {
                return;
            }

            test.RunState = state;
            test.Properties.Set(
                PropertyNames.SkipReason,
                state == RunState.NotRunnable
                    ? GraphicsDevice.RequiredReason
                    : GraphicsDevice.MissingReason
            );
        }

        /// <summary>Sets the graphics category and checks device availability during discovery.</summary>
        public void ApplyToTest(Test test)
        {
            if (test == null || test.RunState == RunState.NotRunnable)
            {
                return;
            }

            ApplyRequirement(test, GraphicsDevice.State);
        }

        void IApplyToContext.ApplyToContext(ExecutionContext context)
        {
            // Unity can rebuild fixtures and parameterized suites for ordered runs without their discovery state.
            if (context.CurrentTest.IsSuite)
            {
                GraphicsDevice.IgnoreWhenMissing();
            }
        }
    }
#endif
}
