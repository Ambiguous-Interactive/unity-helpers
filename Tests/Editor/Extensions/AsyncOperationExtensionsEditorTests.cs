// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
#if UNITY_EDITOR
    using System.Collections;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class AsyncOperationExtensionsEditorTests : CommonTestBase
    {
        [UnityTest]
        public IEnumerator IEnumeratorAsTaskOnlyStepsTheEnumeratorInEditMode(
            [Values(false, true)] bool useValueTask
        )
        {
            int steps = 0;
            bool nestedRan = false;
            IEnumerator Nested()
            {
                nestedRan = true;
                yield break;
            }

            IEnumerator Steps()
            {
                ++steps;
                yield return Nested();
                ++steps;
                yield return new WaitForSeconds(60f);
                ++steps;
                yield return new WaitForSecondsRealtime(60f);
                ++steps;
            }

            Task task = useValueTask ? Steps().AsValueTask().AsTask() : Steps().AsTask();
            double started = Time.realtimeSinceStartupAsDouble;
            while (!task.IsCompleted && Time.realtimeSinceStartupAsDouble - started < 10)
            {
                yield return null;
            }

            Assert.IsTrue(task.IsCompleted, "The task did not finish in 10 seconds.");
            task.GetAwaiter().GetResult();
            Assert.AreEqual(4, steps);
            Assert.IsFalse(nestedRan);
        }
    }
#endif
}
