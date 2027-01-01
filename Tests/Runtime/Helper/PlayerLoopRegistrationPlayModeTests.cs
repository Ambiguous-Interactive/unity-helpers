// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading;
    using NUnit.Framework;
    using UnityEngine.LowLevel;
    using UnityEngine.PlayerLoop;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    [TestFixture]
    [Category("Integration")]
    public sealed class PlayerLoopRegistrationPlayModeTests
    {
        private static PlayerLoopSystem.UpdateFunction Find<T>(PlayerLoopSystem system)
        {
            if (system.type == typeof(T))
            {
                return system.updateDelegate;
            }

            if (system.subSystemList != null)
            {
                foreach (PlayerLoopSystem child in system.subSystemList)
                {
                    PlayerLoopSystem.UpdateFunction result = Find<T>(child);
                    if (result != null)
                    {
                        return result;
                    }
                }
            }

            return null;
        }

        [UnityTest]
        public IEnumerator FrameCallbacksRunAroundAnotherOwnerAndStopOnDisposal()
        {
            List<Type> observed = new();
            LoopEntry begin = LoopEntry.Before<TimeUpdate, Begin>(() =>
                observed.Add(typeof(Begin))
            );
            LoopEntry end = LoopEntry.Before<PostLateUpdate.FinishFrameRendering, End>(() =>
                observed.Add(typeof(End))
            );
            LoopEntry observer = LoopEntry.After<Update, Observer>(() =>
                observed.Add(typeof(Observer))
            );
            PlayerLoopRegistration pair = null;
            PlayerLoopRegistration other = null;
            PlayerLoopRegistration refused = null;
            try
            {
                Assert.IsTrue(PlayerLoopRegistration.TryInstall(out pair, begin, end));
                Assert.IsTrue(PlayerLoopRegistration.TryInstall(out other, observer));
                Assert.IsFalse(PlayerLoopRegistration.TryInstall(out refused, begin));
                Assert.IsTrue(refused == null);
                for (int frame = 0; frame < 5; ++frame)
                {
                    yield return null;
                }

                int start = observed.IndexOf(typeof(Begin));
                Assert.IsTrue(0 <= start);
                Assert.IsTrue(start + 5 < observed.Count);
                for (int index = start; index + 2 < observed.Count; index += 3)
                {
                    Assert.AreEqual(typeof(Begin), observed[index]);
                    Assert.AreEqual(typeof(Observer), observed[index + 1]);
                    Assert.AreEqual(typeof(End), observed[index + 2]);
                }

                PlayerLoopSystem.UpdateFunction previous = Find<End>(
                    PlayerLoop.GetCurrentPlayerLoop()
                );
                Assert.IsTrue(previous != null);
                pair.Dispose();
                pair.Dispose();
                observed.Clear();
                previous();
                Assert.IsEmpty(observed);
                yield return null;
                yield return null;

                Assert.IsNotEmpty(observed);
                foreach (Type marker in observed)
                {
                    Assert.AreEqual(typeof(Observer), marker);
                }
            }
            finally
            {
                refused?.Dispose();
                other?.Dispose();
                pair?.Dispose();
            }

            PlayerLoopSystem current = PlayerLoop.GetCurrentPlayerLoop();
            Assert.IsTrue(Find<Begin>(current) == null);
            Assert.IsTrue(Find<End>(current) == null);
            Assert.IsTrue(Find<Observer>(current) == null);
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        [Test]
        public void WorkerCannotInstallCallbacks()
        {
            PlayerLoopRegistration registration = null;
            Exception failure = null;
            bool installed = false;
            LoopEntry request = LoopEntry.Before<Update, Observer>(() => { });
            Thread worker = ProgressJoin.CreateWorker(() =>
            {
                try
                {
                    installed = PlayerLoopRegistration.TryInstall(out registration, request);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            try
            {
                worker.Start();
                Assert.IsTrue(
                    ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(5), out string leak),
                    leak
                );
                Assert.IsTrue(failure == null, failure?.Message);
                Assert.IsFalse(installed);
                Assert.IsTrue(registration == null);
            }
            finally
            {
                registration?.Dispose();
            }
        }
#endif

        private readonly struct Begin { }

        private readonly struct End { }

        private readonly struct Observer { }
    }
}
