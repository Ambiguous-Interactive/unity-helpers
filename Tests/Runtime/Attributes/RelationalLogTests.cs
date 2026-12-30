// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Attributes
{
    using System;
    using System.Collections.Generic;
    using Components;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Object = UnityEngine.Object;

    [TestFixture]
    [Category("Fast")]
    public sealed class RelationalLogTests : CommonTestBase, IWallstopLogSink
    {
        private const string Detached = nameof(Detached);
        private const string Parent = nameof(Parent);
        private const string Sibling = nameof(Sibling);
        private const string Child = nameof(Child);

        private IWallstopLogSink _previousSink;
        private bool _previousLogging;
        private RelationalLogProbe _probe;
        private GameObject _match;
        private Action<string> _onError;
        private int _reports;

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            _previousSink = WallstopStudiosLogger.Sink;
            _previousLogging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            GameObject owner = Track(new GameObject(nameof(RelationalLogProbe)));
            _probe = owner.AddComponent<RelationalLogProbe>();
            _reports = 0;
            _onError = null;
            WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
            WallstopStudiosLogger.Sink = this;
        }

        [TearDown]
        public override void TearDown()
        {
            WallstopStudiosLogger.Sink = _previousSink;
            WallstopStudiosLogger.SetGlobalLoggingEnabled(_previousLogging);
            base.TearDown();
        }

        [Test]
        public void CallbackCanRepairMissingFieldAndRetry(
            [Values(Detached, Parent, Sibling, Child)] string relation,
            [Values(nameof(RelationalLogProbe.single), nameof(RelationalLogProbe.matches))]
                string field
        )
        {
            Action assign = PrepareHierarchy(relation);
            GameObject donor = Track(new GameObject("Donor"));
            SpriteRenderer live = donor.AddComponent<SpriteRenderer>();
            Assert.IsTrue(live != null);
            _probe.optional = live;
            List<SpriteRenderer> original = new() { live };
            _probe.matches = original;
            _probe.single = DestroyedRenderer();
            bool cleared = false;
            SpriteRenderer replacement = null;
            SpriteRenderer nested = null;
            int repairs = 0;
            _onError = message =>
            {
                if (!message.Contains($"'{field}'", StringComparison.Ordinal))
                {
                    return;
                }

                ++repairs;
                cleared = string.Equals(field, nameof(_probe.single), StringComparison.Ordinal)
                    ? ReferenceEquals(null, _probe.single)
                    : ReferenceEquals(original, _probe.matches) && original.Count == 0;
                replacement = AddMatch(relation);
                assign();
                nested = _probe.single;
            };

            assign();

            if (!IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.IsTrue(ReferenceEquals(null, _probe.single));
                Assert.IsEmpty(original);
                Assert.AreSame(live, _probe.optional);
                Assert.AreEqual(0, _reports);
                return;
            }
            Assert.AreEqual(1, repairs);
            Assert.IsTrue(replacement != null);
            Assert.AreSame(replacement, nested);
            Assert.AreSame(replacement, _probe.single);
            Assert.IsTrue(cleared);
            Assert.AreSame(original, _probe.matches);
            CollectionAssert.AreEqual(new[] { replacement }, original);
            Assert.AreSame(live, _probe.optional);

            int beforeRetry = _reports;
            assign();
            Assert.AreEqual(beforeRetry, _reports);
            Assert.AreSame(replacement, _probe.single);
            CollectionAssert.AreEqual(new[] { replacement }, original);
        }

        [Test]
        public void RepairCallbackCanReportAnErrorWithoutAContext(
            [Values(Detached, Parent, Sibling, Child)] string relation
        )
        {
            Action assign = PrepareHierarchy(relation);
            if (!IsWallstopLogCompiledIn(LogType.Error))
            {
                assign();
                Assert.AreEqual(0, _reports);
                Assert.IsTrue(ReferenceEquals(null, _probe.single));
                return;
            }

            SpriteRenderer replacement = null;
            SpriteRenderer nested = null;
            _onError = message =>
            {
                if (!message.Contains($"'{nameof(_probe.single)}'", StringComparison.Ordinal))
                {
                    return;
                }
                replacement = AddMatch(relation);
                assign();
                nested = _probe.single;
                try
                {
                    WallstopStudiosLogger.DisableLogging(null);
                    WallstopStudiosLogger.LogErrorAlways(
                        $"Repair report for {relation}",
                        pretty: false,
                        stackTrace: false
                    );
                }
                finally
                {
                    WallstopStudiosLogger.EnableLogging(null);
                }
            };

            ExpectError(LogType.Error, $"^Repair report for {relation}$");
            assign();

            Assert.IsTrue(replacement != null);
            Assert.AreSame(replacement, nested);
            Assert.AreSame(replacement, _probe.single);
            CollectionAssert.AreEqual(new[] { replacement }, _probe.matches);
            int beforeRetry = _reports;
            assign();
            Assert.AreEqual(beforeRetry, _reports);
        }

        [Test]
        public void DisablingOwnerAllowsLaterFieldsToBind(
            [Values(Detached, Parent, Sibling, Child)] string relation
        )
        {
            Action assign = PrepareHierarchy(relation);
            SpriteRenderer replacement = null;
            _onError = _ =>
            {
                _probe.enabled = false;
                replacement = AddMatch(relation);
            };

            assign();

            if (!IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.AreEqual(0, _reports);
                Assert.IsEmpty(_probe.matches);
                Assert.IsTrue(_probe.enabled);
                return;
            }
            Assert.AreEqual(1, _reports);
            Assert.IsFalse(_probe.enabled);
            Assert.IsTrue(replacement != null);
            if (_probe.single == null)
            {
                CollectionAssert.AreEqual(new[] { replacement }, _probe.matches);
            }
            else
            {
                Assert.AreSame(replacement, _probe.single);
                Assert.IsEmpty(_probe.matches);
            }

            assign();
            Assert.AreEqual(1, _reports);
            Assert.AreSame(replacement, _probe.single);
            CollectionAssert.AreEqual(new[] { replacement }, _probe.matches);
        }

        [Test]
        public void DestroyingOwnerStopsCombinedAssignment(
            [Values(Detached, Parent, Sibling, Child)] string relation
        )
        {
            PrepareHierarchy(relation);
            if (relation is Sibling or Child)
            {
                GameObject parent = Track(new GameObject(Parent));
                parent.AddComponent<SpriteRenderer>();
                _probe.transform.SetParent(parent.transform);
            }
            if (string.Equals(relation, Child, StringComparison.Ordinal))
            {
                _probe.gameObject.AddComponent<SpriteRenderer>();
            }
            _onError = _ =>
            {
                Object.DestroyImmediate(_probe); // UNH-SUPPRESS: The owner must be gone before the reporting call returns.
            };

            RelationalComponentExtensions.AssignRelationalComponents(_probe);
            RelationalComponentExtensions.AssignRelationalComponents(_probe);

            Assert.AreEqual(IsWallstopLogCompiledIn(LogType.Error) ? 1 : 0, _reports);
            Assert.AreEqual(IsWallstopLogCompiledIn(LogType.Error), _probe == null);
        }

        [Test]
        public void UnrepairedMissClearsStaleFieldsAndOnlyReportsRequiredFields(
            [Values(Detached, Parent, Sibling, Child)] string relation,
            [Values(true, false)] bool logging
        )
        {
            Action assign = PrepareHierarchy(relation);
            GameObject donor = Track(new GameObject("Donor"));
            SpriteRenderer live = donor.AddComponent<SpriteRenderer>();
            Assert.IsTrue(live != null);
            _probe.single = live;
            _probe.optional = DestroyedRenderer();
            List<SpriteRenderer> original = new() { live };
            _probe.matches = original;
            WallstopStudiosLogger.SetGlobalLoggingEnabled(logging);

            assign();

            Assert.AreEqual(logging && IsWallstopLogCompiledIn(LogType.Error) ? 2 : 0, _reports);
            Assert.IsTrue(ReferenceEquals(null, _probe.single));
            Assert.IsTrue(ReferenceEquals(null, _probe.optional));
            Assert.AreSame(original, _probe.matches);
            Assert.IsEmpty(original);
        }

        private Action PrepareHierarchy(string relation)
        {
            if (string.Equals(relation, Sibling, StringComparison.Ordinal))
            {
                _match = _probe.gameObject;
                return () => SiblingComponentExtensions.AssignSiblingComponents(_probe);
            }
            _match = Track(new GameObject(relation));
            if (string.Equals(relation, Child, StringComparison.Ordinal))
            {
                _match.transform.SetParent(_probe.transform);
                return () => ChildComponentExtensions.AssignChildComponents(_probe);
            }
            if (string.Equals(relation, Parent, StringComparison.Ordinal))
            {
                _probe.transform.SetParent(_match.transform);
            }
            return () => ParentComponentExtensions.AssignParentComponents(_probe);
        }

        private SpriteRenderer AddMatch(string relation)
        {
            if (string.Equals(relation, Detached, StringComparison.Ordinal))
            {
                _probe.transform.SetParent(_match.transform);
            }
            return _match.AddComponent<SpriteRenderer>();
        }

        private SpriteRenderer DestroyedRenderer()
        {
            GameObject donor = Track(new GameObject("Destroyed"));
            SpriteRenderer destroyed = donor.AddComponent<SpriteRenderer>();
            Assert.IsTrue(destroyed != null);
            Object.DestroyImmediate(destroyed); // UNH-SUPPRESS: Keep the destroyed wrapper to distinguish it from a cleared field.
            Assert.IsTrue(destroyed == null);
            return destroyed;
        }

        bool IWallstopLogSink.TryHandle(in WallstopLogRecord record)
        {
            if (!ReferenceEquals(_probe, record.Context) || record.Level != LogType.Error)
            {
                return false;
            }
            ++_reports;
            _onError?.Invoke(record.Message.ToString());
            return true;
        }
    }
}
