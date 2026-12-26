// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestDoubles;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class HelpersTests : CommonTestBase
    {
        /*
            No epsilon: this is exactly the test a spatial-tree range query applies, and an epsilon here is what
            let these helpers return points the trees then correctly refused to find.
        */
        private static void AssertWithinRadius(Vector2 center, Vector2 point, float radius)
        {
            Assert.That(
                (point - center).sqrMagnitude,
                Is.LessThanOrEqualTo(radius * radius),
                $"{point} is outside the circle of radius {radius} around {center}."
            );
        }

        private static void AssertWithinRadius(Vector3 center, Vector3 point, float radius)
        {
            Assert.That(
                (point - center).sqrMagnitude,
                Is.LessThanOrEqualTo(radius * radius),
                $"{point} is outside the sphere of radius {radius} around {center}."
            );
        }

        private static IEnumerable<TestCaseData> RandomCircleSampleData()
        {
            yield return new TestCaseData(new[] { double.NaN, double.NaN }).SetName(
                "Circle NaNSamples"
            );
            yield return new TestCaseData(new[] { 1d + double.Epsilon, 0.25d }).SetName(
                "Circle GreaterThanOne"
            );
            yield return new TestCaseData(new[] { -10d, 1d + 1e-6 }).SetName(
                "Circle NegativeAndTooLarge"
            );
        }

        private static IEnumerable<TestCaseData> RandomSphereSampleData()
        {
            yield return new TestCaseData(
                new[] { 1d + double.Epsilon, 1d + double.Epsilon, 0d }
            ).SetName("Sphere ClampPhiAndTheta");
            yield return new TestCaseData(new[] { double.NaN, double.NaN, double.NaN }).SetName(
                "Sphere AllNaN"
            );
            yield return new TestCaseData(new[] { -5d, 0.75d, 1d + double.Epsilon }).SetName(
                "Sphere NegativeRadiusSample"
            );
        }

        private static Coroutine StartByVariant(MonoBehaviour owner, Action action, int variant)
        {
            switch (variant)
            {
                case 0:
                    return owner.StartFunctionAsCoroutine(action, 0f);
                case 1:
                    return owner.StartFunctionAsCoroutine(action, 0f, false, false, null);
                case 2:
                    return owner.StartFunctionAsCoroutine(action, 0f, false, false, null, null);
                case 3:
                    return owner.ExecuteFunctionAfterDelay(action, 0f);
                case 4:
                    return owner.ExecuteFunctionNextFrame(action);
                default:
                    return owner.ExecuteFunctionAfterFrame(action);
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void CoroutineEntrypointsRejectMissingOwners(int variant)
        {
            Assert.Throws<ArgumentNullException>(() =>
                Assert.That(StartByVariant(null, () => { }, variant), Is.Null)
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void CoroutineEntrypointsRejectMissingActions(int variant)
        {
            CoroutineHost host = CreateHost();
            Assert.Throws<ArgumentNullException>(() =>
                Assert.That(StartByVariant(host, null, variant), Is.Null)
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void CoroutineEntrypointsDoNotStartWorkOnInactiveOwners(int variant)
        {
            CoroutineHost host = CreateHost();
            host.gameObject.SetActive(false);
            int calls = 0;
            Assert.That(StartByVariant(host, () => ++calls, variant), Is.Null);
            Assert.That(calls, Is.Zero);
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void CoroutineEntrypointsRejectDestroyedOwners(int variant)
        {
            CoroutineHost host = CreateHost();
            DestroyTrackedObjects();
            Assert.Throws<ArgumentNullException>(() =>
                Assert.That(StartByVariant(host, () => { }, variant), Is.Null)
            );
        }

        [Test]
        public void IsRunningInBatchModeReflectsApplication()
        {
            Assert.AreEqual(Application.isBatchMode, Helpers.IsRunningInBatchMode);
        }

        [Test]
        public void CommandLineArgumentsUseExactNamesAndPreserveRepeatedValues()
        {
            string[] arguments =
            {
                "program",
                "-scene",
                "First",
                "-Scene",
                "WrongCase",
                "-scene",
                "Second",
                "-raw",
                "-literal-value",
                "-dangling",
            };

            Assert.AreEqual("First", Helpers.GetCommandLineArgument(arguments, "-scene"));
            CollectionAssert.AreEqual(
                new[] { "First", "Second" },
                Helpers.GetCommandLineArguments(arguments, "-scene")
            );
            Assert.IsTrue(Helpers.GetCommandLineArgument(arguments, "-missing") == null);
            Assert.AreEqual("-literal-value", Helpers.GetCommandLineArgument(arguments, "-raw"));
            Assert.IsTrue(Helpers.GetCommandLineArgument(arguments, string.Empty) == null);
            Assert.IsEmpty(Helpers.GetCommandLineArguments(null, "-scene"));
        }

        [TestCase(null, TestName = "CommandLine.BlankName.Null")]
        [TestCase("", TestName = "CommandLine.BlankName.Empty")]
        [TestCase(" ", TestName = "CommandLine.BlankName.Space")]
        [TestCase("\t", TestName = "CommandLine.BlankName.Tab")]
        [TestCase("\r\n", TestName = "CommandLine.BlankName.LineBreak")]
        public void CommandLineArgumentsRejectBlankNamesBeforeReadingProcessArguments(string name)
        {
            string[] arguments = { name, "unexpected" };
            Assert.IsTrue(Helpers.GetCommandLineArgument(arguments, name) == null);
            Assert.IsEmpty(Helpers.GetCommandLineArguments(arguments, name));

            Assert.IsTrue(Helpers.GetCommandLineArgument(name) == null);
        }

        [TestCase(" -scene ", " ", TestName = "CommandLine.Literal.PaddedName")]
        [TestCase("-scene", "\t", TestName = "CommandLine.Literal.TabValue")]
        [TestCase("-scene", "", TestName = "CommandLine.Literal.EmptyValue")]
        public void CommandLineArgumentsPreserveExactPaddedNamesAndLiteralValues(
            string name,
            string value
        )
        {
            string[] arguments = { name, value, name, "second" };
            Assert.AreEqual(value, Helpers.GetCommandLineArgument(arguments, name));
            CollectionAssert.AreEqual(
                new[] { value, "second" },
                Helpers.GetCommandLineArguments(arguments, name)
            );
            if (!string.Equals(name, name.Trim(), StringComparison.Ordinal))
            {
                Assert.IsTrue(Helpers.GetCommandLineArgument(arguments, name.Trim()) == null);
            }
        }

        [Test]
        public void CurrentCommandLineArgumentLookupFailsSoftWhenNameIsAbsent()
        {
            Assert.IsTrue(
                Helpers.GetCommandLineArgument("-wallstop-missing-session-279-argument") == null
            );
            Assert.IsTrue(Helpers.GetCommandLineArgument(string.Empty) == null);
        }

        [Test]
        public void IsRunningInContinuousIntegrationRespectsEnvironmentVariables()
        {
            Dictionary<string, string> originalValues = new Dictionary<string, string>();
            foreach (string envVar in Helpers.CiEnvironmentVariables.All)
            {
                originalValues[envVar] = Environment.GetEnvironmentVariable(envVar);
            }

            try
            {
                foreach (string envVar in Helpers.CiEnvironmentVariables.All)
                {
                    Environment.SetEnvironmentVariable(envVar, null);
                }

                Assert.IsFalse(Helpers.IsRunningInContinuousIntegration);

                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.Ci, "true");
                Assert.IsTrue(Helpers.IsRunningInContinuousIntegration);
                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.Ci, null);

                Environment.SetEnvironmentVariable(
                    Helpers.CiEnvironmentVariables.GitHubActions,
                    "1"
                );
                Assert.IsTrue(Helpers.IsRunningInContinuousIntegration);
                Environment.SetEnvironmentVariable(
                    Helpers.CiEnvironmentVariables.GitHubActions,
                    null
                );

                Environment.SetEnvironmentVariable(
                    Helpers.CiEnvironmentVariables.JenkinsUrl,
                    "http://localhost"
                );
                Assert.IsTrue(Helpers.IsRunningInContinuousIntegration);
                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.JenkinsUrl, null);

                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.GitLabCi, "true");
                Assert.IsTrue(Helpers.IsRunningInContinuousIntegration);
                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.GitLabCi, null);
            }
            finally
            {
                foreach (KeyValuePair<string, string> kvp in originalValues)
                {
                    Environment.SetEnvironmentVariable(kvp.Key, kvp.Value);
                }
            }
        }

        [Test]
        public void GetAllSpriteLabelNamesReturnsEmptyWhenBatchOrCi()
        {
            string originalCi = Environment.GetEnvironmentVariable(
                Helpers.CiEnvironmentVariables.Ci
            );
            string[] cached = Helpers.AllSpriteLabels.ToArray();

            try
            {
                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.Ci, "true");
                Helpers.ResetSpriteLabelCache();

                string[] labels = Helpers.GetAllSpriteLabelNames();
                Assert.IsTrue(labels != null);
                Assert.IsEmpty(labels);

                List<string> buffer = new();
                Helpers.GetAllSpriteLabelNames(buffer);
                Assert.IsEmpty(buffer);
            }
            finally
            {
                Environment.SetEnvironmentVariable(Helpers.CiEnvironmentVariables.Ci, originalCi);
                Helpers.SetSpriteLabelCache(cached, alreadySorted: false);
            }
        }

        [Test]
        public void GetAllLayerNamesMatchesUnity()
        {
            string[] layerNames = Helpers.GetAllLayerNames();
            Assert.AreNotEqual(0, layerNames.Length, string.Join(", ", layerNames));
        }

        [Test]
        public void GetAllLayerNamesBufferOverloadMatchesArray()
        {
            List<string> buffer = new() { "placeholder" };
            Helpers.GetAllLayerNames(buffer);
            string[] layerNames = Helpers.GetAllLayerNames();
            Assert.That(buffer, Is.EquivalentTo(layerNames));
        }

        [UnityTest]
        public IEnumerator PredictCurrentTargetReturnsPositionWhenNonPredictive()
        {
            GameObject target = Track(new GameObject("PredictTarget_NonPredictive"));

            target.transform.position = new Vector3(5f, 2f, 0f);
            Vector2 predicted = target.PredictCurrentTarget(
                Vector2.zero,
                10f,
                predictiveFiring: false,
                targetVelocity: Vector2.one
            );

            Assert.AreEqual((Vector2)target.transform.position, predicted);
            yield break;
        }

        [UnityTest]
        public IEnumerator PredictCurrentTargetComputesIntercept()
        {
            GameObject target = Track(new GameObject("PredictTarget_Predictive"));

            Vector2 launch = Vector2.zero;
            target.transform.position = new Vector3(10f, 5f, 0f);
            const float projectileSpeed = 12f;
            Vector2 velocity = new(2f, -1f);

            Vector2 predicted = target.PredictCurrentTarget(
                launch,
                projectileSpeed,
                predictiveFiring: true,
                targetVelocity: velocity
            );

            Vector2 current = target.transform.position;
            float a = velocity.sqrMagnitude - projectileSpeed * projectileSpeed;
            float b =
                2f * (velocity.x * (current.x - launch.x) + velocity.y * (current.y - launch.y));
            float c = (current - launch).sqrMagnitude;
            float disc = b * b - 4f * a * c;
            Assert.GreaterOrEqual(disc, 0f, "Discriminant must be non-negative");
            float sqrt = Mathf.Sqrt(disc);
            float t1 = (-b + sqrt) / (2f * a);
            float t2 = (-b - sqrt) / (2f * a);
            float expectedTime = Mathf.Max(t1, t2);
            Vector2 expected = current + velocity * expectedTime;

            Assert.AreEqual(expected.x, predicted.x, 1e-3f);
            Assert.AreEqual(expected.y, predicted.y, 1e-3f);
            yield break;
        }

        [TestCase(10f, 0f, 8f, 0f, 5f, 10f, 0f, TestName = "Prediction.FasterTargetLeaves")]
        [TestCase(10f, 0f, 5f, 0f, 5f, 10f, 0f, TestName = "Prediction.EqualSpeedLeaves")]
        [TestCase(10f, 0f, -5f, 0f, 5f, 5f, 0f, TestName = "Prediction.EqualSpeedComesCloser")]
        [TestCase(10f, 0f, -10f, 0f, 5f, 3.333333f, 0f, TestName = "Prediction.FirstOfTwoHits")]
        [TestCase(10f, 0f, 0f, 20f, 5f, 10f, 0f, TestName = "Prediction.FasterTargetPasses")]
        [TestCase(0f, 0f, 3f, 4f, 5f, 0f, 0f, TestName = "Prediction.TargetAtLaunch")]
        [TestCase(10f, 0f, 1f, 0f, float.NaN, 10f, 0f, TestName = "Prediction.SpeedIsNaN")]
        public void PredictCurrentTargetAimsAtTheFirstHitOrTheTarget(
            float targetX,
            float targetY,
            float velocityX,
            float velocityY,
            float projectileSpeed,
            float expectedX,
            float expectedY
        )
        {
            GameObject target = Track(new GameObject("PredictTarget"));
            target.transform.position = new Vector3(targetX, targetY, 0f);

            Vector2 predicted = target.PredictCurrentTarget(
                Vector2.zero,
                projectileSpeed,
                predictiveFiring: true,
                new Vector2(velocityX, velocityY)
            );

            Assert.AreEqual(expectedX, predicted.x, 1e-4f);
            Assert.AreEqual(expectedY, predicted.y, 1e-4f);
        }

        [Test]
        public void PredictCurrentTargetMatchesASimulatedShot()
        {
            const double step = 0.002d;
            const double longest = 20d;
            GameObject target = Track(new GameObject("PredictTarget"));
            PcgRandom random = new(1692);
            for (int round = 0; round < 200; ++round)
            {
                Vector2 launch = new(random.NextFloat(-20f, 20f), random.NextFloat(-20f, 20f));
                Vector2 start = new(random.NextFloat(-20f, 20f), random.NextFloat(-20f, 20f));
                Vector2 velocity = new(random.NextFloat(-9f, 9f), random.NextFloat(-9f, 9f));
                float projectileSpeed =
                    round % 4 == 0 ? velocity.magnitude : random.NextFloat(1f, 12f);
                target.transform.position = start;

                Vector2 aim = target.PredictCurrentTarget(
                    launch,
                    projectileSpeed,
                    predictiveFiring: true,
                    velocity
                );

                double hitTime = -1d;
                for (double time = 0d; time < longest && hitTime < 0d; time += step)
                {
                    if (GetTargetDistance(time) <= projectileSpeed * time)
                    {
                        hitTime = time;
                    }
                }

                string context =
                    $"round {round}: {start} moves {velocity}, shot from {launch} at {projectileSpeed}, aim {aim}";
                double aimTime = Vector2.Distance(aim, start) / velocity.magnitude;
                if (0d <= hitTime)
                {
                    Assert.AreEqual(hitTime, aimTime, 2d * step, context);
                }
                else if (aim != start)
                {
                    // A hit after the simulated time, or one that is shorter than a step.
                    double miss = GetTargetDistance(aimTime) - projectileSpeed * aimTime;
                    Assert.AreEqual(0d, miss, 1e-2d + 1e-4d * aimTime, context);
                }

                double GetTargetDistance(double time)
                {
                    double x = (double)start.x + velocity.x * time - launch.x;
                    double y = (double)start.y + velocity.y * time - launch.y;
                    return Math.Sqrt(x * x + y * y);
                }
            }
        }

        [UnityTest]
        public IEnumerator GetComponentReturnsComponentForUnityObjects()
        {
            GameObject go = Track(new GameObject("Helpers_GetComponent", typeof(SpriteRenderer)));

            SpriteRenderer renderer = go.GetComponent<SpriteRenderer>();
            Assert.IsTrue(renderer != null);

            Assert.AreSame(renderer, Helpers.GetComponent<SpriteRenderer>(go));
            Assert.AreSame(renderer, Helpers.GetComponent<SpriteRenderer>(renderer));

            Assert.IsTrue(Helpers.GetComponent<SpriteRenderer>(null) == null);
            Assert.IsTrue(Helpers.GetComponent<SpriteRenderer>(null) == null);
            yield break;
        }

        [UnityTest]
        public IEnumerator GetComponentsReturnsAllComponents()
        {
            GameObject go = Track(
                new GameObject(
                    "Helpers_GetComponents",
                    typeof(SpriteRenderer),
                    typeof(BoxCollider2D)
                )
            );

            Component[] expected = go.GetComponents<Component>();
            Component[] fromGo = Helpers.GetComponents<Component>(go);
            Component[] fromRenderer = Helpers.GetComponents<Component>(
                go.GetComponent<SpriteRenderer>()
            );

            Assert.That(fromGo, Is.EquivalentTo(expected));
            Assert.That(fromRenderer, Is.EquivalentTo(expected));

            List<Component> buffer = new() { null };
            Helpers.GetComponents(go, buffer);
            Assert.That(buffer, Is.EquivalentTo(expected));

            buffer.Add(null);
            Helpers.GetComponents(go.GetComponent<SpriteRenderer>(), buffer);
            Assert.That(buffer, Is.EquivalentTo(expected));
            yield break;
        }

        [Test]
        public void GetComponentsReturnsEmptyArrayForNullTargets()
        {
            Component[] result = Helpers.GetComponents<Component>(null);
            Assert.AreSame(Array.Empty<Component>(), result);
        }

        [UnityTest]
        public IEnumerator GetComponentsReturnsEmptyArrayForNonGameObjects()
        {
            ScriptableObject asset = Track(ScriptableObject.CreateInstance<ScriptableObject>());
            Component[] result = asset.GetComponents<Component>();
            Assert.IsTrue(result != null);
            Assert.IsEmpty(result);
            Assert.AreSame(Array.Empty<Component>(), result);
            yield break;
        }

        [UnityTest]
        public IEnumerator TryGetComponentWrapsUnityImplementation()
        {
            GameObject go = Track(
                new GameObject("Helpers_TryGetComponent", typeof(SpriteRenderer))
            );

            Assert.IsTrue(Helpers.TryGetComponent(go, out SpriteRenderer renderer));
            Assert.IsTrue(renderer != null);

            Assert.IsFalse(Helpers.TryGetComponent<BoxCollider2D>(go, out _));
            Assert.IsFalse(Helpers.TryGetComponent<SpriteRenderer>(null, out _));
            yield break;
        }

        [UnityTest]
        public IEnumerator FindChildGameObjectWithTagFindsFirstMatch()
        {
            GameObject parent = Track(new GameObject("Helpers_FindTagParent"));
            GameObject child = Track(new GameObject("Helpers_FindTagChild"));
            GameObject grandChild = Track(new GameObject("Helpers_FindTagGrandChild"));

            child.transform.SetParent(parent.transform);
            grandChild.transform.SetParent(child.transform);

            grandChild.tag = "Player";

            GameObject foundPlayer = parent.FindChildGameObjectWithTag("Player");
            Assert.AreSame(grandChild, foundPlayer);

            GameObject foundMissingBuiltinTag = parent.FindChildGameObjectWithTag("EditorOnly");
            Assert.IsTrue(foundMissingBuiltinTag == null);

            yield break;
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineInvokesActionRepeatedly()
        {
            CoroutineHost host = CreateHost();

            Coroutine coroutine = host.StartFunctionAsCoroutine(host.Increment, 0.05f);
            yield return null;
            Assert.GreaterOrEqual(host.InvocationCount, 1);

            int recorded = host.InvocationCount;
            yield return new WaitForSeconds(0.1f);
            Assert.Greater(host.InvocationCount, recorded);
            host.StopCoroutine(coroutine);
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineWaitsBeforeFirstInvocationWhenRequested()
        {
            CoroutineHost host = CreateHost();
            host.ResetState();

            /*
                Batchmode frames may exceed short delays; use a larger interval and elapsed-time assertions
                instead of assuming one frame is short.
            */
            const float interval = 0.25f;
            float start = Time.time;
            Coroutine coroutine = host.StartFunctionAsCoroutine(
                host.Increment,
                interval,
                useJitter: false,
                waitBefore: true
            );

            Assert.AreEqual(0, host.InvocationCount, "waitBefore must not invoke synchronously.");

            float timeout = Time.time + interval + 5f;
            while (host.InvocationCount == 0 && Time.time < timeout)
            {
                yield return null;
            }

            Assert.Greater(
                host.InvocationCount,
                0,
                "Invocation never occurred after the waitBefore delay elapsed."
            );
            Assert.GreaterOrEqual(
                Time.time - start,
                interval * 0.5f,
                "waitBefore should delay the first invocation by approximately the interval."
            );

            host.StopCoroutine(coroutine);
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineWaitBeforeHonorsIntervalWithJitterEnabled()
        {
            CoroutineHost host = CreateHost();
            host.ResetState();

            /*
                The required initial interval exceeds slow batchmode frames so the waitBefore
                assertion remains independent of the sampled jitter.
            */
            const float interval = 0.25f;
            float start = Time.time;

            Coroutine coroutine = host.StartFunctionAsCoroutine(
                host.Increment,
                interval,
                useJitter: true,
                waitBefore: true
            );

            try
            {
                Assert.AreEqual(
                    0,
                    host.InvocationCount,
                    "waitBefore must not invoke synchronously with jitter enabled."
                );

                float timeout = Time.time + interval + 5f;
                while (host.InvocationCount == 0 && Time.time < timeout)
                {
                    yield return null;
                }

                Assert.Greater(
                    host.InvocationCount,
                    0,
                    "Invocation never occurred after the waitBefore delay elapsed."
                );
                Assert.GreaterOrEqual(
                    Time.time - start,
                    interval,
                    "waitBefore should delay the first invocation by at least the interval."
                );
            }
            finally
            {
                host.StopCoroutine(coroutine);
            }
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineHandlesZeroIntervalWithJitter()
        {
            CoroutineHost host = CreateHost();
            host.ResetState();

            Coroutine coroutine = host.StartFunctionAsCoroutine(
                host.Increment,
                0f,
                useJitter: true
            );

            try
            {
                yield return null;
                Assert.Greater(
                    host.InvocationCount,
                    0,
                    "Zero interval should still execute at least once per frame."
                );
            }
            finally
            {
                host.StopCoroutine(coroutine);
            }
        }

        [TestCase(float.NaN, 0f)]
        [TestCase(-5f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(0.025f, 0.025f)]
        [TestCase(0.2f, 0.05f)]
        [TestCase(float.PositiveInfinity, 0.05f)]
        public void InitialJitterClampsSampleToInterval(float sample, float expected)
        {
            Assert.AreEqual(expected, Helpers.ClampInitialJitter(sample, 0.05f));
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineNormalizesNonfiniteIntervals()
        {
            CoroutineHost host = CreateHost();
            float[] intervals = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
            foreach (float interval in intervals)
            {
                foreach (bool waitBefore in new[] { false, true })
                {
                    int before = host.InvocationCount;
                    Coroutine coroutine = host.StartFunctionAsCoroutine(
                        host.Increment,
                        interval,
                        useJitter: true,
                        waitBefore: waitBefore
                    );
                    Assert.AreEqual(before + 1, host.InvocationCount);
                    yield return null;
                    yield return null;
                    Assert.Greater(host.InvocationCount, before + 1);
                    host.StopCoroutine(coroutine);
                }
            }
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineHandlesNegativeIntervals()
        {
            CoroutineHost host = CreateHost();

            Coroutine coroutine = host.StartFunctionAsCoroutine(host.Increment, -0.5f);
            yield return null;
            Assert.Greater(host.InvocationCount, 0);
            host.StopCoroutine(coroutine);
        }

        [UnityTest]
        public IEnumerator ExecuteFunctionAfterFrameHandlesMultipleCallbacks()
        {
            CoroutineHost host = CreateHost();
            int executed = 0;

            Coroutine first = host.ExecuteFunctionAfterFrame(() => executed++);
            Coroutine second = host.ExecuteFunctionAfterFrame(() => executed++);

            yield return null;
            yield return null;

            Assert.AreEqual(2, executed);
            host.StopCoroutine(first);
            host.StopCoroutine(second);
        }

        [UnityTest]
        public IEnumerator CoroutineHelpersThrowOnNullActions()
        {
            CoroutineHost host = CreateHost();

            Assert.Throws<ArgumentNullException>(() =>
            {
                Coroutine started = host.StartFunctionAsCoroutine(null, 0.1f);
            });
            Assert.Throws<ArgumentNullException>(() =>
            {
                Coroutine delayed = host.ExecuteFunctionAfterDelay(null, 0.1f);
            });
            Assert.Throws<ArgumentNullException>(() =>
            {
                Coroutine nextFrame = host.ExecuteFunctionNextFrame(null);
            });
            Assert.Throws<ArgumentNullException>(() =>
            {
                Coroutine afterFrame = host.ExecuteFunctionAfterFrame(null);
            });

            yield break;
        }

        [UnityTest]
        public IEnumerator ExecuteFunctionAfterDelayInvokesOnce()
        {
            CoroutineHost host = CreateHost();

            float delay = 0.05f;
            Coroutine coroutine = host.ExecuteFunctionAfterDelay(host.SetFlagTrue, delay);
            Assert.IsFalse(host.Flag);

            yield return new WaitForSeconds(delay + 0.02f);
            Assert.IsTrue(host.Flag);

            host.StopCoroutine(coroutine);
        }

        [UnityTest]
        public IEnumerator ExecuteFunctionNextFrameInvokesOnSubsequentFrame()
        {
            CoroutineHost host = CreateHost();

            Coroutine coroutine = host.ExecuteFunctionNextFrame(host.Increment);
            Assert.AreEqual(0, host.InvocationCount);
            yield return null;
            Assert.AreEqual(1, host.InvocationCount);
            host.StopCoroutine(coroutine);
        }

        [UnityTest]
        public IEnumerator ExecuteFunctionAfterFrameInvokesAfterEndOfFrame()
        {
            CoroutineHost host = CreateHost();

            Coroutine coroutine = host.ExecuteFunctionAfterFrame(host.Increment);
            Assert.AreEqual(0, host.InvocationCount);
            yield return null;
            yield return null;
            Assert.AreEqual(1, host.InvocationCount);
            host.StopCoroutine(coroutine);
        }

        [UnityTest]
        public IEnumerator ExecuteOverTimeRespectsCountAndDuration()
        {
            CoroutineHost host = CreateHost();

            IEnumerator routine = Helpers.ExecuteOverTime(host.Increment, 3, 0.05f, delay: false);
            Coroutine stoppedByHostTeardown = host.StartCoroutine(routine);
            Assert.IsTrue(stoppedByHostTeardown != null);

            float timeout = Time.time + 1f;
            while (host.InvocationCount < 3 && Time.time < timeout)
            {
                yield return null;
            }
            int totalInvocations = host.InvocationCount;

            Assert.IsTrue(
                3 <= totalInvocations,
                $"Expecteed total invocations of at least 3, got {totalInvocations}"
            );
        }

        [UnityTest]
        public IEnumerator StartFunctionAsCoroutineKeepsRunningAfterTheActionThrows()
        {
            // An uncaught callback exception previously stopped recurring work permanently.
            CoroutineHost host = CreateHost();
            GameObject requestedContext = Track(new GameObject("Helpers_JobOwner"));
            RecordingLogHandler recorder = new(Debug.unityLogger.logHandler);
            Debug.unityLogger.logHandler = recorder;
            int requestedContextInvocations = 0;
            int defaultContextInvocations = 0;
            int handledInvocations = 0;
            int throwingHandlerInvocations = 0;
            List<ulong> handledIterations = new();
            List<Object> handledContexts = new();
            List<Exception> handledExceptions = new();
            Coroutine requestedContextCoroutine = null;
            Coroutine defaultContextCoroutine = null;
            Coroutine handledCoroutine = null;
            Coroutine throwingHandlerCoroutine = null;
            try
            {
                requestedContextCoroutine = host.StartFunctionAsCoroutine(
                    () =>
                    {
                        ++requestedContextInvocations;
                        throw new InvalidOperationException("Attributed job failure.");
                    },
                    0.01f,
                    useJitter: false,
                    waitBefore: false,
                    context: requestedContext
                );
                defaultContextCoroutine = host.StartFunctionAsCoroutine(
                    () =>
                    {
                        ++defaultContextInvocations;
                        throw new InvalidOperationException("Default job failure.");
                    },
                    0.01f
                );
                handledCoroutine = host.StartFunctionAsCoroutine(
                    () =>
                    {
                        ++handledInvocations;
                        throw new InvalidOperationException("Handled job failure.");
                    },
                    0.01f,
                    useJitter: false,
                    waitBefore: false,
                    context: requestedContext,
                    exceptionHandler: (iteration, context, exception) =>
                    {
                        handledIterations.Add(iteration);
                        handledContexts.Add(context);
                        handledExceptions.Add(exception);
                    }
                );
                throwingHandlerCoroutine = host.StartFunctionAsCoroutine(
                    () => throw new InvalidOperationException("Throwing-handler job failure."),
                    0.01f,
                    useJitter: false,
                    waitBefore: false,
                    context: requestedContext,
                    exceptionHandler: (_, _, _) =>
                    {
                        ++throwingHandlerInvocations;
                        throw new InvalidOperationException("Handler failure.");
                    }
                );

                float timeout = Time.time + 2f;
                while (
                    (
                        requestedContextInvocations < 3
                        || defaultContextInvocations < 3
                        || handledInvocations < 3
                        || throwingHandlerInvocations < 3
                    )
                    && Time.time < timeout
                )
                {
                    yield return null;
                }

                Assert.GreaterOrEqual(
                    requestedContextInvocations,
                    3,
                    $"The attributed job stopped after {requestedContextInvocations} invocations."
                );
                Assert.GreaterOrEqual(
                    defaultContextInvocations,
                    3,
                    $"The default-context job stopped after {defaultContextInvocations} invocations."
                );
                Assert.GreaterOrEqual(
                    handledInvocations,
                    3,
                    $"The handled job stopped after {handledInvocations} invocations."
                );
                Assert.GreaterOrEqual(
                    throwingHandlerInvocations,
                    3,
                    $"The job with a throwing handler stopped after {throwingHandlerInvocations} handler invocations."
                );
            }
            finally
            {
                if (requestedContextCoroutine != null)
                {
                    host.StopCoroutine(requestedContextCoroutine);
                }

                if (defaultContextCoroutine != null)
                {
                    host.StopCoroutine(defaultContextCoroutine);
                }

                if (handledCoroutine != null)
                {
                    host.StopCoroutine(handledCoroutine);
                }

                if (throwingHandlerCoroutine != null)
                {
                    host.StopCoroutine(throwingHandlerCoroutine);
                }

                Debug.unityLogger.logHandler = recorder.Inner;
            }

            Assert.AreEqual(3, recorder.ErrorContexts.Count);
            Assert.AreSame(requestedContext, recorder.ErrorContexts[0]);
            Assert.AreSame(host, recorder.ErrorContexts[1]);
            Assert.AreSame(requestedContext, recorder.ErrorContexts[2]);
            Assert.GreaterOrEqual(handledIterations.Count, 3);
            CollectionAssert.AreEqual(new ulong[] { 0, 1, 2 }, handledIterations.GetRange(0, 3));
            Assert.AreSame(requestedContext, handledContexts[0]);
            Assert.AreSame(requestedContext, handledContexts[1]);
            Assert.AreSame(requestedContext, handledContexts[2]);
            Assert.IsInstanceOf<InvalidOperationException>(handledExceptions[0]);
            Assert.IsInstanceOf<InvalidOperationException>(handledExceptions[1]);
            Assert.IsInstanceOf<InvalidOperationException>(handledExceptions[2]);
        }

        [UnityTest]
        public IEnumerator ExecuteOverTimeKeepsRunningAfterTheActionThrows()
        {
            CoroutineHost host = CreateHost();
            ExpectError(LogType.Error, "A repeating job threw");

            int invocations = 0;
            IEnumerator routine = Helpers.ExecuteOverTime(
                () =>
                {
                    ++invocations;
                    throw new InvalidOperationException("Spread job failure.");
                },
                3,
                0.05f,
                delay: false
            );
            Coroutine stoppedByHostTeardown = host.StartCoroutine(routine);
            Assert.IsTrue(stoppedByHostTeardown != null);

            float timeout = Time.time + 2f;
            while (invocations < 3 && Time.time < timeout)
            {
                yield return null;
            }

            Assert.AreEqual(
                3,
                invocations,
                "A throwing action must not cancel the remaining scheduled invocations."
            );
        }

        [UnityTest]
        public IEnumerator ExecuteOverTimeDoesNothingWhenCountIsZero()
        {
            CoroutineHost host = CreateHost();
            IEnumerator routine = Helpers.ExecuteOverTime(host.Increment, 0, 0.1f);
            Coroutine stoppedByHostTeardown = host.StartCoroutine(routine);

            yield return new WaitForSeconds(0.2f);
            Assert.AreEqual(0, host.InvocationCount);
        }

        [UnityTest]
        public IEnumerator ExecuteOverTimeInvokesRemainingIterationsAtEnd()
        {
            CoroutineHost host = CreateHost();
            IEnumerator routine = Helpers.ExecuteOverTime(host.Increment, 5, 0.05f, delay: true);
            Coroutine stoppedByHostTeardown = host.StartCoroutine(routine);
            Assert.IsTrue(stoppedByHostTeardown != null);

            float timeout = Time.time + 1f;
            while (host.InvocationCount < 5 && Time.time < timeout)
            {
                yield return null;
            }

            Assert.AreEqual(5, host.InvocationCount);
        }

        [UnityTest]
        public IEnumerator HasEnoughTimePassedTracksElapsedTime()
        {
            float timestamp = Time.time;
            Assert.IsFalse(Helpers.HasEnoughTimePassed(timestamp, 0.05f));
            yield return new WaitForSeconds(0.051f);
            Assert.IsTrue(Helpers.HasEnoughTimePassed(timestamp, 0.05f));
        }

        [Test]
        public void HasEnoughTimePassedCountsAnElapsedTimeEqualToTheDuration()
        {
            float now = Time.time;
            Assert.IsTrue(
                Helpers.HasEnoughTimePassed(now, 0f),
                "A zero duration has passed at its own timestamp; now={0}",
                now
            );
            Assert.IsFalse(
                Helpers.HasEnoughTimePassed(now, float.Epsilon),
                "A positive duration has not passed at its own timestamp; now={0}",
                now
            );
        }

        [UnityTest]
        public IEnumerator ExecuteFunctionAfterDelayDefersANonPositiveDelayToTheNextFrame(
            [Values(0f, -1f)] float delay
        )
        {
            CoroutineHost host = CreateHost();

            Coroutine coroutine = host.ExecuteFunctionAfterDelay(host.Increment, delay);
            Assert.AreEqual(0, host.InvocationCount, "delay={0} ran inside StartCoroutine", delay);
            yield return null;
            Assert.AreEqual(1, host.InvocationCount, "delay={0}", delay);

            host.StopCoroutine(coroutine);
        }

        [Test]
        public void ExecuteOverTimeWithZeroDurationRunsItsFirstActionBeforeTheFirstYield()
        {
            CoroutineHost host = CreateHost();
            IEnumerator routine = Helpers.ExecuteOverTime(host.Increment, 2, 0f);

            Assert.AreEqual(
                0,
                host.InvocationCount,
                "Creating an iterator must not run the action."
            );
            Assert.IsTrue(routine.MoveNext(), "The routine must yield after its first action.");
            Assert.AreEqual(1, host.InvocationCount);
            Assert.IsTrue(routine.MoveNext());
            Assert.AreEqual(2, host.InvocationCount);
            Assert.IsFalse(routine.MoveNext(), "Two actions finish the routine.");
        }

        [UnityTest]
        public IEnumerator ExecuteFunctionAfterDelayRunsAZeroDelayWhileScaledTimeIsFrozen()
        {
            CoroutineHost host = CreateHost();
            float previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            try
            {
                float frozen = Time.time;
                Coroutine coroutine = host.ExecuteFunctionAfterDelay(host.Increment, 0f);
                Assert.AreEqual(0, host.InvocationCount, "The action ran inside StartCoroutine.");

                yield return null;

                Assert.AreEqual(frozen, Time.time, "precondition: scaled time stays frozen");
                Assert.AreEqual(1, host.InvocationCount);
                host.StopCoroutine(coroutine);
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [Test]
        public void OppositeReturnsNegatedVector()
        {
            Vector2 v2 = new(1.5f, -2f);
            Vector3 v3 = new(3f, -4f, 5f);
            Assert.AreEqual(-v2, v2.Opposite());
            Assert.AreEqual(-v3, v3.Opposite());
        }

        [Test]
        public void IterateAreaYieldsAllPositionsWithinBounds()
        {
            BoundsInt bounds = new(0, 0, 0, 2, 2, 2);
            List<Vector3Int> positions = bounds.IterateArea().ToList();
            Assert.AreEqual(bounds.size.x * bounds.size.y * bounds.size.z, positions.Count);
            List<Vector3Int> expected = new();
            foreach (Vector3Int position in bounds.allPositionsWithin)
            {
                expected.Add(position);
            }
            Assert.That(positions, Is.EquivalentTo(expected));
        }

        [Test]
        public void IterateBoundsIncludesPadding()
        {
            BoundsInt bounds = new(0, 0, 0, 1, 1, 1);
            List<Vector3Int> positions = bounds.IterateBounds(1).ToList();
            Assert.IsTrue(positions.Contains(new Vector3Int(-1, 0, 0)));
            Assert.IsTrue(positions.Contains(new Vector3Int(2, 2, 0)));
            Assert.IsTrue(positions.Contains(new Vector3Int(0, 0, 0)));
        }

        [Test]
        public void VectorConversionsAreConsistent()
        {
            Vector3Int v3 = new(1, 2, 3);
            Assert.AreEqual(v3, (1, 2, 3).AsVector3Int());
            Assert.AreEqual(v3, ((uint)1, (uint)2, (uint)3).AsVector3Int());
            Assert.AreEqual(v3, new Vector3(1.4f, 1.6f, 3.2f).AsVector3Int());
            Assert.AreEqual((Vector3)v3, v3.AsVector3());
            Assert.AreEqual(new Vector2(v3.x, v3.y), v3.AsVector2());
            Assert.AreEqual(new Vector2Int(v3.x, v3.y), v3.AsVector2Int());
            Assert.AreEqual(new Vector3Int(1, 2, 0), new Vector2Int(v3.x, v3.y).AsVector3Int());
            Assert.AreEqual(new Vector3(1f, 2f, 3f), ((uint)1, (uint)2, (uint)3).AsVector3());
        }

        [Test]
        public void AsRectConvertsBoundsInt()
        {
            BoundsInt bounds = new(1, 2, 0, 3, 4, 1);
            Rect rect = bounds.AsRect();
            Assert.AreEqual(new Rect(1, 2, 3, 4), rect);
        }

        [Test]
        public void GetRandomPointInCircleUsesProvidedRandom()
        {
            DeterministicRandom random = new(new[] { 0.25, 0.0 });
            Vector2 point = Helpers.GetRandomPointInCircle(new Vector2(1f, 1f), 2f, random);
            Assert.AreEqual(2f, point.x, 1e-4f);
            Assert.AreEqual(1f, point.y, 1e-4f);
        }

        [Test]
        public void GetRandomPointInCircleZeroRadiusReturnsCenter()
        {
            DeterministicRandom random = new(Array.Empty<double>());
            Vector2 center = new(3.5f, -2f);
            Assert.AreEqual(center, Helpers.GetRandomPointInCircle(center, 0f, random));
        }

        [Test]
        public void GetRandomPointInCircleNegativeRadiusUsesAbsolute()
        {
            DeterministicRandom random = new(new[] { 0.25, 0.0 });
            Vector2 center = new(-1f, 0.5f);

            Vector2 result = Helpers.GetRandomPointInCircle(center, -4f, random);

            Assert.AreEqual(center + new Vector2(2f, 0f), result);
        }

        [Test]
        public void GetRandomPointInSphereZeroRadiusReturnsCenter()
        {
            DeterministicRandom random = new(Array.Empty<double>());
            Vector3 center = new(1f, 2f, 3f);
            Assert.AreEqual(center, Helpers.GetRandomPointInSphere(center, 0f, random));
        }

        [Test]
        public void GetRandomPointInSphereNegativeRadiusUsesAbsolute()
        {
            DeterministicRandom random = new(new[] { 0.25, 0.5, 0.125 });
            Vector3 center = new(1f, 2f, 3f);

            Vector3 result = Helpers.GetRandomPointInSphere(center, -3f, random);

            Assert.AreEqual(1f, result.x, 1e-4f);
            Assert.AreEqual(3.5f, result.y, 1e-4f);
            Assert.AreEqual(3f, result.z, 1e-4f);
        }

        [Test]
        public void GetRandomPointInCircleAlwaysWithinRadius()
        {
            const float radius = 3f;
            Vector2 center = new(2f, -1.5f);
            DeterministicRandom random = new(Enumerable.Repeat(0.5, 400).ToArray());

            for (int i = 0; i < 100; ++i)
            {
                Vector2 point = Helpers.GetRandomPointInCircle(center, radius, random);
                AssertWithinRadius(center, point, radius);
            }
        }

        [Test]
        public void GetRandomPointInSphereAlwaysWithinRadius()
        {
            const float radius = 4f;
            Vector3 center = new(-3f, 0.25f, 5f);
            DeterministicRandom random = new(Enumerable.Repeat(0.75, 600).ToArray());

            for (int i = 0; i < 100; ++i)
            {
                Vector3 point = Helpers.GetRandomPointInSphere(center, radius, random);
                AssertWithinRadius(center, point, radius);
            }
        }

        [TestCaseSource(nameof(RandomCircleSampleData))]
        public void GetRandomPointInCircleHandlesPathologicalSamples(double[] samples)
        {
            EdgeCaseRandom random = new(doubleSequence: samples, doubleFallback: 0.5d);
            Vector2 center = new(1.25f, -3.5f);
            const float radius = 2.5f;
            Vector2 point = Helpers.GetRandomPointInCircle(center, radius, random);
            Assert.IsTrue(float.IsFinite(point.x));
            Assert.IsTrue(float.IsFinite(point.y));
            AssertWithinRadius(center, point, radius);
        }

        [TestCaseSource(nameof(RandomSphereSampleData))]
        public void GetRandomPointInSphereHandlesPathologicalSamples(double[] samples)
        {
            EdgeCaseRandom random = new(doubleSequence: samples, doubleFallback: 0.5d);
            Vector3 center = new(-0.5f, 2.25f, 4f);
            const float radius = 3.75f;
            Vector3 point = Helpers.GetRandomPointInSphere(center, radius, random);
            Assert.IsTrue(float.IsFinite(point.x));
            Assert.IsTrue(float.IsFinite(point.y));
            Assert.IsTrue(float.IsFinite(point.z));
            AssertWithinRadius(center, point, radius);
        }

        // Far from the origin, adding a small offset can round sampled points outside the requested shape.
        [TestCase(0f, 18f)]
        [TestCase(100f, 18f)]
        [TestCase(1_000f, 1f)]
        [TestCase(10_000f, 0.5f)]
        [TestCase(100_000f, 0.1f)]
        [TestCase(1_000_000f, 0.05f)]
        [TestCase(10_000_000f, 0.01f)]
        public void RandomPointsAreWithinRadiusAtLargeCoordinates(float coordinate, float radius)
        {
            IRandom random = new PcgRandom(increment: 20260807UL, state: 987654321UL);
            Vector2 circleCenter = new(coordinate, coordinate);
            Vector3 sphereCenter = new(coordinate, coordinate, coordinate);

            for (int i = 0; i < 2_000; ++i)
            {
                AssertWithinRadius(
                    circleCenter,
                    Helpers.GetRandomPointInCircle(circleCenter, radius, random),
                    radius
                );
                AssertWithinRadius(
                    sphereCenter,
                    Helpers.GetRandomPointInSphere(sphereCenter, radius, random),
                    radius
                );
            }
        }

        [UnityTest]
        public IEnumerator GetPlayerObjectInChildHierarchyFindsTaggedChild()
        {
            GameObject parent = Track(new GameObject("Helpers_PlayerParent"));
            GameObject child = Track(new GameObject("Helpers_PlayerChild"));

            child.transform.SetParent(parent.transform);

            child.tag = "Player";

            GameObject foundPlayerDirect = parent.GetPlayerObjectInChildHierarchy();
            GameObject foundPlayerTag = parent.GetTagObjectInChildHierarchy("Player");

            Assert.AreSame(child, foundPlayerDirect);
            Assert.AreSame(child, foundPlayerTag);

            GameObject foundMissingBuiltinTag = parent.GetTagObjectInChildHierarchy("EditorOnly");
            Assert.IsTrue(foundMissingBuiltinTag == null);

            yield break;
        }

        [UnityTest]
        public IEnumerator UpdateShapeToSpriteCopiesPhysicsShape()
        {
            Texture2D texture = Track(new Texture2D(4, 4));

            texture.SetPixels(Enumerable.Repeat(Color.white, 16).ToArray());
            texture.Apply();

            Sprite sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f),
                    1f
                )
            );
            Vector2[] originalShape = { new(0f, 0f), new(0f, 4f), new(4f, 4f), new(4f, 0f) };
            sprite.OverridePhysicsShape(new List<Vector2[]> { originalShape });

            // Sprite physics points are pivot-relative; read the effective shape back as the oracle.
            List<Vector2> expectedShape = new();
            _ = sprite.GetPhysicsShape(0, expectedShape);

            GameObject go = Track(
                new GameObject(
                    "Helpers_UpdateShape",
                    typeof(SpriteRenderer),
                    typeof(PolygonCollider2D)
                )
            );

            SpriteRenderer renderer = go.GetComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            PolygonCollider2D collider = go.GetComponent<PolygonCollider2D>();

            renderer.UpdateShapeToSprite();
            Assert.AreEqual(1, collider.pathCount);
            Vector2[] result = collider.GetPath(0);
            Assert.That(result, Is.EqualTo(expectedShape));
            yield break;
        }

        [Test]
        public void CrossComputesIntegerCrossProduct()
        {
            Vector3Int a = new(1, 2, 3);
            Vector3Int b = new(-4, 5, -6);
            Vector3 cross = Vector3.Cross(a, b);
            Vector3Int result = a.Cross(b);
            Assert.AreEqual(Mathf.RoundToInt(cross.x), result.x);
            Assert.AreEqual(Mathf.RoundToInt(cross.y), result.y);
            Assert.AreEqual(Mathf.RoundToInt(cross.z), result.z);
        }

        [UnityTest]
        public IEnumerator TryGetClosestParentWithComponentIncludingSelfFindsNearestMatch()
        {
            GameObject root = Track(new GameObject("Helpers_ParentRoot"));
            GameObject middle = Track(
                new GameObject("Helpers_ParentMiddle", typeof(CopyProbeComponent))
            );
            GameObject leaf = Track(new GameObject("Helpers_ParentLeaf"));

            middle.transform.SetParent(root.transform);
            leaf.transform.SetParent(middle.transform);

            Assert.AreSame(
                middle,
                leaf.TryGetClosestParentWithComponentIncludingSelf<CopyProbeComponent>()
            );

            Assert.IsTrue(
                root.TryGetClosestParentWithComponentIncludingSelf<CopyProbeComponent>() == null
            );
            yield break;
        }

        [UnityTest]
        public IEnumerator NameEqualsIgnoresCloneSuffix()
        {
            GameObject original = Track(new GameObject("Helpers_NameEquals"));
            GameObject clone = Track(Object.Instantiate(original));

            Assert.IsTrue(Helpers.NameEquals(original, clone));
            Assert.IsTrue(Helpers.NameEquals(clone, original));

            GameObject other = Track(new GameObject("DifferentName"));

            Assert.IsFalse(Helpers.NameEquals(original, other));
            yield break;
        }

        [UnityTest]
        public IEnumerator NameEqualsTrimsWhitespaceAndNestedCloneSuffixes()
        {
            GameObject original = Track(new GameObject(" Helper "));
            GameObject doubleClone = Track(Object.Instantiate(original));
            doubleClone.name = $"{original.name}(Clone) (Clone)  ";

            Assert.IsTrue(Helpers.NameEquals(original, doubleClone));

            GameObject renamed = Track(Object.Instantiate(original));
            renamed.name = "Helper( Clone )";
            Assert.IsFalse(Helpers.NameEquals(original, renamed));
            yield break;
        }

        [TestCase("Player", "Player(Clone)", true)]
        [TestCase(" Player ", "Player (Clone)", true)]
        [TestCase("Enemy(Clone)", "Enemy(Clone) (Clone)", true)]
        [TestCase("Boss", "MiniBoss(Clone)", false)]
        public void NameEqualsHandlesCloneVariations(string lhsName, string rhsName, bool expected)
        {
            GameObject lhs = Track(new GameObject(lhsName));
            GameObject rhs = Track(new GameObject(rhsName));
            Assert.AreEqual(expected, Helpers.NameEquals(lhs, rhs));
        }

        [Test]
        public void ChangeColorBrightnessAdjustsChannels()
        {
            Color baseColor = new(0.2f, 0.4f, 0.6f, 1f);
            Color lighter = baseColor.ChangeColorBrightness(0.5f);
            Color darker = baseColor.ChangeColorBrightness(-0.5f);

            Assert.Greater(lighter.r, baseColor.r);
            Assert.Greater(lighter.g, baseColor.g);
            Assert.Greater(lighter.b, baseColor.b);

            Assert.Less(darker.r, baseColor.r);
            Assert.Less(darker.g, baseColor.g);
            Assert.Less(darker.b, baseColor.b);
            Assert.AreEqual(baseColor.a, lighter.a);
            Assert.AreEqual(baseColor.a, darker.a);
        }

        [Test]
        public void ChangeColorBrightnessLeavesColorAloneForNotANumberFactor()
        {
            Color baseColor = new(0.2f, 0.4f, 0.6f, 0.75f);

            Color adjusted = baseColor.ChangeColorBrightness(float.NaN);

            Assert.IsFalse(float.IsNaN(adjusted.r));
            Assert.IsFalse(float.IsNaN(adjusted.g));
            Assert.IsFalse(float.IsNaN(adjusted.b));
            Assert.AreEqual(baseColor, adjusted);
        }

        [Test]
        public void ChangeColorBrightnessSaturatesOutOfRangeFactors()
        {
            Color baseColor = new(0.2f, 0.4f, 0.6f, 0.75f);

            Assert.AreEqual(
                baseColor.ChangeColorBrightness(1f),
                baseColor.ChangeColorBrightness(9f)
            );
            Assert.AreEqual(
                baseColor.ChangeColorBrightness(1f),
                baseColor.ChangeColorBrightness(float.PositiveInfinity)
            );
            Assert.AreEqual(
                baseColor.ChangeColorBrightness(-1f),
                baseColor.ChangeColorBrightness(-9f)
            );
            Assert.AreEqual(
                baseColor.ChangeColorBrightness(-1f),
                baseColor.ChangeColorBrightness(float.NegativeInfinity)
            );
            Assert.AreEqual(baseColor.a, baseColor.ChangeColorBrightness(9f).a);
        }

        [UnityTest]
        public IEnumerator AwakeObjectInvokesAwakeOnComponents()
        {
            GameObject go = Track(new GameObject("Helpers_Awake", typeof(AwakeProbe)));

            AwakeProbe probe = go.GetComponent<AwakeProbe>();
            probe.ResetCount();
            go.AwakeObject();
            Assert.AreEqual(1, probe.InvocationCount);
            yield break;
        }

        [Test]
        public void GetAngleWithSpeedRotatesTowardsTarget()
        {
            // Headless players may report zero deltaTime indefinitely; use the explicit time-step overload.
            const float deltaTime = 1f / 60f;
            Vector2 current = Vector2.right;
            Vector2 target = Vector2.up;
            Vector2 rotated = Helpers.GetAngleWithSpeed(target, current, 180f, deltaTime);
            Assert.Greater(rotated.y, current.y);
            Assert.Less(rotated.x, current.x);
        }

        [Test]
        public void Extend2DUpdatesBoundsExtents()
        {
            BoundsInt bounds = new(0, 0, 0, 1, 1, 1);
            FastVector3Int position = new(2, -1, 0);
            Helpers.Extend2D(ref bounds, position);
            Assert.AreEqual(0, bounds.xMin);
            Assert.AreEqual(2, bounds.xMax);
            Assert.AreEqual(-1, bounds.yMin);
            Assert.AreEqual(1, bounds.yMax);
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(3, false)]
        [TestCase(0, true)]
        [TestCase(1, true)]
        [TestCase(3, true)]
        public void WeightedShuffleBagSamplingFailurePreservesTheCycle(
            int consumed,
            bool foreignFailure
        )
        {
            WeightedShuffleBag<int> bag = new();
            int configured = consumed == 1 ? 4 : 3;
            Assert.IsTrue(bag.TryAdd(10, configured));
            PcgRandom good = new(123);
            for (int index = 0; index < consumed; ++index)
            {
                Assert.IsTrue(bag.TryNext(good, out _));
            }
            List<int> before = new();
            Assert.IsTrue(bag.TryCopyRemainingTicketsTo(before));
            IRandom refusing = foreignFailure
                ? new EdgeCaseRandom()
                : new DeterministicRandom(Array.Empty<double>());

            Assert.IsFalse(bag.TryNext(refusing, out int item));

            Assert.AreEqual(default(int), item);
            Assert.AreEqual(before.Count, bag.RemainingCount);
            Assert.AreEqual(configured, bag.Count);
            List<int> after = new();
            Assert.IsTrue(bag.TryCopyRemainingTicketsTo(after));
            CollectionAssert.AreEqual(before, after);
            Assert.IsTrue(bag.TryNext(good, out _));
            Assert.AreEqual(
                (before.Count == 0 ? configured : before.Count) - 1,
                bag.RemainingCount
            );
        }

        [TestCase(-1)]
        [TestCase(int.MinValue)]
        [TestCase(3)]
        [TestCase(int.MaxValue)]
        public void WeightedShuffleBagRefusesAnInvalidForeignIndex(int returnedIndex)
        {
            WeightedShuffleBag<int> bag = new();
            Assert.IsTrue(bag.TryAdd(10, 3));
            int observedBound = -1;
            EdgeCaseRandom source = new(boundedIntSampler: bound =>
            {
                observedBound = bound;
                return returnedIndex;
            });

            Assert.IsFalse(bag.TryNext(source, out int item));

            Assert.AreEqual(3, observedBound);
            Assert.AreEqual(default(int), item);
            Assert.AreEqual(3, bag.RemainingCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WeightedShuffleBagRefusesCountChangesDuringSampling(bool clear)
        {
            WeightedShuffleBag<int> bag = new();
            Assert.IsTrue(bag.TryAdd(10, 3));
            Assert.IsTrue(bag.TryNext(new PcgRandom(123), out _));
            EdgeCaseRandom source = new(boundedIntSampler: bound =>
            {
                if (clear)
                {
                    bag.Clear();
                }
                else
                {
                    bag.Reset();
                }
                return 0;
            });

            Assert.IsFalse(bag.TryNext(source, out int item));

            Assert.AreEqual(default(int), item);
            Assert.AreEqual(clear ? 0 : 3, bag.RemainingCount);
        }

        private CoroutineHost CreateHost()
        {
            GameObject go = Track(new GameObject("Helpers_CoroutineHost", typeof(CoroutineHost)));
            return go.GetComponent<CoroutineHost>();
        }

        private sealed class RecordingLogHandler : ILogHandler
        {
            internal ILogHandler Inner { get; }

            internal List<Object> ErrorContexts { get; } = new();

            internal RecordingLogHandler(ILogHandler inner)
            {
                Inner = inner;
            }

            public void LogException(Exception exception, Object context)
            {
                Inner.LogException(exception, context);
            }

            public void LogFormat(
                LogType logType,
                Object context,
                string format,
                params object[] args
            )
            {
                if (logType == LogType.Error)
                {
                    ErrorContexts.Add(context);
                    return;
                }

                Inner.LogFormat(logType, context, format, args);
            }
        }
    }

    /// <summary>
    /// A test double for <see cref="AbstractRandom"/>, and never serialized.
    /// </summary>
    /// <remarks>
    /// <c>AbstractRandom</c>'s formatter ends in a guard refusing any runtime type it does not
    /// declare, so an undeclared subclass throws on the first save. This one never reaches
    /// the serializer, and <c>[WProtoNotSerialized]</c> is where that decision is recorded
    /// rather than inferred from the absence of an attribute
    /// (<see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/613">#613</see>).
    /// </remarks>
    [WProtoNotSerialized]
    internal sealed class DeterministicRandom : AbstractRandom
    {
        public override RandomState InternalState => new(0);

        private readonly Queue<double> _doubles;

        public DeterministicRandom(IEnumerable<double> doubles)
        {
            _doubles = new Queue<double>(doubles ?? Array.Empty<double>());
        }

        public override IRandom Copy()
        {
            return new DeterministicRandom(_doubles.ToArray());
        }

        public override uint NextUint()
        {
            return (uint)(NextDouble() * uint.MaxValue);
        }

        public override double NextDouble()
        {
            return _doubles.TryDequeue(out double value) ? value : 0d;
        }

        public override void NextBytes(byte[] buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentException(nameof(buffer));
            }

            for (int i = 0; i < buffer.Length; ++i)
            {
                buffer[i] = (byte)(NextDouble() * byte.MaxValue);
            }
        }
    }
}
