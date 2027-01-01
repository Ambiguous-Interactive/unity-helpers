// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine.LowLevel;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [Category("Fast")]
    public sealed class PlayerLoopRegistrationTests
    {
        private static IEnumerable<TestCaseData> InvalidRequests()
        {
            LoopEntry first = LoopEntry.Before<First, Begin>(Tick);
            yield return new TestCaseData((object)null).SetName("Requests.Null");
            yield return new TestCaseData(Array.Empty<LoopEntry>()).SetName("Requests.Empty");
            yield return new TestCaseData(new[] { first, default }).SetName("Requests.Default");
            yield return new TestCaseData(
                new[] { first, LoopEntry.After<Last, End>(null) }
            ).SetName("Requests.NullCallback");
            yield return new TestCaseData(
                new[] { first, LoopEntry.Before<Observer, End>(Tick) }
            ).SetName("Requests.MissingSecondAnchor");
            yield return new TestCaseData(
                new[] { first, LoopEntry.Before<Root, End>(Tick) }
            ).SetName("Requests.RootHasNoSiblings");
            yield return new TestCaseData(
                new[] { first, LoopEntry.After<Last, Begin>(Tick) }
            ).SetName("Requests.DuplicateMarker");
            yield return new TestCaseData(
                new[] { first, LoopEntry.After<Last, First>(Tick) }
            ).SetName("Requests.ExistingMarker");
            yield return new TestCaseData(
                new[] { first, LoopEntry.Before<Last, Root>(Tick) }
            ).SetName("Requests.RootMarker");
        }

        private static void Tick() { }

        private static void Other() { }

        private static PlayerLoopSystem SystemOf<T>(params PlayerLoopSystem[] children)
        {
            return new PlayerLoopSystem { type = typeof(T), subSystemList = children };
        }

        private static PlayerLoopSystem NestedLoop()
        {
            PlayerLoopSystem first = SystemOf<First>();
            first.updateFunction = new IntPtr(123);
            first.loopConditionFunction = new IntPtr(456);
            PlayerLoopSystem last = SystemOf<Last>();
            last.updateDelegate = Tick;
            PlayerLoopSystem phase = SystemOf<Phase>(first, last);
            PlayerLoopSystem untouched = SystemOf<Phase>(SystemOf<Unrelated>());
            return SystemOf<Root>(phase, untouched);
        }

        private static void CheckOrder(PlayerLoopSystem parent, params Type[] expected)
        {
            int count = expected.Length;
            Assert.AreEqual(count, parent.subSystemList.Length);
            for (int index = 0; index < count; ++index)
            {
                Assert.AreEqual(expected[index], parent.subSystemList[index].type);
            }
        }

        private static PlayerLoopRegistration Insert(
            ref PlayerLoopSystem root,
            params LoopEntry[] requests
        )
        {
            Assert.IsTrue(
                PlayerLoopRegistration.TryInsert(
                    ref root,
                    requests,
                    out PlayerLoopRegistration owner
                )
            );
            Assert.IsTrue(owner != null);
            return owner;
        }

        [Test]
        public void NestedOwnersEditOnlyTheirOwnPathsAndKeepNativeFields()
        {
            PlayerLoopSystem root = NestedLoop();
            PlayerLoopSystem original = root;
            int begins = 0;
            int ends = 0;
            int observations = 0;
            PlayerLoopRegistration pair = Insert(
                ref root,
                LoopEntry.Before<First, Begin>(() => ++begins),
                LoopEntry.Before<Last, End>(() => ++ends)
            );
            CheckOrder(root, typeof(Phase), typeof(Phase));
            CheckOrder(
                root.subSystemList[0],
                typeof(Begin),
                typeof(First),
                typeof(End),
                typeof(Last)
            );
            CheckOrder(original.subSystemList[0], typeof(First), typeof(Last));
            Assert.AreNotSame(original.subSystemList, root.subSystemList);
            Assert.AreSame(
                original.subSystemList[1].subSystemList,
                root.subSystemList[1].subSystemList
            );
            PlayerLoopSystem[] pairChildren = root.subSystemList[0].subSystemList;
            pairChildren[0].updateDelegate();
            pairChildren[2].updateDelegate();
            Assert.AreEqual(1, begins);
            Assert.AreEqual(1, ends);

            PlayerLoopRegistration observer = Insert(
                ref root,
                LoopEntry.After<First, Observer>(() => ++observations)
            );
            Assert.IsTrue(pair.Remove(ref root));
            Assert.IsFalse(pair.Remove(ref root));
            CheckOrder(root.subSystemList[0], typeof(First), typeof(Observer), typeof(Last));
            PlayerLoopSystem[] remaining = root.subSystemList[0].subSystemList;
            remaining[1].updateDelegate();
            Assert.AreEqual(1, observations);
            Assert.AreEqual(new IntPtr(123), remaining[0].updateFunction);
            Assert.AreEqual(new IntPtr(456), remaining[0].loopConditionFunction);
            Assert.AreSame(
                original.subSystemList[0].subSystemList[1].updateDelegate,
                remaining[2].updateDelegate
            );
            Assert.AreSame(
                original.subSystemList[1].subSystemList,
                root.subSystemList[1].subSystemList
            );
            Assert.IsTrue(observer.Remove(ref root));
            CheckOrder(root.subSystemList[0], typeof(First), typeof(Last));
        }

        [TestCaseSource(nameof(InvalidRequests))]
        public void InvalidRequestsLeaveEveryArrayIntact(LoopEntry[] requests)
        {
            PlayerLoopSystem root = NestedLoop();
            PlayerLoopSystem[] before = root.subSystemList;
            PlayerLoopSystem[] inner = before[0].subSystemList;
            Assert.IsFalse(
                PlayerLoopRegistration.TryInsert(
                    ref root,
                    requests,
                    out PlayerLoopRegistration owner
                )
            );
            Assert.IsTrue(owner == null);
            Assert.AreSame(before, root.subSystemList);
            Assert.AreSame(inner, root.subSystemList[0].subSystemList);
            CheckOrder(root.subSystemList[0], typeof(First), typeof(Last));
        }

        [Test]
        public void AnAmbiguousSecondAnchorInDifferentBranchesRejectsTheWholeGroup()
        {
            PlayerLoopSystem root = NestedLoop();
            root.subSystemList[1] = SystemOf<Last>();
            PlayerLoopSystem[] before = root.subSystemList;
            LoopEntry[] requests =
            {
                LoopEntry.Before<First, Begin>(Tick),
                LoopEntry.After<Last, End>(Tick),
            };
            Assert.IsFalse(
                PlayerLoopRegistration.TryInsert(
                    ref root,
                    requests,
                    out PlayerLoopRegistration owner
                )
            );
            Assert.IsTrue(owner == null);
            Assert.AreSame(before, root.subSystemList);
            CheckOrder(root.subSystemList[0], typeof(First), typeof(Last));
        }

        [Test]
        public void RequestsOnEachSideKeepTheirOrderAndOwnTheirCallbacks()
        {
            PlayerLoopSystem root = SystemOf<Root>(SystemOf<First>());
            int calls = 0;
            PlayerLoopSystem.UpdateFunction count = () => ++calls;
            LoopEntry[] requests =
            {
                LoopEntry.After<First, End>(count),
                LoopEntry.Before<First, Begin>(count),
                LoopEntry.Before<First, Observer>(count),
                LoopEntry.After<First, Last>(count),
            };
            PlayerLoopRegistration owner = Insert(ref root, requests);
            Array.Clear(requests, 0, requests.Length);
            CheckOrder(
                root,
                typeof(Begin),
                typeof(Observer),
                typeof(First),
                typeof(End),
                typeof(Last)
            );
            PlayerLoopSystem[] children = root.subSystemList;
            Assert.AreNotSame(children[0].updateDelegate.Target, children[1].updateDelegate.Target);
            foreach (PlayerLoopSystem child in children)
            {
                child.updateDelegate?.Invoke();
            }
            Assert.AreEqual(4, calls);
            Assert.IsTrue(owner.Remove(ref root));
            CheckOrder(root, typeof(First));
        }

        [Test]
        public void StaleOwnerCannotRemoveAnIdenticalRegistrationAfterReset()
        {
            PlayerLoopSystem root = NestedLoop();
            LoopEntry[] requests =
            {
                LoopEntry.Before<First, Begin>(Tick),
                LoopEntry.Before<Last, End>(Tick),
            };
            PlayerLoopRegistration stale = Insert(ref root, requests);
            root = NestedLoop();
            PlayerLoopRegistration fresh = Insert(ref root, requests);
            PlayerLoopSystem[] before = root.subSystemList;
            Assert.IsFalse(stale.Remove(ref root));
            Assert.AreSame(before, root.subSystemList);
            CheckOrder(
                root.subSystemList[0],
                typeof(Begin),
                typeof(First),
                typeof(End),
                typeof(Last)
            );
            Assert.IsTrue(fresh.Remove(ref root));
            CheckOrder(root.subSystemList[0], typeof(First), typeof(Last));
        }

        [Test]
        public void RemovalRequiresBothTheMarkerAndTheOwnedDelegate()
        {
            PlayerLoopSystem root = NestedLoop();
            PlayerLoopRegistration owner = Insert(
                ref root,
                LoopEntry.Before<First, Begin>(Tick),
                LoopEntry.Before<Last, End>(Tick),
                LoopEntry.After<Last, Observer>(Tick)
            );
            PlayerLoopSystem[] children = root.subSystemList[0].subSystemList;
            children[0].updateDelegate = Tick;
            children[2].type = typeof(Unrelated);
            Assert.IsTrue(owner.Remove(ref root));
            CheckOrder(
                root.subSystemList[0],
                typeof(Begin),
                typeof(First),
                typeof(Unrelated),
                typeof(Last)
            );
        }

        [Test]
        public void RemovingAMarkerPreservesSystemsAddedBeneathIt()
        {
            PlayerLoopSystem root = SystemOf<Root>(SystemOf<First>());
            PlayerLoopRegistration owner = Insert(ref root, LoopEntry.Before<First, Begin>(Tick));
            PlayerLoopSystem child = SystemOf<Observer>();
            child.updateDelegate = Other;
            root.subSystemList[0].subSystemList = new[] { child };
            Assert.IsTrue(owner.Remove(ref root));
            CheckOrder(root, typeof(Observer), typeof(First));
            Assert.AreSame(child.updateDelegate, root.subSystemList[0].updateDelegate);
        }

        [Test]
        public void EditingTheLoopCannotInvokeSharedListPoolCallbacks()
        {
            PlayerLoopSystem root = NestedLoop();
            long rents = Buffers<PlayerLoopSystem>.List.GetStatistics().RentCount;
            PlayerLoopRegistration owner = Insert(
                ref root,
                LoopEntry.Before<First, Begin>(Tick),
                LoopEntry.Before<Last, End>(Tick)
            );
            Assert.AreEqual(rents, Buffers<PlayerLoopSystem>.List.GetStatistics().RentCount);
            Assert.IsTrue(owner.Remove(ref root));
            Assert.AreEqual(rents, Buffers<PlayerLoopSystem>.List.GetStatistics().RentCount);
        }

        [Test]
        public void RemovingNestedMarkersPromotesEverySurvivingChildInOrder()
        {
            PlayerLoopSystem root = SystemOf<Root>(SystemOf<First>());
            PlayerLoopRegistration owner = Insert(
                ref root,
                LoopEntry.Before<First, Begin>(Tick),
                LoopEntry.After<First, End>(Tick)
            );
            PlayerLoopSystem begin = root.subSystemList[0];
            PlayerLoopSystem end = root.subSystemList[2];
            end.subSystemList = new[] { SystemOf<Last>(), SystemOf<Observer>() };
            begin.subSystemList = new[] { end, SystemOf<Unrelated>() };
            root.subSystemList = new[] { begin, SystemOf<First>() };
            PlayerLoopSystem previous = root;
            Assert.IsTrue(owner.Remove(ref root));
            CheckOrder(root, typeof(Last), typeof(Observer), typeof(Unrelated), typeof(First));
            CheckOrder(previous, typeof(Begin), typeof(First));
            CheckOrder(previous.subSystemList[0], typeof(End), typeof(Unrelated));
            Assert.IsFalse(owner.Remove(ref root));
        }

        [Test]
        public void EntryEqualityIncludesCallbackAndPlacement()
        {
            LoopEntry request = LoopEntry.Before<First, Begin>(Tick);
            LoopEntry same = LoopEntry.Before<First, Begin>(Tick);
            Assert.IsTrue(request == same);
            Assert.IsTrue(request.Equals((object)same));
            Assert.AreEqual(request.GetHashCode(), same.GetHashCode());
            Assert.IsTrue(request != LoopEntry.Before<First, End>(Tick));
            Assert.IsTrue(request != LoopEntry.Before<Last, Begin>(Tick));
            Assert.IsTrue(request != LoopEntry.After<First, Begin>(Tick));
            Assert.IsTrue(request != LoopEntry.Before<First, Begin>(Other));
            Assert.IsFalse(request.Equals(null));
            Assert.AreEqual(default(LoopEntry), default(LoopEntry));
        }

        private readonly struct Root { }

        private readonly struct Phase { }

        private readonly struct First { }

        private readonly struct Last { }

        private readonly struct Begin { }

        private readonly struct End { }

        private readonly struct Observer { }

        private readonly struct Unrelated { }
    }
}
