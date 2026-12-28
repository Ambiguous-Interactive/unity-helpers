// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools.Constraints;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Is = UnityEngine.TestTools.Constraints.Is;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class RestorableGlobalTests : CommonTestBase
    {
        private int _cell;
        private bool _readThrows;
        private bool _writeThrows;
        private int _writesAttempted;

        /*
            Checks each scope before Depth. A slot that was released twice links to itself, and then
            Depth and ReleaseAll never return.
        */
        private static void AssertOnlyHeld<T>(
            RestorableGlobal<T> owner,
            params RestorableGlobal<T>.Scope[] scopes
        )
        {
            foreach (RestorableGlobal<T>.Scope scope in scopes)
            {
                Assert.IsTrue(scope.IsHeld);
            }

            Assert.AreEqual(scopes.Length, owner.Depth);
        }

        [Test]
        public void ABorrowAppliesTheValueAndDisposalRestoresWhatWasThere()
        {
            RestorableGlobal<int> owner = NewOwner(7);

            using (owner.Borrow(11))
            {
                Assert.AreEqual(11, _cell);
                Assert.AreEqual(1, owner.Depth);
            }

            Assert.AreEqual(7, _cell);
            Assert.AreEqual(0, owner.Depth);
        }

        [Test]
        public void NestedBorrowsRestoreInReverseOrder()
        {
            RestorableGlobal<int> owner = NewOwner(1);

            using (owner.Borrow(2))
            {
                using (owner.Borrow(3))
                {
                    Assert.AreEqual(3, _cell);
                }

                Assert.AreEqual(2, _cell);
            }

            Assert.AreEqual(1, _cell);
        }

        [Test]
        public void ReleasingAnOlderBorrowFirstLeavesTheNewerValueApplied()
        {
            RestorableGlobal<int> owner = NewOwner(1);
            RestorableGlobal<int>.Scope older = owner.Borrow(2);
            RestorableGlobal<int>.Scope newer = owner.Borrow(3);

            older.Dispose();
            Assert.AreEqual(
                3,
                _cell,
                "the newer borrow is still live and is still entitled to the value it asked for"
            );

            newer.Dispose();
            Assert.AreEqual(
                1,
                _cell,
                "the released borrow's restore value is inherited, so the last release returns the original"
            );
        }

        [TestCase(0, 1, 2, 3, 4, TestName = "DisposalOrder.Oldest.First")]
        [TestCase(4, 3, 2, 1, 0, TestName = "DisposalOrder.Newest.First")]
        [TestCase(2, 0, 3, 1, 4, TestName = "DisposalOrder.Scrambled")]
        [TestCase(1, 3, 0, 4, 2, TestName = "DisposalOrder.Interleaved")]
        public void AnyDisposalOrderOfDeepNestingEndsAtTheOriginalValue(
            int first,
            int second,
            int third,
            int fourth,
            int fifth
        )
        {
            RestorableGlobal<int> owner = NewOwner(100);
            RestorableGlobal<int>.Scope[] scopes = new RestorableGlobal<int>.Scope[5];
            for (int index = 0; index < scopes.Length; ++index)
            {
                scopes[index] = owner.Borrow(index + 1);
            }

            Assert.AreEqual(5, _cell);
            Assert.AreEqual(5, owner.Depth);

            int[] order = { first, second, third, fourth, fifth };
            foreach (int orderElement in order)
            {
                scopes[orderElement].Dispose();
            }

            Assert.AreEqual(0, owner.Depth);
            Assert.AreEqual(100, _cell);
        }

        [Test]
        public void ADisposedCopyCannotReimposeAStaleValue()
        {
            RestorableGlobal<int> owner = NewOwner(5);
            RestorableGlobal<int>.Scope scope = owner.Borrow(9);
            RestorableGlobal<int>.Scope copy = scope;

            scope.Dispose();
            Assert.AreEqual(5, _cell);

            _cell = 42;
            copy.Dispose();

            Assert.AreEqual(42, _cell, "a copy of a released borrow must change nothing");
        }

        [Test]
        public void DisposingTheSameScopeTwiceReleasesOnce()
        {
            RestorableGlobal<int> owner = NewOwner(5);
            RestorableGlobal<int>.Scope scope = owner.Borrow(9);

            scope.Dispose();
            _cell = 42;
            scope.Dispose();

            Assert.AreEqual(42, _cell);
            Assert.AreEqual(0, owner.Depth);
        }

        [Test]
        public void AStaleCopyCannotReleaseTheBorrowThatReusedItsSlot()
        {
            RestorableGlobal<int> owner = NewOwner(5);
            RestorableGlobal<int>.Scope original = owner.Borrow(9);
            RestorableGlobal<int>.Scope stale = original;
            original.Dispose();

            RestorableGlobal<int>.Scope replacement = owner.Borrow(13);
            stale.Dispose();
            Assert.AreEqual(
                13,
                _cell,
                "the identifier is never reused, so the stale release misses"
            );
            Assert.AreEqual(1, owner.Depth);

            replacement.Dispose();
            Assert.AreEqual(5, _cell);
        }

        [Test]
        public void IsHeldAnswersForEveryCopyAtOnce()
        {
            RestorableGlobal<int> owner = NewOwner(5);
            RestorableGlobal<int>.Scope scope = owner.Borrow(9);
            RestorableGlobal<int>.Scope copy = scope;

            Assert.IsTrue(scope.IsHeld);
            Assert.IsTrue(copy.IsHeld);

            copy.Dispose();

            Assert.IsFalse(scope.IsHeld);
            Assert.IsFalse(copy.IsHeld);
        }

        [Test]
        public void ADefaultScopeIsNotHeldAndDisposesToNothing()
        {
            RestorableGlobal<int>.Scope scope = default;

            Assert.IsFalse(scope.IsHeld);
            Assert.DoesNotThrow(() => scope.Dispose());
            Assert.DoesNotThrow(() => scope.Dispose());
        }

        [Test]
        public void AnExternalWriteBetweenBorrowsIsWhatTheOuterReleaseRestores()
        {
            RestorableGlobal<int> owner = NewOwner(1);
            RestorableGlobal<int>.Scope outer = owner.Borrow(2);
            _cell = 50;
            RestorableGlobal<int>.Scope inner = owner.Borrow(3);

            outer.Dispose();
            Assert.AreEqual(3, _cell);

            inner.Dispose();
            Assert.AreEqual(
                50,
                _cell,
                "the inner borrow captured the external write, so that is what comes back"
            );
        }

        [Test]
        public void ReleaseAllRestoresTheOldestValueAndStrandsEveryScope()
        {
            RestorableGlobal<int> owner = NewOwner(1);
            RestorableGlobal<int>.Scope first = owner.Borrow(2);
            RestorableGlobal<int>.Scope second = owner.Borrow(3);

            owner.ReleaseAll();

            Assert.AreEqual(1, _cell);
            Assert.AreEqual(0, owner.Depth);
            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(second.IsHeld);

            _cell = 77;
            first.Dispose();
            second.Dispose();

            Assert.AreEqual(77, _cell);
        }

        [Test]
        public void ReleaseAllOnAnOwnerWithNoBorrowsChangesNothing()
        {
            RestorableGlobal<int> owner = NewOwner(1);

            Assert.DoesNotThrow(() => owner.ReleaseAll());

            Assert.AreEqual(1, _cell);
            Assert.AreEqual(0, owner.Depth);
        }

        [Test]
        public void AGetterThatThrowsBorrowsNothingAndLeavesTheGlobalAlone()
        {
            RestorableGlobal<int> owner = NewOwner(4);
            _readThrows = true;

            bool borrowed = owner.TryBorrow(9, out RestorableGlobal<int>.Scope scope);

            Assert.IsFalse(borrowed);
            Assert.IsFalse(scope.IsHeld);
            Assert.AreEqual(0, owner.Depth);
            Assert.AreEqual(4, _cell);
            Assert.AreEqual(0, _writesAttempted);
            Assert.DoesNotThrow(() => scope.Dispose());
        }

        [Test]
        public void ASetterThatThrowsWhileBorrowingStillSchedulesTheRestore()
        {
            RestorableGlobal<int> owner = NewOwner(4);
            _writeThrows = true;

            bool borrowed = owner.TryBorrow(9, out RestorableGlobal<int>.Scope scope);

            Assert.IsFalse(borrowed, "the caller is told the value did not take");
            Assert.IsTrue(scope.IsHeld, "the borrow is recorded so the restore still happens");
            Assert.AreEqual(1, owner.Depth);

            _writeThrows = false;
            scope.Dispose();

            Assert.AreEqual(4, _cell);
            Assert.AreEqual(0, owner.Depth);
        }

        [Test]
        public void ASetterThatThrowsWhileReleasingDoesNotThrowFromDispose()
        {
            RestorableGlobal<int> owner = NewOwner(4);
            RestorableGlobal<int>.Scope scope = owner.Borrow(9);
            _writeThrows = true;

            Assert.DoesNotThrow(() => scope.Dispose());
            Assert.AreEqual(0, owner.Depth);
            Assert.IsFalse(scope.IsHeld);
        }

        [TestCase(true, false, TestName = "Delegates.Getter.Null")]
        [TestCase(false, true, TestName = "Delegates.Setter.Null")]
        [TestCase(true, true, TestName = "Delegates.Both.Null")]
        public void AnOwnerMissingADelegateBorrowsNothing(bool readIsNull, bool writeIsNull)
        {
            _cell = 3;
            RestorableGlobal<int> owner = new RestorableGlobal<int>(
                readIsNull ? null : new Func<int>(() => _cell),
                writeIsNull ? null : new Action<int>(value => _cell = value)
            );

            bool borrowed = owner.TryBorrow(9, out RestorableGlobal<int>.Scope scope);

            Assert.IsFalse(borrowed);
            Assert.IsFalse(scope.IsHeld);
            Assert.AreEqual(3, _cell);
            Assert.DoesNotThrow(() => scope.Dispose());
        }

        [Test]
        public void ABorrowOfAReferenceTypeRestoresTheReference()
        {
            string cell = "original";
            RestorableGlobal<string> owner = new RestorableGlobal<string>(
                () => cell,
                value => cell = value
            );

            using (owner.Borrow("borrowed"))
            {
                Assert.AreEqual("borrowed", cell);
            }

            Assert.AreEqual("original", cell);
        }

        [Test]
        public void ABorrowAllocatesNothingOnceTheTableHasWarmed()
        {
            RestorableGlobal<int> owner = NewOwner(0);
            for (int warmUp = 0; warmUp < 16; ++warmUp)
            {
                RestorableGlobal<int>.Scope outer = owner.Borrow(warmUp);
                RestorableGlobal<int>.Scope inner = owner.Borrow(warmUp + 1);
                inner.Dispose();
                outer.Dispose();
            }

            AllocationProbe.IgnoreWhenUnmeasurable();

            Assert.That(
                () =>
                {
                    for (int i = 0; i < AllocationProbe.Iterations; ++i)
                    {
                        using (owner.Borrow(i))
                        {
                            if (_cell != i)
                            {
                                throw new InvalidOperationException("the borrow did not apply");
                            }
                        }
                    }
                },
                Is.Not.AllocatingGCMemory(),
                "the scope is a struct and the slot table is already grown, so a borrow is free"
            );
        }

        [TestCase(false, false, 0, 0, 0, TestName = "CollectionView.Live.DefaultEquality")]
        [TestCase(false, true, 0, 0, 0, TestName = "CollectionView.Live.ContentEquality")]
        [TestCase(true, false, 1, 2, 9, TestName = "CollectionView.Copy.DefaultEquality")]
        [TestCase(true, true, 1, 1, 9, TestName = "CollectionView.Copy.ContentEquality")]
        public void ACollectionNeedsACopyAndAContentComparer(
            bool copies,
            bool comparesContents,
            int expectedNested,
            int expectedOlderFirst,
            int expectedAfterOutsideWrite
        )
        {
            Assert.AreEqual(expectedNested, Run(olderFirst: false, outsideWrite: false));
            Assert.AreEqual(expectedOlderFirst, Run(olderFirst: true, outsideWrite: false));
            Assert.AreEqual(expectedAfterOutsideWrite, Run(olderFirst: true, outsideWrite: true));

            int Run(bool olderFirst, bool outsideWrite)
            {
                int[] storage = { 1 };
                RestorableGlobal<ReadOnlyMemory<int>?> owner = new(
                    () => copies ? (int[])storage.Clone() : storage,
                    value =>
                    {
                        // Clears its storage before it reads the argument, as Unity's Input System does.
                        storage[0] = 0;
                        storage[0] = value.Value.Span[0];
                    },
                    comparesContents ? new SameContents() : null
                );

                RestorableGlobal<ReadOnlyMemory<int>?>.Scope older = owner.Borrow(new[] { 2 });
                if (outsideWrite)
                {
                    storage[0] = 9;
                }

                RestorableGlobal<ReadOnlyMemory<int>?>.Scope newer = owner.Borrow(new[] { 3 });
                Assert.AreEqual(3, storage[0]);
                if (olderFirst)
                {
                    older.Dispose();
                    newer.Dispose();
                }
                else
                {
                    newer.Dispose();
                    older.Dispose();
                }

                Assert.AreEqual(0, owner.Depth);
                return storage[0];
            }
        }

        [Test]
        public void ANullableCollectionKeepsNoFilterApartFromAnEmptyFilter()
        {
            int[] filter = null;
            RestorableGlobal<ReadOnlyMemory<int>?> owner = new(
                () => filter == null ? default(ReadOnlyMemory<int>?) : (int[])filter.Clone(),
                value => filter = value?.ToArray(),
                new SameContents()
            );

            RestorableGlobal<ReadOnlyMemory<int>?>.Scope older = owner.Borrow(new[] { 5 });
            filter = Array.Empty<int>();
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope newer = owner.Borrow(new[] { 6 });
            older.Dispose();
            newer.Dispose();
            Assert.That(filter, Is.Not.Null.And.Empty, "the outside write was an empty filter");

            filter = null;
            using (owner.Borrow(Array.Empty<int>()))
            {
                Assert.That(filter, Is.Not.Null.And.Empty);
            }
            Assert.That(filter, Is.Null, "there was no filter before the borrow");
        }

        [TestCase(false, TestName = "CopyDisposal.Once")]
        [TestCase(true, TestName = "CopyDisposal.EveryComparison")]
        public void AComparerThatDisposesACopyReleasesTheSlotOnce(bool everyComparison)
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope copy = first;
            Action disposeCopy = () =>
            {
                cell.Observe(first, second);
                copy.Dispose();
            };
            if (everyComparison)
            {
                cell.comparer.always = disposeCopy;
            }
            else
            {
                cell.comparer.once = disposeCopy;
            }

            first.Dispose();
            RestorableGlobal<int>.Scope third = cell.owner.Borrow(33);
            RestorableGlobal<int>.Scope fourth = cell.owner.Borrow(44);

            Assert.IsTrue(third.IsHeld, "a slot released twice is handed to two borrows");
            AssertOnlyHeld(cell.owner, second, third, fourth);
            Assert.IsFalse(first.IsHeld);
            Assert.AreEqual(44, cell.value);
            Assert.AreEqual(1, cell.comparer.calls);

            fourth.Dispose();
            third.Dispose();
            second.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(new[] { 11, 22, 33, 44, 33, 22, 7 }, cell.writes);
            cell.AssertObserved(2);
        }

        [TestCase(true, 55, TestName = "Replacement.OutsideWrite")]
        [TestCase(false, 7, TestName = "Replacement.NoOutsideWrite")]
        public void ABorrowThatReplacesTheNewerOneDuringComparisonRestoresWhatItShould(
            bool outsideWrite,
            int expected
        )
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope replacement = default;
            cell.comparer.once = () =>
            {
                cell.Observe(first, second);
                second.Dispose();
                if (outsideWrite)
                {
                    cell.value = 55;
                }

                replacement = cell.owner.Borrow(33);
            };

            first.Dispose();

            AssertOnlyHeld(cell.owner, replacement);
            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(second.IsHeld);

            first.Dispose();
            second.Dispose();
            Assert.AreEqual(33, cell.value);

            replacement.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(new[] { 11, 22, 11, 33, expected }, cell.writes);
            cell.AssertObserved(2);
        }

        [Test]
        public void AReleaseAllDuringComparisonReachesEveryBorrow()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            int valueAfterReleaseAll = 0;
            cell.comparer.once = () =>
            {
                cell.Observe(first, second);
                cell.owner.ReleaseAll();
                valueAfterReleaseAll = cell.value;
            };

            first.Dispose();

            Assert.AreEqual(7, valueAfterReleaseAll);
            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(second.IsHeld);
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(new[] { 11, 22, 11, 7 }, cell.writes);
            cell.AssertObserved(2);
        }

        [Test]
        public void ABorrowTakenAfterANestedReleaseAllRestoresWhatItCaptured()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope replacement = default;
            cell.comparer.once = () =>
            {
                cell.owner.ReleaseAll();
                cell.value = 55;
                replacement = cell.owner.Borrow(33);
            };

            first.Dispose();

            AssertOnlyHeld(cell.owner, replacement);
            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(second.IsHeld);
            Assert.AreEqual(33, cell.value);

            replacement.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(new[] { 11, 22, 11, 7, 33, 55 }, cell.writes);
        }

        [Test]
        public void AnOlderBorrowReleasedDuringComparisonStillPassesItsRestoreValueOn()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope third = cell.owner.Borrow(33);
            cell.comparer.once = () =>
            {
                cell.Observe(first, second, third);
                first.Dispose();
            };

            second.Dispose();

            AssertOnlyHeld(cell.owner, third);
            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(second.IsHeld);
            Assert.AreEqual(33, cell.value);

            third.Dispose();
            CollectionAssert.AreEqual(new[] { 11, 22, 33, 7 }, cell.writes);
            cell.AssertObserved(3);
        }

        [TestCase(false, 7, TestName = "FailingComparer.NoOutsideWrite")]
        [TestCase(true, 55, TestName = "FailingComparer.OutsideWrite")]
        public void AFailingComparerKeepsTheExceptionThatIsUnwinding(
            bool outsideWrite,
            int expected
        )
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            if (outsideWrite)
            {
                cell.value = 55;
            }

            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            cell.comparer.once = () => throw new InvalidOperationException("the comparer refused");
            InvalidOperationException unwinding = new("the caller failed");
            Exception caught = null;
            using WarningRecorder recorder = new();

            try
            {
                try
                {
                    throw unwinding;
                }
                finally
                {
                    first.Dispose();
                }
            }
            catch (Exception failure)
            {
                caught = failure;
            }

            Assert.AreSame(unwinding, caught);
            Assert.AreEqual(1, recorder.warnings.Count);
            Assert.IsFalse(first.IsHeld);
            AssertOnlyHeld(cell.owner, second);
            Assert.AreEqual(22, cell.value);

            second.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(expected, cell.value);
        }

        [TestCase(false, false, 7, TestName = "ThrowingEquality.SameReference.DefaultComparer")]
        [TestCase(false, true, 7, TestName = "ThrowingEquality.SameReference.CustomComparer")]
        [TestCase(true, false, 11, TestName = "ThrowingEquality.Copies.DefaultComparer")]
        [TestCase(true, true, 11, TestName = "ThrowingEquality.Copies.CustomComparer")]
        public void AValueThatCannotBeComparedKeepsWhatTheNewerBorrowCaptured(
            bool readsCopies,
            bool customComparer,
            int expected
        )
        {
            Incomparable global = new(7);
            ReentrantComparer<Incomparable> comparer = new(EqualityComparer<Incomparable>.Default);
            RestorableGlobal<Incomparable> owner = new(
                () => readsCopies ? new Incomparable(global.content) : global,
                value => global = value,
                customComparer ? comparer : null
            );
            RestorableGlobal<Incomparable>.Scope first = owner.Borrow(new Incomparable(11));
            RestorableGlobal<Incomparable>.Scope second = owner.Borrow(new Incomparable(22));
            using WarningRecorder recorder = new();

            Assert.DoesNotThrow(() => first.Dispose());

            Assert.AreEqual(1, recorder.warnings.Count);
            Assert.IsFalse(first.IsHeld);
            AssertOnlyHeld(owner, second);

            second.Dispose();
            Assert.AreEqual(0, owner.Depth);
            Assert.AreEqual(expected, global.content);
        }

        [Test]
        public void AComparerThatAlwaysReplacesTheNewerBorrowCannotKeepARelease()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope newest = cell.owner.Borrow(22);
            cell.comparer.always = () =>
            {
                newest.Dispose();
                newest = cell.owner.Borrow(33);
            };
            using WarningRecorder recorder = new();

            first.Dispose();

            Assert.Less(cell.comparer.calls, ReentrantComparer<int>.MaxCallbacks);
            Assert.AreEqual(1, recorder.warnings.Count);
            Assert.IsFalse(first.IsHeld);
            AssertOnlyHeld(cell.owner, newest);

            newest.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
        }

        [TestCase(false, TestName = "Diagnostics.ExceptionText.Throws")]
        [TestCase(true, TestName = "Diagnostics.LogHandler.Throws")]
        public void AFailureThatCannotBeLoggedStaysInsideTheOwner(bool handlerThrows)
        {
            ReentrantCell cell = new(7);
            Action fail = () =>
                throw (
                    handlerThrows
                        ? new InvalidOperationException("the delegate refused")
                        : new UnprintableException()
                );
            using WarningRecorder recorder = new();
            recorder.throws = handlerThrows;

            cell.duringRead = fail;
            Assert.IsFalse(cell.owner.TryBorrow(5, out RestorableGlobal<int>.Scope refused));
            Assert.IsFalse(refused.IsHeld);

            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            cell.AfterWriting(22, fail);
            Assert.IsFalse(cell.owner.TryBorrow(22, out RestorableGlobal<int>.Scope second));
            AssertOnlyHeld(cell.owner, first, second);

            cell.comparer.once = fail;
            Assert.DoesNotThrow(() => first.Dispose());
            Assert.IsFalse(first.IsHeld);
            AssertOnlyHeld(cell.owner, second);

            cell.AfterWriting(7, fail);
            Assert.DoesNotThrow(() => second.Dispose());
            Assert.IsFalse(second.IsHeld);
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
            Assert.AreEqual(4, recorder.warnings.Count);
        }

        [Test]
        public void AWarningHandlerCanUseTheOwnerDuringARelease()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope replacement = default;
            cell.comparer.once = () => throw new InvalidOperationException("the comparer refused");
            using WarningRecorder recorder = new();
            recorder.once = () =>
            {
                cell.Observe(first, second);
                second.Dispose();
                replacement = cell.owner.Borrow(33);
            };

            first.Dispose();

            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(second.IsHeld);
            AssertOnlyHeld(cell.owner, replacement);
            Assert.AreEqual(1, recorder.warnings.Count);

            replacement.Dispose();
            CollectionAssert.AreEqual(new[] { 11, 22, 11, 33, 7 }, cell.writes);
            cell.AssertObserved(2);
        }

        [TestCase(true, 22, new[] { 11, 22, 7 }, TestName = "SetterBorrow.OuterFirst")]
        [TestCase(false, 22, new[] { 11, 22, 11, 7 }, TestName = "SetterBorrow.InnerFirst")]
        [TestCase(true, 11, new[] { 11, 11, 7 }, TestName = "SetterBorrow.SameValue.OuterFirst")]
        [TestCase(
            false,
            11,
            new[] { 11, 11, 11, 7 },
            TestName = "SetterBorrow.SameValue.InnerFirst"
        )]
        public void ABorrowTakenInsideTheSetterLandsAboveTheOuterBorrow(
            bool outerFirst,
            int innerValue,
            int[] expectedWrites
        )
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope inner = default;
            int depthInsideSetter = 0;
            cell.AfterWriting(11, () =>
            {
                depthInsideSetter = cell.owner.Depth;
                inner = cell.owner.Borrow(innerValue);
            });

            RestorableGlobal<int>.Scope outer = cell.owner.Borrow(11);

            AssertOnlyHeld(cell.owner, outer, inner);
            Assert.AreEqual(innerValue, cell.value);

            (outerFirst ? outer : inner).Dispose();
            AssertOnlyHeld(cell.owner, outerFirst ? inner : outer);
            Assert.AreEqual(outerFirst ? innerValue : 11, cell.value);

            (outerFirst ? inner : outer).Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(expectedWrites, cell.writes);
            Assert.AreEqual(1, depthInsideSetter, "the outer borrow is held when its setter runs");
        }

        [Test]
        public void ASetterThatReleasesEverythingLeavesItsOwnBorrowReleased()
        {
            ReentrantCell cell = new(7);
            cell.AfterWriting(11, cell.owner.ReleaseAll);

            bool applied = cell.owner.TryBorrow(11, out RestorableGlobal<int>.Scope scope);

            Assert.IsTrue(applied, "both delegates finished");
            Assert.IsFalse(scope.IsHeld);
            Assert.AreEqual(0, cell.owner.Depth);

            scope.Dispose();
            CollectionAssert.AreEqual(new[] { 11, 7 }, cell.writes);
        }

        [TestCase(true, new[] { 11, 22, 7 }, TestName = "SetterBorrowThenThrow.OuterFirst")]
        [TestCase(false, new[] { 11, 22, 11, 7 }, TestName = "SetterBorrowThenThrow.InnerFirst")]
        public void ASetterThatBorrowsAndThenThrowsKeepsBothBorrows(
            bool outerFirst,
            int[] expectedWrites
        )
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope inner = default;
            cell.AfterWriting(11, () =>
            {
                inner = cell.owner.Borrow(22);
                throw new InvalidOperationException("the setter refused");
            });
            using WarningRecorder recorder = new();

            bool applied = cell.owner.TryBorrow(11, out RestorableGlobal<int>.Scope outer);

            Assert.IsFalse(applied);
            Assert.AreEqual(1, recorder.warnings.Count);
            AssertOnlyHeld(cell.owner, outer, inner);

            (outerFirst ? outer : inner).Dispose();
            (outerFirst ? inner : outer).Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(expectedWrites, cell.writes);
        }

        [TestCase(false, TestName = "RefusedBorrow.BorrowAfterwards")]
        [TestCase(true, TestName = "RefusedBorrow.BorrowInWarningHandler")]
        public void ABorrowWhoseSetterRefusesStillPassesTheOriginalOn(bool handlerBorrows)
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope third = default;
            using WarningRecorder recorder = new();
            if (handlerBorrows)
            {
                recorder.once = () => third = cell.owner.Borrow(33);
            }

            cell.refuseNextWrite = true;
            Assert.IsFalse(cell.owner.TryBorrow(22, out RestorableGlobal<int>.Scope refused));
            if (!handlerBorrows)
            {
                third = cell.owner.Borrow(33);
            }

            AssertOnlyHeld(cell.owner, first, refused, third);
            first.Dispose();
            refused.Dispose();
            third.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
            Assert.AreEqual(1, recorder.warnings.Count);
        }

        [TestCase(true, TestName = "RefusedBorrow.GetterBorrows.OuterFirst")]
        [TestCase(false, TestName = "RefusedBorrow.GetterBorrows.InnerFirst")]
        public void ABorrowTakenWhileReadingAfterARefusalStillPassesTheOriginalOn(bool outerFirst)
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope nested = default;
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            using WarningRecorder recorder = new();
            cell.refuseNextWrite = true;
            // The first read belongs to the borrow. The owner reads again after the setter refuses.
            cell.duringRead = () => cell.duringRead = () => nested = cell.owner.Borrow(33);

            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);

            Assert.IsTrue(nested.IsHeld);
            Assert.AreEqual(3, cell.owner.Depth);
            Assert.AreEqual(33, cell.value);

            if (outerFirst)
            {
                first.Dispose();
                second.Dispose();
                nested.Dispose();
            }
            else
            {
                nested.Dispose();
                second.Dispose();
                first.Dispose();
            }

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
        }

        [Test]
        public void AReleaseWhoseSetterRefusesStillPassesTheOriginalOn()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            using WarningRecorder recorder = new();
            cell.refuseNextWrite = true;

            second.Dispose();
            Assert.AreEqual(22, cell.value);
            RestorableGlobal<int>.Scope third = cell.owner.Borrow(33);
            first.Dispose();
            AssertOnlyHeld(cell.owner, third);
            third.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
            Assert.AreEqual(1, recorder.warnings.Count);
        }

        [Test]
        public void ARefusedReleaseDuringComparisonStillPassesTheOriginalOn()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope third = default;
            using WarningRecorder recorder = new();
            cell.comparer.once = () =>
            {
                cell.refuseNextWrite = true;
                second.Dispose();
                third = cell.owner.Borrow(33);
            };

            first.Dispose();

            AssertOnlyHeld(cell.owner, third);
            third.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
            Assert.AreEqual(1, recorder.warnings.Count);
        }

        [TestCase(false, false, TestName = "FailedRestore.Dispose.ComparerBorrowsAndDisposes")]
        [TestCase(false, true, TestName = "FailedRestore.Dispose.ComparerBorrowsAndKeeps")]
        [TestCase(true, false, TestName = "FailedRestore.ReleaseAll.ComparerBorrowsAndDisposes")]
        [TestCase(true, true, TestName = "FailedRestore.ReleaseAll.ComparerBorrowsAndKeeps")]
        public void AFailedRestoreDoesNotCallTheComparer(bool releasesAll, bool comparerKeeps)
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            using WarningRecorder recorder = new();
            cell.refuseEveryWrite = true;
            // The comparer stops after MaxCallbacks, so an owner that keeps asking fails instead of hanging.
            cell.comparer.always = () =>
            {
                RestorableGlobal<int>.Scope nested = cell.owner.Borrow(33);
                if (!comparerKeeps)
                {
                    nested.Dispose();
                }
            };

            if (releasesAll)
            {
                cell.owner.ReleaseAll();
            }
            else
            {
                second.Dispose();
            }

            Assert.AreEqual(0, cell.comparer.calls);
            Assert.AreEqual(22, cell.value);
            Assert.AreEqual(releasesAll ? 2 : 1, recorder.warnings.Count);
            Assert.AreEqual(releasesAll ? 0 : 1, cell.owner.Depth);
            Assert.AreEqual(!releasesAll, first.IsHeld);

            cell.refuseEveryWrite = false;
            first.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(releasesAll ? 22 : 7, cell.value);
        }

        [TestCase(false, false, TestName = "FailedRestore.Dispose.EqualityBorrowsAndDisposes")]
        [TestCase(false, true, TestName = "FailedRestore.Dispose.EqualityBorrowsAndKeeps")]
        [TestCase(true, false, TestName = "FailedRestore.ReleaseAll.EqualityBorrowsAndDisposes")]
        [TestCase(true, true, TestName = "FailedRestore.ReleaseAll.EqualityBorrowsAndKeeps")]
        public void AFailedRestoreEndsWhenTheEqualityOfTheValueBorrows(
            bool releasesAll,
            bool equalityKeeps
        )
        {
            EqualityCell cell = new(7);
            RestorableGlobal<ReentrantValue>.Scope first = cell.owner.Borrow(cell.Create(11));
            RestorableGlobal<ReentrantValue>.Scope second = cell.owner.Borrow(cell.Create(22));
            List<RestorableGlobal<ReentrantValue>.Scope> nested = new();
            using WarningRecorder recorder = new();
            cell.refuseEveryWrite = true;
            cell.duringEquality = () =>
            {
                RestorableGlobal<ReentrantValue>.Scope scope = cell.owner.Borrow(cell.Create(33));
                nested.Add(scope);
                if (!equalityKeeps)
                {
                    scope.Dispose();
                }
            };

            if (releasesAll)
            {
                cell.owner.ReleaseAll();
            }
            else
            {
                second.Dispose();
            }

            bool keeps = equalityKeeps && !releasesAll;
            if (releasesAll)
            {
                Assert.Greater(cell.equalityCalls, 0);
                Assert.Less(cell.equalityCalls, EqualityCell.MaxCallbacks);
            }
            else
            {
                // The owner asks once about the restore value and once about the released one.
                Assert.AreEqual(2, cell.equalityCalls);
            }

            Assert.AreEqual(cell.equalityCalls, nested.Count);
            Assert.AreEqual(22, cell.value.content);
            Assert.IsTrue(nested.TrueForAll(scope => scope.IsHeld == keeps));
            Assert.AreEqual((releasesAll ? 0 : 1) + (keeps ? nested.Count : 0), cell.owner.Depth);

            cell.duringEquality = null;
            cell.refuseEveryWrite = false;
            first.Dispose();
            foreach (RestorableGlobal<ReentrantValue>.Scope scope in nested)
            {
                scope.Dispose();
            }

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(releasesAll ? 22 : 7, cell.value.content);
        }

        [TestCase(false, TestName = "FailedRestore.OutsideWrite.EqualityBorrowsOnce")]
        [TestCase(true, TestName = "FailedRestore.OutsideWrite.EqualityBorrowsAlways")]
        public void AnEqualityThatBorrowsKeepsAnOutsideWrite(bool always)
        {
            EqualityCell cell = new(7);
            RestorableGlobal<ReentrantValue>.Scope first = cell.owner.Borrow(cell.Create(11));
            cell.value = cell.Create(44);
            RestorableGlobal<ReentrantValue>.Scope second = cell.owner.Borrow(cell.Create(22));
            using WarningRecorder recorder = new();
            cell.throwAfterEveryWrite = true;
            cell.duringEquality = () =>
            {
                Action again = cell.duringEquality;
                cell.duringEquality = always ? again : null;
                cell.owner.Borrow(cell.Create(33)).Dispose();
            };

            second.Dispose();

            Assert.AreEqual(1, cell.equalityCalls);
            Assert.AreEqual(44, cell.value.content);
            cell.duringEquality = null;
            cell.throwAfterEveryWrite = false;
            RestorableGlobal<ReentrantValue>.Scope third = cell.owner.Borrow(cell.Create(55));
            first.Dispose();
            third.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(44, cell.value.content);
        }

        [Test]
        public void ARefusedReleaseKeepsAnOutsideWrite()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            using WarningRecorder recorder = new();
            cell.value = 44;
            cell.refuseNextWrite = true;

            second.Dispose();
            RestorableGlobal<int>.Scope third = cell.owner.Borrow(55);
            first.Dispose();
            third.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(44, cell.value);
        }

        [TestCase(false, 7, TestName = "FailedRestore.Copies.NoOutsideWrite")]
        [TestCase(true, 44, TestName = "FailedRestore.Copies.OutsideWrite")]
        public void ARefusedReleaseComparesTheContentsOfCopies(bool writesOutside, int expected)
        {
            int[] storage = { 7 };
            bool refuse = false;
            RestorableGlobal<ReadOnlyMemory<int>?> owner = new(
                () => (int[])storage.Clone(),
                value =>
                {
                    if (refuse)
                    {
                        throw new InvalidOperationException(
                            "the setter refused before it assigned"
                        );
                    }

                    storage = value.Value.ToArray();
                },
                new SameContents()
            );
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope first = owner.Borrow(new[] { 11 });
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope second = owner.Borrow(new[] { 22 });
            using WarningRecorder recorder = new();
            if (writesOutside)
            {
                storage = new[] { 44 };
            }

            refuse = true;
            second.Dispose();
            refuse = false;
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope third = owner.Borrow(new[] { 55 });
            first.Dispose();
            third.Dispose();

            Assert.AreEqual(0, owner.Depth);
            CollectionAssert.AreEqual(new[] { expected }, storage);
        }

        [Test]
        public void AGetterThatReleasesItsBorrowDoesNotNestRecoveries()
        {
            const int MaxCallbacks = 64;
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            using WarningRecorder recorder = new();
            cell.refuseEveryWrite = true;
            int callbacks = 0;
            void BorrowDuringRead()
            {
                ++callbacks;
                RestorableGlobal<int>.Scope nested = cell.owner.Borrow(33);
                // Listen again before the release, so a recovery that nests would come back here.
                cell.duringRead = callbacks < MaxCallbacks ? BorrowDuringRead : null;
                nested.Dispose();
            }

            cell.duringRead = BorrowDuringRead;

            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);

            Assert.Less(callbacks, 8);
            cell.duringRead = null;
            cell.refuseEveryWrite = false;
            second.Dispose();
            first.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
        }

        [Test]
        public void ReleaseAllEndsWhenTheGetterKeepsBorrowingAndTheSetterRefuses()
        {
            const int MaxCallbacks = 64;
            ReentrantCell cell = new(7);
            cell.owner.Borrow(11);
            cell.owner.Borrow(22);
            using WarningRecorder recorder = new();
            cell.refuseEveryWrite = true;
            int callbacks = 0;
            void BorrowDuringRead()
            {
                // The borrow below reads too. That read must not borrow, or it would overflow the stack.
                cell.duringRead = null;
                ++callbacks;
                cell.owner.Borrow(33);
                cell.duringRead = callbacks < MaxCallbacks ? BorrowDuringRead : null;
            }

            cell.duringRead = BorrowDuringRead;

            cell.owner.ReleaseAll();

            Assert.Less(callbacks, MaxCallbacks);
            Assert.AreEqual(0, cell.owner.Depth);
        }

        [TestCase(false, TestName = "FailedRestore.OutOfOrder.ComparerBorrowsAndDisposes")]
        [TestCase(true, TestName = "FailedRestore.OutOfOrder.ComparerBorrowsAndKeeps")]
        public void AnOutOfOrderReleaseAsksOnceWhileTheSetterKeepsThrowing(bool comparerKeeps)
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope nested = default;
            using WarningRecorder recorder = new();
            cell.refuseEveryWrite = true;
            cell.comparer.always = () =>
            {
                nested = cell.owner.Borrow(33);
                if (!comparerKeeps)
                {
                    nested.Dispose();
                }
            };

            first.Dispose();

            Assert.AreEqual(1, cell.comparer.calls);
            Assert.AreEqual(comparerKeeps ? 2 : 1, cell.owner.Depth);
            Assert.IsFalse(first.IsHeld);
            Assert.IsTrue(second.IsHeld);
            Assert.AreEqual(comparerKeeps, nested.IsHeld);

            cell.refuseEveryWrite = false;
            cell.comparer.always = null;
            second.Dispose();
            nested.Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
        }

        [Test]
        public void ASetterThatThrowsAfterRestoringAnOutsideWriteKeepsThatWrite()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            cell.value = 55;
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            using WarningRecorder recorder = new();
            cell.AfterWriting(55, () =>
                throw new InvalidOperationException("the setter refused too late")
            );

            second.Dispose();
            RestorableGlobal<int>.Scope third = cell.owner.Borrow(33);
            first.Dispose();
            third.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(55, cell.value);
            Assert.AreEqual(1, recorder.warnings.Count);
        }

        [Test]
        public void AGetterThatThrowsAfterARefusedWriteLeavesTheOwnerUsable()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            using WarningRecorder recorder = new();
            cell.refuseNextWrite = true;
            cell.duringRead = () => throw new InvalidOperationException("the getter refused");

            Assert.DoesNotThrow(() => second.Dispose());
            AssertOnlyHeld(cell.owner, first);
            first.Dispose();

            Assert.AreEqual(0, cell.owner.Depth);
            Assert.AreEqual(7, cell.value);
            Assert.AreEqual(1, recorder.warnings.Count);
        }

        [TestCase(true, new[] { 22, 11, 22, 7 }, TestName = "GetterBorrow.OuterFirst")]
        [TestCase(false, new[] { 22, 11, 7 }, TestName = "GetterBorrow.InnerFirst")]
        public void ABorrowTakenInsideTheGetterLandsBelowTheOuterBorrow(
            bool outerFirst,
            int[] expectedWrites
        )
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope inner = default;
            cell.duringRead = () => inner = cell.owner.Borrow(22);

            RestorableGlobal<int>.Scope outer = cell.owner.Borrow(11);

            AssertOnlyHeld(cell.owner, inner, outer);
            Assert.AreEqual(11, cell.value);

            (outerFirst ? outer : inner).Dispose();
            (outerFirst ? inner : outer).Dispose();
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(expectedWrites, cell.writes);
        }

        [Test]
        public void ARestoringSetterCanTakeABorrowThatOutlivesTheRelease()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope released = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope next = default;
            cell.AfterWriting(7, () =>
            {
                cell.Observe(released);
                next = cell.owner.Borrow(33);
            });

            released.Dispose();

            Assert.IsFalse(released.IsHeld);
            AssertOnlyHeld(cell.owner, next);
            Assert.AreEqual(33, cell.value);

            next.Dispose();
            CollectionAssert.AreEqual(new[] { 11, 7, 33, 7 }, cell.writes);
            cell.AssertObserved(0);
        }

        [Test]
        public void ReleaseAllAlsoReleasesABorrowThatItsSetterTakes()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope next = default;
            cell.AfterWriting(7, () => next = cell.owner.Borrow(33));

            cell.owner.ReleaseAll();

            Assert.IsFalse(first.IsHeld);
            Assert.IsFalse(next.IsHeld);
            Assert.AreEqual(0, cell.owner.Depth);
            CollectionAssert.AreEqual(new[] { 11, 7, 33, 7 }, cell.writes);
        }

        [Test]
        public void TheTableCanGrowDuringAComparison()
        {
            ReentrantCell cell = new(7);
            RestorableGlobal<int>.Scope first = cell.owner.Borrow(11);
            RestorableGlobal<int>.Scope second = cell.owner.Borrow(22);
            RestorableGlobal<int>.Scope[] added = new RestorableGlobal<int>.Scope[6];
            cell.comparer.once = () =>
            {
                for (int index = 0; index < added.Length; ++index)
                {
                    added[index] = cell.owner.Borrow(101 + index);
                }
            };

            first.Dispose();

            Assert.IsFalse(first.IsHeld);
            Assert.IsTrue(second.IsHeld);
            foreach (RestorableGlobal<int>.Scope scope in added)
            {
                Assert.IsTrue(scope.IsHeld);
            }

            Assert.AreEqual(1 + added.Length, cell.owner.Depth);
            Assert.AreEqual(106, cell.value);

            for (int index = added.Length - 1; 0 <= index; --index)
            {
                added[index].Dispose();
            }

            Assert.AreEqual(22, cell.value);
            second.Dispose();
            Assert.AreEqual(7, cell.value);
            Assert.AreEqual(0, cell.owner.Depth);
        }

        [Test]
        public void TheTableCanGrowDuringAContentComparisonOfCopies()
        {
            int[] storage = { 7 };
            ReentrantComparer<ReadOnlyMemory<int>?> comparer = new(new SameContents());
            RestorableGlobal<ReadOnlyMemory<int>?> owner = new(
                () => (int[])storage.Clone(),
                value => storage = value.Value.ToArray(),
                comparer
            );
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope first = owner.Borrow(new[] { 11 });
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope second = owner.Borrow(new[] { 22 });
            RestorableGlobal<ReadOnlyMemory<int>?>.Scope[] added =
                new RestorableGlobal<ReadOnlyMemory<int>?>.Scope[6];
            comparer.once = () =>
            {
                for (int index = 0; index < added.Length; ++index)
                {
                    added[index] = owner.Borrow(new[] { 101 + index });
                }
            };

            first.Dispose();

            Assert.IsTrue(second.IsHeld);
            foreach (RestorableGlobal<ReadOnlyMemory<int>?>.Scope scope in added)
            {
                Assert.IsTrue(scope.IsHeld);
            }

            Assert.AreEqual(1 + added.Length, owner.Depth);
            for (int index = added.Length - 1; 0 <= index; --index)
            {
                added[index].Dispose();
            }

            CollectionAssert.AreEqual(new[] { 22 }, storage);
            second.Dispose();
            CollectionAssert.AreEqual(new[] { 7 }, storage);
            Assert.AreEqual(0, owner.Depth);
        }

        [Test]
        public void AnOutOfOrderReleaseAllocatesNothingOnceTheTableHasWarmed()
        {
            ReentrantComparer<int> comparer = new(EqualityComparer<int>.Default)
            {
                maxCallbacks = int.MaxValue,
            };
            RestorableGlobal<int> owner = NewOwner(7, comparer);
            comparer.always = () => owner.Borrow(3).Dispose();
            Action releaseOutOfOrder = () =>
            {
                for (int index = 0; index < AllocationProbe.Iterations; ++index)
                {
                    RestorableGlobal<int>.Scope older = owner.Borrow(11);
                    RestorableGlobal<int>.Scope newer = owner.Borrow(22);
                    older.Dispose();
                    newer.Dispose();
                    if (_cell != 7)
                    {
                        throw new InvalidOperationException("the original value was not restored");
                    }
                }
            };
            releaseOutOfOrder();

            AllocationProbe.IgnoreWhenUnmeasurable();

            Assert.That(() => releaseOutOfOrder(), Is.Not.AllocatingGCMemory());
            Assert.LessOrEqual(
                2 * AllocationProbe.Iterations,
                comparer.calls,
                "the warm-up and at least one measured run have to reach the comparer"
            );
        }

        private RestorableGlobal<int> NewOwner(int initial, IEqualityComparer<int> comparer = null)
        {
            _cell = initial;
            _readThrows = false;
            _writeThrows = false;
            _writesAttempted = 0;
            return new RestorableGlobal<int>(ReadCell, WriteCell, comparer);
        }

        private int ReadCell()
        {
            if (_readThrows)
            {
                throw new InvalidOperationException("the getter refused");
            }

            return _cell;
        }

        private void WriteCell(int value)
        {
            ++_writesAttempted;
            if (_writeThrows)
            {
                throw new InvalidOperationException("the setter refused");
            }

            _cell = value;
        }

        private sealed class SameContents : IEqualityComparer<ReadOnlyMemory<int>?>
        {
            public bool Equals(ReadOnlyMemory<int>? left, ReadOnlyMemory<int>? right)
            {
                if (!left.HasValue || !right.HasValue)
                {
                    return left.HasValue == right.HasValue;
                }

                return left.Value.Span.SequenceEqual(right.Value.Span);
            }

            public int GetHashCode(ReadOnlyMemory<int>? value)
            {
                return value.HasValue ? value.Value.Length : -1;
            }
        }

        private sealed class ReentrantCell
        {
            internal readonly List<int> writes = new();
            internal readonly ReentrantComparer<int> comparer = new(EqualityComparer<int>.Default);
            internal readonly RestorableGlobal<int> owner;
            internal int value;
            internal bool refuseNextWrite;
            internal bool refuseEveryWrite;
            internal Action duringRead;

            private Action _afterWrite;
            private int _afterWriteValue;
            private int _observedDepth = -1;
            private int _observedHeld = -1;

            internal ReentrantCell(int initial)
            {
                value = initial;
                owner = new RestorableGlobal<int>(Read, Write, comparer);
            }

            internal void AfterWriting(int trigger, Action action)
            {
                _afterWriteValue = trigger;
                _afterWrite = action;
            }

            internal void Observe(params RestorableGlobal<int>.Scope[] scopes)
            {
                _observedDepth = owner.Depth;
                _observedHeld = 0;
                foreach (RestorableGlobal<int>.Scope scope in scopes)
                {
                    if (scope.IsHeld)
                    {
                        ++_observedHeld;
                    }
                }
            }

            internal void AssertObserved(int expected)
            {
                Assert.AreEqual(expected, _observedDepth, "Depth inside the callback");
                Assert.AreEqual(expected, _observedHeld, "held scopes inside the callback");
            }

            private int Read()
            {
                Action callback = duringRead;
                duringRead = null;
                callback?.Invoke();
                return value;
            }

            private void Write(int next)
            {
                if (refuseNextWrite || refuseEveryWrite)
                {
                    refuseNextWrite = false;
                    throw new InvalidOperationException("the setter refused before it assigned");
                }

                value = next;
                writes.Add(next);
                if (next != _afterWriteValue)
                {
                    return;
                }

                Action callback = _afterWrite;
                _afterWrite = null;
                callback?.Invoke();
            }
        }

        private sealed class ReentrantComparer<T> : IEqualityComparer<T>
        {
            /// <summary>Keeps a comparer that always reenters from hanging a broken owner.</summary>
            internal const int MaxCallbacks = 64;

            internal Action once;
            internal Action always;
            internal int calls;
            internal int maxCallbacks = MaxCallbacks;

            private readonly IEqualityComparer<T> _inner;

            internal ReentrantComparer(IEqualityComparer<T> inner)
            {
                _inner = inner;
            }

            public bool Equals(T left, T right)
            {
                ++calls;
                Action callback = once;
                once = null;
                callback?.Invoke();
                if (calls <= maxCallbacks)
                {
                    always?.Invoke();
                }

                return _inner.Equals(left, right);
            }

            public int GetHashCode(T value)
            {
                return _inner.GetHashCode(value);
            }
        }

        private sealed class EqualityCell
        {
            internal const int MaxCallbacks = 64;

            internal readonly RestorableGlobal<ReentrantValue> owner;
            internal ReentrantValue value;
            internal bool refuseEveryWrite;
            internal bool throwAfterEveryWrite;
            internal Action duringEquality;
            internal int equalityCalls;

            internal EqualityCell(int initial)
            {
                value = Create(initial);
                owner = new RestorableGlobal<ReentrantValue>(() => value, Write);
            }

            internal ReentrantValue Create(int content)
            {
                return new ReentrantValue(content, OnEquality);
            }

            private void OnEquality()
            {
                // The callback stops after MaxCallbacks, so an owner that keeps asking fails instead of hanging.
                if (duringEquality == null || MaxCallbacks < ++equalityCalls)
                {
                    return;
                }

                duringEquality();
            }

            private void Write(ReentrantValue next)
            {
                if (refuseEveryWrite)
                {
                    throw new InvalidOperationException("the setter refused before it assigned");
                }

                value = next;
                if (throwAfterEveryWrite)
                {
                    throw new InvalidOperationException("the setter failed after it assigned");
                }
            }
        }

        private sealed class Incomparable
        {
            internal readonly int content;

            internal Incomparable(int content)
            {
                this.content = content;
            }

            public override bool Equals(object other)
            {
                throw new InvalidOperationException("the value refused to be compared");
            }

            public override int GetHashCode()
            {
                return content;
            }
        }

        private readonly struct ReentrantValue : IEquatable<ReentrantValue>
        {
            internal readonly int content;
            private readonly Action _duringEquality;

            internal ReentrantValue(int content, Action duringEquality)
            {
                this.content = content;
                _duringEquality = duringEquality;
            }

            public bool Equals(ReentrantValue other)
            {
                _duringEquality?.Invoke();
                return content == other.content;
            }

            public override bool Equals(object other)
            {
                return other is ReentrantValue value && Equals(value);
            }

            public override int GetHashCode()
            {
                return content;
            }
        }

        private sealed class UnprintableException : Exception
        {
            public override string ToString()
            {
                throw new InvalidOperationException("the exception refused to be printed");
            }
        }

        private sealed class WarningRecorder : ILogHandler, IDisposable
        {
            internal readonly List<string> warnings = new();
            internal Action once;
            internal bool throws;

            private readonly ILogHandler _inner = Debug.unityLogger.logHandler;

            internal WarningRecorder()
            {
                Debug.unityLogger.logHandler = this;
            }

            public void LogFormat(
                LogType logType,
                UnityEngine.Object context,
                string format,
                params object[] args
            )
            {
                string message = string.Format(format, args);
                if (
                    logType != LogType.Warning
                    || !message.Contains(nameof(RestorableGlobal<int>), StringComparison.Ordinal)
                )
                {
                    _inner.LogFormat(logType, context, format, args);
                    return;
                }

                warnings.Add(message);
                Action callback = once;
                once = null;
                callback?.Invoke();
                if (throws)
                {
                    throw new InvalidOperationException("the log handler refused");
                }
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                _inner.LogException(exception, context);
            }

            public void Dispose()
            {
                Debug.unityLogger.logHandler = _inner;
            }
        }
    }
}
