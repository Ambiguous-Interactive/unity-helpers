// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_5_3_OR_NEWER
    using System;
    using NUnit.Framework;
    using NUnit.Framework.Interfaces;
    using NUnit.Framework.Internal;
    using NUnit.Framework.Internal.Commands;
    using UnityEngine.Rendering;
    using WallstopStudios.UnityHelpers.TestSupport;

    public sealed class GraphicsDeviceTests
    {
        [TestCase(
            false,
            RunState.Ignored,
            TestStatus.Skipped,
            typeof(IgnoreException),
            TestName = "MissingDevice.Default.Ignores"
        )]
        [TestCase(
            true,
            RunState.NotRunnable,
            TestStatus.Failed,
            typeof(AssertionException),
            TestName = "MissingDevice.Required.Fails"
        )]
        public void MissingDeviceReportsTheSameReasonAtDiscoveryAndInABranch(
            bool required,
            RunState expectedState,
            TestStatus expectedStatus,
            Type signal
        )
        {
            TestSuite test = new("Render");
            RunState state = GraphicsDevice.GetRunState(GraphicsDeviceType.Null, required);
            RequiresGraphicsDeviceAttribute.ApplyRequirement(test, state);
            Assert.AreEqual(expectedState, test.RunState);
            CollectionAssert.Contains(test.Properties[PropertyNames.Category], "GraphicsDevice");

            TestExecutionContext context = new()
            {
                CurrentTest = test,
                CurrentResult = test.MakeTestResult(),
            };
            TestResult result = new SkipCommand(test).Execute(context);
            Assert.AreEqual(expectedStatus, result.ResultState.Status);
            StringAssert.Contains("GraphicsDeviceType.Null", result.Message);
            StringAssert.Contains("-nographics", result.Message);
            Assert.AreEqual(
                required,
                result.Message.Contains("-requireGraphicsDevice", StringComparison.Ordinal)
            );

            Exception failure = Assert.Throws(signal, () => GraphicsDevice.Enforce(state));
            Assert.AreEqual(result.Message, failure.Message);
        }

        [TestCase(
            GraphicsDeviceType.Vulkan,
            false,
            RunState.Runnable,
            TestName = "Device.Vulkan.Runs"
        )]
        [TestCase(
            GraphicsDeviceType.Direct3D11,
            true,
            RunState.Runnable,
            TestName = "Device.Direct3D11.StrictRuns"
        )]
        [TestCase(
            GraphicsDeviceType.OpenGLES3,
            true,
            RunState.Explicit,
            TestName = "Device.OpenGLES3.StaysExplicit"
        )]
        public void DeviceKeepsRunStateAndAddsTheCategoryOnce(
            GraphicsDeviceType device,
            bool required,
            RunState original
        )
        {
            TestSuite test = new("Render") { RunState = original };
            test.Properties.Add(PropertyNames.Category, "Existing");
            RunState state = GraphicsDevice.GetRunState(device, required);
            RequiresGraphicsDeviceAttribute.ApplyRequirement(test, state);
            RequiresGraphicsDeviceAttribute.ApplyRequirement(test, state);
            Assert.AreEqual(original, test.RunState);
            Assert.IsFalse(test.Properties.ContainsKey(PropertyNames.SkipReason));
            CollectionAssert.AreEqual(
                new[] { "Existing", "GraphicsDevice" },
                test.Properties[PropertyNames.Category]
            );
            GraphicsDevice.Enforce(state);
        }

        [Test]
        public void ExistingDiscoveryFailureRemainsUntouched()
        {
            TestSuite test = new("Invalid") { RunState = RunState.NotRunnable };
            test.Properties.Set(PropertyNames.SkipReason, "Invalid signature");
            IApplyToTest attribute = new RequiresGraphicsDeviceAttribute();
            attribute.ApplyToTest(test);
            Assert.AreEqual(RunState.NotRunnable, test.RunState);
            Assert.AreEqual("Invalid signature", test.Properties.Get(PropertyNames.SkipReason));
            Assert.IsFalse(test.Properties.ContainsKey(PropertyNames.Category));
        }

        [TestCase(
            RunState.Ignored,
            RunState.NotRunnable,
            TestName = "Ignored.Required.KeepsReason"
        )]
        [TestCase(RunState.Ignored, RunState.Ignored, TestName = "Ignored.Missing.KeepsReason")]
        [TestCase(
            RunState.Skipped,
            RunState.NotRunnable,
            TestName = "Skipped.Required.KeepsReason"
        )]
        [TestCase(RunState.Skipped, RunState.Ignored, TestName = "Skipped.Missing.KeepsReason")]
        public void ExistingExclusionsKeepTheirStateAndReason(RunState original, RunState state)
        {
            TestSuite test = new("Render") { RunState = original };
            test.Properties.Set(PropertyNames.SkipReason, "Original reason");
            RequiresGraphicsDeviceAttribute.ApplyRequirement(test, state);
            Assert.AreEqual(original, test.RunState);
            Assert.AreEqual("Original reason", test.Properties.Get(PropertyNames.SkipReason));
            CollectionAssert.Contains(test.Properties[PropertyNames.Category], "GraphicsDevice");
        }

        [TestCase(false, RunState.Ignored, TestName = "Explicit.Missing.Ignores")]
        [TestCase(true, RunState.NotRunnable, TestName = "Explicit.Required.Fails")]
        public void ExplicitSelectionCannotBypassTheDeviceCheck(bool required, RunState expected)
        {
            TestSuite test = new("Render") { RunState = RunState.Explicit };
            RequiresGraphicsDeviceAttribute.ApplyRequirement(
                test,
                GraphicsDevice.GetRunState(GraphicsDeviceType.Null, required)
            );
            Assert.AreEqual(expected, test.RunState);
        }

        [TestCase("-requireGraphicsDevice", true, TestName = "Switch.Exact.Required")]
        [TestCase("-RequireGraphicsDevice", false, TestName = "Switch.Case.Optional")]
        [TestCase("--requireGraphicsDevice", false, TestName = "Switch.DoubleDash.Optional")]
        [TestCase("-requireGraphicsDevice=true", false, TestName = "Switch.Assignment.Optional")]
        [TestCase("-requireGraphicsDevice ", false, TestName = "Switch.TrailingSpace.Optional")]
        [TestCase(" -requireGraphicsDevice", false, TestName = "Switch.LeadingSpace.Optional")]
        [TestCase("-nographics", false, TestName = "Switch.NoGraphics.Optional")]
        [TestCase(null, false, TestName = "Switch.NullArgument.Optional")]
        public void OnlyTheExactStandaloneSwitchRequiresADevice(string argument, bool expected)
        {
            string[] arguments = { "Unity", "-batchmode", argument, "-runTests" };
            Assert.AreEqual(expected, GraphicsDevice.HasRequiredSwitch(arguments));
        }

        [Test]
        public void MissingArgumentsAreOptionalAndRepeatingTheSwitchStillRequiresADevice()
        {
            Assert.IsFalse(GraphicsDevice.HasRequiredSwitch(null));
            Assert.IsFalse(GraphicsDevice.HasRequiredSwitch(Array.Empty<string>()));
            Assert.IsTrue(
                GraphicsDevice.HasRequiredSwitch(
                    new[] { "-requireGraphicsDevice", "-requireGraphicsDevice" }
                )
            );
        }
    }
#endif
}
