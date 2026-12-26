// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    internal sealed class StackedShowIfTarget : StackedShowIfBase
    {
        public const string MissingMember = "NoSuchMember";

        public int Calls { get; private set; }

        public bool FailingGetter => throw new InvalidOperationException(nameof(FailingGetter));

        [IndexerName(InheritedProperty)]
        public bool this[int index] => !first;

        [IndexerName(InheritedProperty)]
        public bool this[string key] => !first;

        public bool second;

        public bool third;

        public int level;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        public int two;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        [WShowIf(nameof(third))]
        public int three;

        [WShowIf(nameof(level), WShowIfComparison.GreaterThan, 5)]
        [WShowIf(nameof(level), WShowIfComparison.LessThanOrEqual, 10)]
        public int band;

        [WShowIf(MissingMember)]
        [WShowIf(nameof(first))]
        public int withMissing;

        [WShowIf(nameof(first))]
        [Range(0f, 10f)]
        [WShowIf(nameof(second))]
        public float ranged;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        [DrawProbe]
        public int probed;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(second))]
        public List<int> list = new();

        public StackedShowIfNested nested = new();

        [WShowIf(nameof(FailingGetter), WShowIfComparison.IsNotNull)]
        public int guardedByGetter;

        [WShowIf(nameof(FailingMethod))]
        public int guardedByMethod;

        [WShowIf(nameof(FailingMethod))]
        [WShowIf(nameof(first))]
        public int failureBeforeFlag;

        [WShowIf(nameof(first))]
        [WShowIf(nameof(FailingMethod))]
        public int flagBeforeFailure;

        [WShowIf(nameof(ExitInspector))]
        public int exits;

        public void CanShowInherited()
        {
            throw new InvalidOperationException(nameof(CanShowInherited));
        }

        public bool CanShowInherited<T>()
        {
            return !first;
        }

        public bool CanShowInherited(int index)
        {
            return !first;
        }

        public bool FailingMethod()
        {
            ++Calls;
            throw new InvalidOperationException(nameof(FailingMethod));
        }

        public bool ExitInspector()
        {
            throw new ExitGUIException();
        }
    }
}
