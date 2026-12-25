// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>Runs every requested file operation in order for each path and reports each result.</summary>
    /// <remarks>
    /// Operations for one normalized path run one at a time in the order they were requested, whoever
    /// requests them. Other paths do not wait for them. Tasks never fault: a refused request or a
    /// throwing operation is a failed result, and later operations still run.
    /// Operations run on background threads, so work still queued when the player quits is lost.
    /// Web players and SINGLE_THREADED builds run each operation before Enqueue returns.
    /// This orders work inside one process. It adds no crash durability and no lock against other processes.
    /// </remarks>
    public static class FileOperationQueue
    {
        internal static int BusyPathCount
        {
            get
            {
                lock (LastOperations)
                {
                    return LastOperations.Count;
                }
            }
        }

        private static readonly Dictionary<string, Operation> LastOperations = new(
            LatestWriteFilePathOrder.PathComparer
        );

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        private static readonly TimeSpan MaximumWait = TimeSpan.FromMilliseconds(int.MaxValue);
        private static readonly WaitCallback PooledWorker = RunOperations;
        private static readonly ParameterizedThreadStart DedicatedWorker = RunOperations;

        [ThreadStatic]
        private static string _runningPath;
#endif

        /// <summary>Queues an operation that receives the normalized full path.</summary>
        /// <returns>A task that never faults and completes after the operation ends.</returns>
        /// <remarks>
        /// Inside an operation, do not block on the task of a later operation for the same path.
        /// </remarks>
        public static Task<FileOperationResult> Enqueue(string path, Action<string> operation)
        {
            if (!TryValidate(path, operation, out string fullPath, out Exception error))
            {
                FileOperationResult refused = new(error);
                return Task.FromResult(refused);
            }
            ActionOperation accepted = new(fullPath, operation);
            Accept(accepted);
            return accepted.source.Task;
        }

        /// <summary>Queues an operation that receives the normalized full path and returns a value.</summary>
        /// <returns>A task that never faults and completes after the operation ends.</returns>
        /// <remarks>
        /// Operations are synchronous. One that returns a <see cref="Task"/>, such as an async lambda, is
        /// refused because it would end before its work does.
        /// </remarks>
        public static Task<FileOperationResult<T>> Enqueue<T>(
            string path,
            Func<string, T> operation
        )
        {
            bool valid = TryValidate(path, operation, out string fullPath, out Exception error);
            if (valid && typeof(Task).IsAssignableFrom(typeof(T)))
            {
                valid = false;
                error = new ArgumentException(
                    "A queued file operation must be synchronous.",
                    nameof(operation)
                );
            }
            if (!valid)
            {
                FileOperationResult<T> refused = new(default, error);
                return Task.FromResult(refused);
            }
            FunctionOperation<T> accepted = new(fullPath, operation);
            Accept(accepted);
            return accepted.source.Task;
        }

        /// <summary>Waits until every operation already accepted for the path has finished.</summary>
        /// <param name="path">Any spelling of the path. Nothing can be queued for an invalid path.</param>
        /// <param name="limit">
        /// The longest wait. Zero or less only asks. <see cref="Timeout.InfiniteTimeSpan"/> has no limit.
        /// </param>
        /// <returns>False if operations remain. They still run.</returns>
        /// <remarks>
        /// Returns false at once when called by an operation for the same path, which cannot outlast itself.
        /// Use a finite limit when an operation waits for another path, or on the main thread when an
        /// operation needs that thread.
        /// </remarks>
        public static bool TryWait(string path, TimeSpan limit)
        {
            if (!TryNormalize(path, out string fullPath, out _))
            {
                return true;
            }
            Operation last;
            lock (LastOperations)
            {
                if (!LastOperations.TryGetValue(fullPath, out last))
                {
                    return true;
                }
            }
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            return false;
#else
            if (LatestWriteFilePathOrder.PathComparer.Equals(_runningPath, fullPath))
            {
                return false;
            }
            TimeSpan wait = limit;
            if (MaximumWait < limit)
            {
                wait = Timeout.InfiniteTimeSpan;
            }
            else if (limit < TimeSpan.Zero && limit != Timeout.InfiniteTimeSpan)
            {
                wait = TimeSpan.Zero;
            }
            return last.Completion.Wait(wait);
#endif
        }

        private static bool TryValidate(
            string path,
            Delegate operation,
            out string fullPath,
            out Exception error
        )
        {
            if (operation == null)
            {
                fullPath = null;
                error = new ArgumentNullException(nameof(operation));
                return false;
            }
            return TryNormalize(path, out fullPath, out error);
        }

        private static bool TryNormalize(string path, out string fullPath, out Exception error)
        {
            try
            {
                fullPath = LatestWriteFile.NormalizePath(path);
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                fullPath = null;
                error = exception;
                return false;
            }
        }

#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
        private static void Accept(Operation operation)
        {
            lock (LastOperations)
            {
                string path = operation.path;
                bool outermost = !LastOperations.ContainsKey(path);
                if (outermost)
                {
                    LastOperations.Add(path, operation);
                }
                operation.Run();
                if (outermost)
                {
                    LastOperations.Remove(path);
                }
            }
        }
#else
        private static void Accept(Operation operation)
        {
            bool pooled;
            lock (LastOperations)
            {
                string path = operation.path;
                if (LastOperations.TryGetValue(path, out Operation last))
                {
                    last.next = operation;
                    LastOperations[path] = operation;
                    return;
                }
                ThreadPool.GetMinThreads(out int readyWorkers, out _);
                pooled = LastOperations.Count < readyWorkers / 2;
                LastOperations.Add(path, operation);
            }
            if (!pooled && TryStartDedicatedWorker(operation))
            {
                return;
            }
            // If no thread could start, the pool runs the operation as soon as it has one.
            ThreadPool.UnsafeQueueUserWorkItem(PooledWorker, operation);
        }

        private static bool TryStartDedicatedWorker(Operation operation)
        {
            // A worker serves every caller of its path, so it must not carry the first one's async state.
            bool restoreFlow = !ExecutionContext.IsFlowSuppressed();
            if (restoreFlow)
            {
                ExecutionContext.SuppressFlow();
            }
            try
            {
                Thread worker = new(DedicatedWorker)
                {
                    IsBackground = true,
                    Name = nameof(FileOperationQueue),
                };
                worker.Start(operation);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (restoreFlow)
                {
                    ExecutionContext.RestoreFlow();
                }
            }
        }

        private static void RunOperations(object firstOperation)
        {
            Operation operation = (Operation)firstOperation;
            string path = operation.path;
            _runningPath = path;
            while (operation != null)
            {
                operation.Run();
                lock (LastOperations)
                {
                    Operation next = operation.next;
                    // The thread may keep its first operation alive, so finished ones must not stay linked.
                    operation.next = null;
                    operation = next;
                    if (operation == null)
                    {
                        LastOperations.Remove(path);
                    }
                }
            }
            _runningPath = null;
        }
#endif

        private abstract class Operation
        {
            internal abstract Task Completion { get; }

            internal readonly string path;
#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
            internal Operation next;
#endif

            protected Operation(string path)
            {
                this.path = path;
            }

            internal abstract void Run();
        }

        private sealed class ActionOperation : Operation
        {
            internal override Task Completion => source.Task;

            internal readonly TaskCompletionSource<FileOperationResult> source = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            private Action<string> _action;

            internal ActionOperation(string path, Action<string> action)
                : base(path)
            {
                _action = action;
            }

            internal override void Run()
            {
                Action<string> action = _action;
                _action = null;
                FileOperationResult result;
                try
                {
                    action(path);
                    result = FileOperationResult.Success;
                }
                catch (Exception exception)
                {
                    result = new FileOperationResult(exception);
                }
                source.SetResult(result);
            }
        }

        private sealed class FunctionOperation<T> : Operation
        {
            internal override Task Completion => source.Task;

            internal readonly TaskCompletionSource<FileOperationResult<T>> source = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            private Func<string, T> _function;

            internal FunctionOperation(string path, Func<string, T> function)
                : base(path)
            {
                _function = function;
            }

            internal override void Run()
            {
                Func<string, T> function = _function;
                _function = null;
                FileOperationResult<T> result;
                try
                {
                    T value = function(path);
                    result = new FileOperationResult<T>(value, null);
                }
                catch (Exception exception)
                {
                    result = new FileOperationResult<T>(default, exception);
                }
                source.SetResult(result);
            }
        }
    }
}
