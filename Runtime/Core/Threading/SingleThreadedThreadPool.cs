// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Threading
{
    using System;
    using System.Collections.Concurrent;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Runs enqueued work one item at a time, in enqueue order.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Disposal discards queued work.</b> <see cref="Dispose"/> and <see cref="DisposeAsync"/>
    /// cancel the worker rather than draining it, so anything enqueued but not yet started is
    /// removed from the queue immediately, releasing its captured references. The <c>await</c>
    /// inside <see cref="DisposeAsync"/> waits only for the item already
    /// in flight. That is the right behavior for work that can simply be redone, such as
    /// generation passes, and the wrong behavior for durable work such as persistence writes:
    /// call <see cref="DrainAsync"/> first when queued items must run.
    /// </para>
    /// <para>
    /// In single-threaded builds and Web players, construct the pool on Unity's main thread.
    /// Work is posted to that thread's synchronization context. Synchronous disposal discards
    /// pending work and returns immediately; await <see cref="DisposeAsync"/> to join in-flight work.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code><![CDATA[
    /// // Work that can be redone: drop whatever is still queued.
    /// pool.Dispose();
    ///
    /// // Durable work: let the queue run down first.
    /// await pool.DrainAsync();
    /// await pool.DisposeAsync();
    /// ]]></code>
    /// </example>
    public sealed class SingleThreadedThreadPool : IDisposable
    {
        private const int MaximumCallbackFailures = 64;

        /// <summary>
        /// Work failures when no callback is supplied, or the last 64 callback failures, in catch order.
        /// </summary>
        public ConcurrentQueue<Exception> Exceptions => _exceptions;

        /// <summary>
        /// Number of work items queued, plus the one currently executing.
        /// </summary>
        public int Count => _work.Count + (_isWorking ? 1 : 0);

        /// <summary>
        /// Whether the pool still accepts work. Turns off permanently on the first
        /// <see cref="DrainAsync"/> or disposal.
        /// </summary>
        public bool IsAcceptingWork => _acceptingWork && !_disposed;

        private volatile bool _active = true;
        private volatile bool _acceptingWork = true;
        private volatile bool _isWorking;
        private volatile bool _disposed;

        private readonly object _workGate = new();
        private readonly ConcurrentQueue<WorkItem> _work;
        private readonly ConcurrentQueue<Exception> _exceptions;
        private readonly Action<Exception> _onException;

#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
        private readonly SynchronizationContext _context;
        private readonly SendOrPostCallback _processNext;
        private bool _posted;
        private TaskCompletionSource<bool> _drainCompletion;
        private TaskCompletionSource<bool> _disposalCompletion;
#else
        private static readonly TimeSpan DefaultNoWorkWaitTime = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan DrainPollInterval = TimeSpan.FromMilliseconds(1);
        private Task _disposalTask;
        private readonly Task _workerTask;
        private readonly SemaphoreSlim _workAvailable;
        private readonly TimeSpan _noWorkWaitTime;
        private readonly CancellationTokenSource _cancellationTokenSource;
#endif

        /// <summary>
        /// Creates a pool ready to accept work.
        /// </summary>
        /// <param name="runInBackground">
        /// When <see langword="true"/> the worker runs on a thread pool thread; otherwise it gets
        /// its own long-running thread. Ignored when work runs on Unity's main thread.
        /// </param>
        /// <param name="noWorkWaitTime">
        /// How long the idle worker waits for a signal before re-checking the queue. Defaults to
        /// one second. Delays outside SemaphoreSlim's supported integer-millisecond range use
        /// that default; valid fractional delays and Timeout.InfiniteTimeSpan remain supported.
        /// Ignored when work runs on Unity's main thread.
        /// </param>
        public SingleThreadedThreadPool(
            bool runInBackground = true,
            TimeSpan? noWorkWaitTime = null
        )
            : this(runInBackground, noWorkWaitTime, null) { }

        /// <summary>Creates a pool that delivers failures to a callback instead of retaining them.</summary>
        /// <param name="onException">Receives each work failure on the worker; null retains the original exception-queue behavior.</param>
        /// <param name="runInBackground">Use a thread-pool worker instead of a dedicated long-running thread.</param>
        /// <param name="noWorkWaitTime">The idle signal wait, with the same validation as the original constructor.</param>
        /// <remarks>Do not wait synchronously for this worker from its callback. Callback failures retain both exceptions in a bounded queue and processing continues.</remarks>
        public SingleThreadedThreadPool(
            bool runInBackground,
            TimeSpan? noWorkWaitTime,
            Action<Exception> onException
        )
        {
            _onException = onException;
            _work = new ConcurrentQueue<WorkItem>();
            _exceptions = new ConcurrentQueue<Exception>();
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            _context = SynchronizationContext.Current
                ?? throw new InvalidOperationException(
                    "Construct the single-threaded pool on Unity's main thread."
                );
            _processNext = ProcessNextOnContext;
#else
            _workAvailable = new SemaphoreSlim(0);
            TimeSpan requestedWaitTime = noWorkWaitTime ?? DefaultNoWorkWaitTime;
            long waitMilliseconds = (long)requestedWaitTime.TotalMilliseconds;
            _noWorkWaitTime =
                waitMilliseconds < Timeout.Infinite || int.MaxValue < waitMilliseconds
                    ? DefaultNoWorkWaitTime
                    : requestedWaitTime;
            _cancellationTokenSource = new CancellationTokenSource();

            _workerTask = runInBackground
                ? Task.Run(DoWorkAsync)
                : Task.Factory.StartNew(DoWorkAsync, TaskCreationOptions.LongRunning).Unwrap();
#endif
        }

        /// <summary>
        /// Queues an action to run on the worker. Ignored when null or once the pool stops accepting work.
        /// </summary>
        /// <param name="work">The action to run.</param>
        public void Enqueue(Action work)
        {
            _ = TryEnqueue(work);
        }

        /// <summary>
        /// Queues an asynchronous action to run on the worker, which awaits it before starting the
        /// next item. Ignored when null or once the pool stops accepting work.
        /// </summary>
        /// <param name="work">The asynchronous action to run.</param>
        public void Enqueue(Func<Task> work)
        {
            _ = TryEnqueue(work);
        }

        /// <summary>
        /// Queues an asynchronous action to run on the worker, which awaits it before starting the
        /// next item. Ignored when null or once the pool stops accepting work.
        /// </summary>
        /// <param name="work">The asynchronous action to run.</param>
        public void Enqueue(Func<ValueTask> work)
        {
            _ = TryEnqueue(work);
        }

        /// <summary>
        /// Attempts to queue an action, reporting rejection when it is null or the pool has stopped accepting work.
        /// </summary>
        /// <remarks>Acceptance does not prevent later disposal from discarding queued work; drain before disposal when execution is required.</remarks>
        public bool TryEnqueue(Action work)
        {
            if (work == null)
            {
                return false;
            }
            WorkItem item = WorkItem.FromAction(work);
            return EnqueueWork(item);
        }

        /// <summary>
        /// Attempts to queue an asynchronous action, reporting rejection when it is null or the pool has stopped accepting work.
        /// </summary>
        /// <remarks>Acceptance does not prevent later disposal from discarding queued work; drain before disposal when execution is required.</remarks>
        public bool TryEnqueue(Func<Task> work)
        {
            if (work == null)
            {
                return false;
            }
            WorkItem item = WorkItem.FromTask(work);
            return EnqueueWork(item);
        }

        /// <summary>
        /// Attempts to queue a value-task action, reporting rejection when it is null or the pool has stopped accepting work.
        /// </summary>
        /// <remarks>Acceptance does not prevent later disposal from discarding queued work; drain before disposal when execution is required.</remarks>
        public bool TryEnqueue(Func<ValueTask> work)
        {
            if (work == null)
            {
                return false;
            }
            WorkItem item = WorkItem.FromValueTask(work);
            return EnqueueWork(item);
        }

        /// <summary>
        /// Stops accepting new work and waits for everything already queued to finish running.
        /// </summary>
        /// <param name="cancellationToken">Abandons the wait; queued work is left in the queue.</param>
        /// <returns>
        /// <see langword="true"/> when the queue ran down and the worker went idle;
        /// <see langword="false"/> when the wait was abandoned, the pool was already disposed, or
        /// the worker had already stopped with items still queued.
        /// </returns>
        /// <remarks>
        /// Closes the pool to new work permanently, then returns once the queue is empty and no
        /// item is executing. The guarantee is that every item the calling thread enqueued before
        /// this call has run; a concurrent producer racing this call is not covered, so stop those
        /// producers first. Disposal is still required afterwards -- draining does not stop the
        /// worker or release its handles. Reports failure if disposal interrupts the drain.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// if (!await pool.DrainAsync())
        /// {
        ///     Debug.LogWarning("Pool did not drain; writing final state on this thread.");
        /// }
        ///
        /// await pool.DisposeAsync();
        /// ]]></code>
        /// </example>
        public async ValueTask<bool> DrainAsync(CancellationToken cancellationToken = default)
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            Task<bool> drain;
            lock (_workGate)
            {
                if (_disposed)
                {
                    return false;
                }

                _acceptingWork = false;
                if (_work.IsEmpty && !_isWorking)
                {
                    return true;
                }

                _drainCompletion ??= new TaskCompletionSource<bool>();
                drain = _drainCompletion.Task;
            }

            if (!cancellationToken.CanBeCanceled)
            {
                return await drain;
            }

            TaskCompletionSource<bool> cancellation = new TaskCompletionSource<bool>();
            using CancellationTokenRegistration registration = cancellationToken.Register(() =>
                cancellation.TrySetResult(false)
            );
            Task<bool> completed = await Task.WhenAny(drain, cancellation.Task);
            return await completed;
#else
            lock (_workGate)
            {
                if (_disposed)
                {
                    return false;
                }

                _acceptingWork = false;
            }
            Signal();

            while (!_work.IsEmpty || _isWorking)
            {
                if (cancellationToken.IsCancellationRequested || _disposed)
                {
                    return false;
                }

                // A stopped worker will never drain what is left, so waiting for it would hang.
                if (_workerTask.IsCompleted && !_isWorking)
                {
                    return HasCompletedDrain();
                }

                try
                {
                    await Task.Delay(DrainPollInterval, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }

            return HasCompletedDrain();
#endif
        }

        /// <summary>
        /// Cancels the worker and releases its handles, discarding any work still queued.
        /// </summary>
        /// <remarks>
        /// Releases queued references before waiting for the item already in flight. Submissions
        /// racing disposal cannot publish new queued work. Call <see cref="DrainAsync"/> first
        /// when queued items must run. Concurrent calls wait for the same worker shutdown and
        /// handle cleanup. A work item may initiate shutdown, but must return before that
        /// shutdown can complete.
        /// </remarks>
        public ValueTask DisposeAsync()
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            return new ValueTask(BeginContextDisposal());
#else
            lock (_workGate)
            {
                if (_disposalTask == null)
                {
                    StopAcceptingAndClear();
                    _disposalTask = DisposeWorkerAsync();
                }

                return new ValueTask(_disposalTask);
            }
#endif
        }

        /// <summary>
        /// Cancels the worker and releases its handles, discarding any work still queued.
        /// </summary>
        /// <remarks>
        /// With a background worker, blocks the calling thread until the in-flight item finishes.
        /// Work items running on that worker must not call this method or await the calling
        /// thread's synchronization context while it is blocked. Use <see cref="DisposeAsync"/>
        /// to await shutdown without blocking the calling thread.
        /// On a single-threaded target, this method starts shutdown and returns immediately.
        /// </remarks>
        public void Dispose()
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            _ = BeginContextDisposal();
#else
            DisposeAsync().AsTask().GetAwaiter().GetResult();
#endif
        }

        private void StopAcceptingAndClear()
        {
            _acceptingWork = false;
            _active = false;
            _disposed = true;
            _work.Clear();
        }

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        internal Task<bool> WaitForWorkAsync(CancellationToken cancellationToken)
        {
            return _workAvailable.WaitAsync(_noWorkWaitTime, cancellationToken);
        }

        private async Task DisposeWorkerAsync()
        {
            _cancellationTokenSource.Cancel();
            Signal();
            try
            {
                await _workerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }
            catch { }

            _cancellationTokenSource.Dispose();
            _workAvailable.Dispose();

            GC.SuppressFinalize(this);
        }

        private bool HasCompletedDrain()
        {
            lock (_workGate)
            {
                return !_disposed && _work.IsEmpty && !_isWorking;
            }
        }
#endif

        private bool EnqueueWork(WorkItem work)
        {
            lock (_workGate)
            {
                if (_disposed || !_acceptingWork)
                {
                    return false;
                }

                _work.Enqueue(work);
            }
            Signal();
            return true;
        }

        private bool TryStartWork(out WorkItem work)
        {
            lock (_workGate)
            {
                if (!_active || _work.IsEmpty)
                {
                    work = default;
                    return false;
                }

                _isWorking = true;
                if (_work.TryDequeue(out work))
                {
                    return true;
                }

                _isWorking = false;
                return false;
            }
        }

        private void Signal()
        {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            lock (_workGate)
            {
                if (_posted || _isWorking || _disposed || _work.IsEmpty)
                {
                    return;
                }

                _posted = true;
            }

            try
            {
                _context.Post(_processNext, null);
            }
            catch
            {
                lock (_workGate)
                {
                    _posted = false;
                }

                throw;
            }
#else
            try
            {
                _workAvailable.Release();
            }
            catch { }
#endif
        }

#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
        private Task BeginContextDisposal()
        {
            TaskCompletionSource<bool> interruptedDrain = null;
            Task disposal = Task.CompletedTask;
            lock (_workGate)
            {
                if (!_disposed)
                {
                    StopAcceptingAndClear();
                    interruptedDrain = _drainCompletion;
                    _drainCompletion = null;
                }

                if (_isWorking)
                {
                    _disposalCompletion ??= new TaskCompletionSource<bool>();
                    disposal = _disposalCompletion.Task;
                }
            }

            interruptedDrain?.TrySetResult(false);
            return disposal;
        }

        private void ProcessNextOnContext(object state)
        {
            Task processing = ProcessNextOnContextAsync(state);
            if (processing.IsCompleted)
            {
                ObserveProcessTask(processing);
                return;
            }

            _ = processing.ContinueWith(
                static (completed, pool) =>
                {
                    ((SingleThreadedThreadPool)pool).ObserveProcessTask(completed);
                },
                this,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }

        private void ObserveProcessTask(Task processing)
        {
            if (!processing.IsFaulted)
            {
                return;
            }

            AggregateException aggregate = processing.Exception;
            if (aggregate == null)
            {
                return;
            }

            foreach (Exception error in aggregate.Flatten().InnerExceptions)
            {
                ReportException(error);
            }
        }

        private async Task ProcessNextOnContextAsync(object state)
        {
            WorkItem workItem;
            lock (_workGate)
            {
                _posted = false;
                if (!TryStartWork(out workItem))
                {
                    return;
                }
            }

            try
            {
                await workItem.ExecuteAsync();
            }
            catch (Exception error)
            {
                ReportException(error);
            }
            finally
            {
                TaskCompletionSource<bool> completedDrain = null;
                TaskCompletionSource<bool> completedDisposal;
                lock (_workGate)
                {
                    _isWorking = false;
                    if (_work.IsEmpty)
                    {
                        completedDrain = _drainCompletion;
                        _drainCompletion = null;
                    }

                    completedDisposal = _disposalCompletion;
                    _disposalCompletion = null;
                }

                try
                {
                    Signal();
                }
                catch (Exception error)
                {
                    ReportException(error);
                }
                finally
                {
                    completedDrain?.TrySetResult(true);
                    completedDisposal?.TrySetResult(true);
                }
            }
        }
#endif

        private void ReportException(Exception error)
        {
            if (_onException == null)
            {
                _exceptions.Enqueue(error);
                return;
            }
            try
            {
                _onException(error);
            }
            catch (Exception callbackError)
            {
                AggregateException failure = new AggregateException(error, callbackError);
                _exceptions.Enqueue(failure);
                while (MaximumCallbackFailures < _exceptions.Count)
                {
                    _exceptions.TryDequeue(out _);
                }
            }
        }

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        private async Task DoWorkAsync()
        {
            CancellationToken cancellationToken = _cancellationTokenSource.Token;

            while (_active && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (TryStartWork(out WorkItem workItem))
                    {
                        try
                        {
                            await workItem.ExecuteAsync().ConfigureAwait(false);
                        }
                        catch (Exception e)
                        {
                            ReportException(e);
                        }
                        finally
                        {
                            _isWorking = false;
                        }
                    }
                    else
                    {
                        try
                        {
                            await WaitForWorkAsync(cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }
#endif

        private enum WorkItemType
        {
            Unknown = 0,
            Action = 1,
            Task = 2,
            ValueTask = 3,
        }

        private readonly struct WorkItem
        {
            private readonly WorkItemType _type;
            private readonly Action _action;
            private readonly Func<Task> _taskFunc;
            private readonly Func<ValueTask> _valueTaskFunc;

            private WorkItem(
                WorkItemType type,
                Action action = null,
                Func<Task> taskFunc = null,
                Func<ValueTask> valueTaskFunc = null
            )
            {
                _type = type;
                _action = action;
                _taskFunc = taskFunc;
                _valueTaskFunc = valueTaskFunc;
            }

            public static WorkItem FromAction(Action action)
            {
                return new(WorkItemType.Action, action: action);
            }

            public static WorkItem FromTask(Func<Task> taskFunc)
            {
                return new(WorkItemType.Task, taskFunc: taskFunc);
            }

            public static WorkItem FromValueTask(Func<ValueTask> valueTaskFunc)
            {
                return new(WorkItemType.ValueTask, valueTaskFunc: valueTaskFunc);
            }

            public ValueTask ExecuteAsync()
            {
                return _type switch
                {
                    WorkItemType.Action => ExecuteAction(),
                    WorkItemType.Task => ExecuteTask(),
                    WorkItemType.ValueTask => _valueTaskFunc(),
                    _ => default,
                };
            }

            private ValueTask ExecuteAction()
            {
                _action();
                return default;
            }

            private async ValueTask ExecuteTask()
            {
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
                await _taskFunc();
#else
                await _taskFunc().ConfigureAwait(false);
#endif
            }
        }
    }
}
