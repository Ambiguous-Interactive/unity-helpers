// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System.Collections;

    /// <summary>A coroutine that can run again after Reset, so that a test can run it without an allocation.</summary>
    internal sealed class RepeatableCoroutine : IEnumerator
    {
        public object Current { get; }

        private readonly int _waitCount;
        private int _finishedWaits;

        internal RepeatableCoroutine(object wait, int waitCount)
        {
            Current = wait;
            _waitCount = waitCount;
        }

        public bool MoveNext()
        {
            return _finishedWaits++ < _waitCount;
        }

        public void Reset()
        {
            _finishedWaits = 0;
        }
    }
}
