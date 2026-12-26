// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Runtime.ExceptionServices;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Threading.Tasks.Sources;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /*
        Runs a coroutine with all its nested ones on the main thread, and is the source of the ValueTask for it.
        Awaited sources are used again, so no nested coroutine or wait needs a task of its own. A source that nobody
        awaits is left to the garbage collector.

        ManualResetValueTaskSourceCore cannot be used here: before Unity 6000.5, both Unity and the
        Microsoft.Bcl.AsyncInterfaces.dll of this package define it.
    */
    internal sealed class CoroutineTaskSource : IValueTaskSource, IEnumerator
    {
        private const string AwaitedBefore =
            "This ValueTask was awaited before. Use AsTask on the coroutine to await it more than once.";

        private const int MaxFreeSources = 64;

        internal static bool CanRun => CanWait && SynchronizationContext.Current != null;

        private static bool CanWait => UnityMainThreadGuard.IsMainThread && Application.isPlaying;

        private static readonly Stack<CoroutineTaskSource> FreeSources = new();

        private static readonly SendOrPostCallback PostedStep = static state =>
            ((CoroutineTaskSource)state).Step();

        /* What Unity waits for before it calls MoveNext again. */
        object IEnumerator.Current => _yielded;

        private readonly Stack<IEnumerator> _coroutines = new();

        private SynchronizationContext _context;
        private CoroutineTaskRunner _runner;
        private YieldInstruction _yielded;
        private YieldInstruction _firstYielded;
        private bool _isRunByUnity;
        private bool _isStarting;
        private bool _isStepping;

        private short _version;
        private bool _hasEnded;
        private ExceptionDispatchInfo _failure;
        private Action<object> _continuation;
        private object _continuationState;
        private TaskCompletionSource<bool> _end;

        internal static ValueTask Run(IEnumerator coroutine)
        {
            CoroutineTaskSource source;
            lock (FreeSources)
            {
                if (!FreeSources.TryPop(out source))
                {
                    source = new CoroutineTaskSource();
                }
            }

            short version = source._version;
            source._context = SynchronizationContext.Current;
            source._coroutines.Push(coroutine);
            source.Step();
            return new ValueTask(source, version);
        }

        /* Unity stopped the coroutine that runs this. */
        internal void StopRunByUnity()
        {
            _isRunByUnity = false;
            if (_isStepping)
            {
                return;
            }

            if (_yielded == null)
            {
                // The next frame comes without Unity's coroutine too.
                _context.Post(PostedStep, this);
                return;
            }

            End(new TaskCanceledException());
        }

        /* Returns whether Unity's coroutine, if that made this step, has to go on. */
        private bool Step()
        {
            bool isWaiting = false;
            Exception failure = null;
            _isStepping = true;
            try
            {
                isWaiting = MoveToNextWait();
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            if (!isWaiting)
            {
                End(failure);
                return false;
            }

            _isStepping = false;
            if (_isRunByUnity)
            {
                if (_yielded is null or WaitForSeconds or WaitForFixedUpdate or WaitForEndOfFrame)
                {
                    return true;
                }

                // Any other wait can have ended already, and only the start of a new coroutine shows that.
                LeaveUnity();
            }

            if (_yielded == null)
            {
                _context.Post(PostedStep, this);
                return false;
            }

            if (!CoroutineTaskRunner.TryGetActive(out _runner))
            {
                // Only Unity can tell when this wait ends, and the next step would skip it.
                End(new TaskCanceledException());
                return false;
            }

            _isRunByUnity = true;
            _firstYielded = _yielded;
            _isStarting = true;
            _runner.Run(this);
            _isStarting = false;
            return false;
        }

        /* Returns false at the end of the outermost coroutine. */
        private bool MoveToNextWait()
        {
            bool canWait = CanWait;
            int waitedCount = _coroutines.Count;
            _yielded = null;
            while (_coroutines.TryPeek(out IEnumerator coroutine))
            {
                if (coroutine.MoveNext())
                {
                    object yielded = canWait ? coroutine.Current : null;
                    if (yielded is IEnumerator nested)
                    {
                        _coroutines.Push(nested);
                        continue;
                    }

                    _yielded = yielded as YieldInstruction;
                    return true;
                }

                _ = _coroutines.TryPop(out _);
                int remaining = _coroutines.Count;

                // A loop around a wait that ends at once, such as WaitWhile, would never give the frame back otherwise.
                if (waitedCount <= remaining)
                {
                    return true;
                }

                waitedCount = remaining;
            }

            return false;
        }

        private void End(Exception failure)
        {
            // The finally blocks of suspended coroutines still have to run, and can stop the runner.
            _isStepping = true;
            while (_coroutines.TryPop(out IEnumerator coroutine))
            {
                try
                {
                    (coroutine as IDisposable)?.Dispose();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            }

            if (_isRunByUnity)
            {
                LeaveUnity();
            }

            _isStepping = false;
            _runner = null;
            Action<object> continuation;
            object state;
            TaskCompletionSource<bool> end;
            lock (_coroutines)
            {
                _failure = failure == null ? null : ExceptionDispatchInfo.Capture(failure);
                _hasEnded = true;
                continuation = _continuation;
                state = _continuationState;
                end = _end;
            }

            // The continuation reads the result, and another run can use this source from then on.
            continuation?.Invoke(state);
            _ = end?.TrySetResult(true);
        }

        private void LeaveUnity()
        {
            _isRunByUnity = false;
            _runner.Forget(this);
        }

        private void CheckVersion(short token)
        {
            if (token != _version)
            {
                throw new InvalidOperationException(AwaitedBefore);
            }
        }

        void IEnumerator.Reset()
        {
            throw new NotSupportedException();
        }

        bool IEnumerator.MoveNext()
        {
            if (!_isStarting)
            {
                return Step();
            }

            // Unity asks twice while it starts when the wait has ended already. That still takes a frame.
            _yielded = _firstYielded;
            _firstYielded = null;
            return true;
        }

        ValueTaskSourceStatus IValueTaskSource.GetStatus(short token)
        {
            lock (_coroutines)
            {
                CheckVersion(token);
                if (!_hasEnded)
                {
                    return ValueTaskSourceStatus.Pending;
                }

                if (_failure == null)
                {
                    return ValueTaskSourceStatus.Succeeded;
                }

                return _failure.SourceException is OperationCanceledException
                    ? ValueTaskSourceStatus.Canceled
                    : ValueTaskSourceStatus.Faulted;
            }
        }

        void IValueTaskSource.OnCompleted(
            Action<object> continuation,
            object state,
            short token,
            ValueTaskSourceOnCompletedFlags flags
        )
        {
            // The run ends on the main thread, so a caller there that uses the same context needs no scheduling.
            bool isDirect =
                UnityMainThreadGuard.IsMainThread
                && (
                    flags == ValueTaskSourceOnCompletedFlags.None
                    || (
                        flags == ValueTaskSourceOnCompletedFlags.UseSchedulingContext
                        && _context == SynchronizationContext.Current
                    )
                );
            Task end;
            lock (_coroutines)
            {
                CheckVersion(token);
                bool isAwaited = _continuation != null || _end != null;
                if (isAwaited && flags == ValueTaskSourceOnCompletedFlags.None)
                {
                    throw new InvalidOperationException(AwaitedBefore);
                }

                if (_hasEnded)
                {
                    end = Task.CompletedTask;
                }
                else if (isDirect && !isAwaited)
                {
                    _continuation = continuation;
                    _continuationState = state;
                    return;
                }
                else
                {
                    // A second await is a mistake that fails when it reads the result. The first one still ends.
                    _end ??= new TaskCompletionSource<bool>();
                    end = _end.Task;
                }
            }

            // A task already knows how to continue on any other thread, context or scheduler.
            bool usesContext = (flags & ValueTaskSourceOnCompletedFlags.UseSchedulingContext) != 0;
            ConfiguredTaskAwaitable.ConfiguredTaskAwaiter awaiter = end.ConfigureAwait(usesContext)
                .GetAwaiter();
            if ((flags & ValueTaskSourceOnCompletedFlags.FlowExecutionContext) != 0)
            {
                awaiter.OnCompleted(() => continuation(state));
            }
            else
            {
                awaiter.UnsafeOnCompleted(() => continuation(state));
            }
        }

        void IValueTaskSource.GetResult(short token)
        {
            ExceptionDispatchInfo failure;
            lock (_coroutines)
            {
                CheckVersion(token);
                if (!_hasEnded)
                {
                    throw new InvalidOperationException(
                        "The coroutine has not ended. Await the ValueTask, or use AsTask to wait in another way."
                    );
                }

                failure = _failure;
                ++_version;
                _hasEnded = false;
                _failure = null;
                _continuation = null;
                _continuationState = null;
                _end = null;
                _context = null;
                _yielded = null;
            }

            lock (FreeSources)
            {
                if (FreeSources.Count < MaxFreeSources)
                {
                    FreeSources.Push(this);
                }
            }

            failure?.Throw();
        }
    }
}
