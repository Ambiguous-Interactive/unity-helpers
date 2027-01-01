// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>Runs every requested file operation in order for each path and reports each result.</summary>
    /// <remarks>
    /// Operations for one normalized path run one at a time in the order they were requested, whoever
    /// requests them. Other paths do not wait for them. Tasks never fault: a refused request or a
    /// throwing operation is a failed result, and later operations still run.
    /// Each busy path uses one background thread, so group the work for hundreds of files into fewer
    /// operations. Work still queued when the player quits is lost.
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
        private static readonly HashSet<Operation> Refusing = new();
        private static readonly TimeSpan MaximumWait = TimeSpan.FromMilliseconds(int.MaxValue);

        [ThreadStatic]
        private static string _runningPath;
#endif

        /// <summary>Queues an operation that receives the normalized full path.</summary>
        /// <returns>A task that never faults and completes after the operation ends.</returns>
        /// <remarks>
        /// Inside an operation, do not block on the task of a later operation for the same path. Restore
        /// thread state you change, such as the culture, because a later operation can use the thread.
        /// Do not pass an <c>async void</c> method. It ends before its work does, and is not detected.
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
        /// Operations are synchronous. One that returns a <see cref="Task"/> or <see cref="ValueTask"/>,
        /// such as an async lambda, is refused because it would end before its work does. Other awaitable
        /// types are not detected.
        /// </remarks>
        public static Task<FileOperationResult<T>> Enqueue<T>(
            string path,
            Func<string, T> operation
        )
        {
            return Enqueue(path, operation, static (value, error) =>
                new FileOperationResult<T>(value, error)
            );
        }

        private static Task<TResult> Enqueue<T, TResult>(
            string path,
            Func<string, T> operation,
            Func<T, Exception, TResult> makeResult
        )
        {
            bool valid = TryValidate(path, operation, out string fullPath, out Exception error);
            if (valid && IsTask(typeof(T)))
            {
                valid = false;
                error = new ArgumentException(
                    "A queued file operation must be synchronous.",
                    nameof(operation)
                );
            }
            if (!valid)
            {
                return Task.FromResult(makeResult(default, error));
            }
            FunctionOperation<T, TResult> accepted = new(fullPath, operation, makeResult);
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
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
            lock (LastOperations)
            {
                return !LastOperations.ContainsKey(fullPath);
            }
#else
            Task completion;
            List<Task> overlapping = null;
            lock (LastOperations)
            {
                completion = LastOperations.TryGetValue(fullPath, out Operation last)
                    ? last.Completion
                    : null;
                foreach (Operation pending in Refusing)
                {
                    if (LatestWriteFilePathOrder.PathComparer.Equals(fullPath, pending.path))
                    {
                        if (completion == null)
                        {
                            completion = pending.Completion;
                        }
                        else
                        {
                            overlapping ??= new List<Task> { completion };
                            overlapping.Add(pending.Completion);
                        }
                    }
                }
            }
            if (completion == null)
            {
                return true;
            }
            if (LatestWriteFilePathOrder.PathComparer.Equals(_runningPath, fullPath))
            {
                return false;
            }
            // Wait directly. A WhenAll continuation can be stuck behind blocked pool workers.
            Task[] tasks = overlapping?.ToArray();
            if (limit == Timeout.InfiniteTimeSpan)
            {
                return Wait(limit);
            }
            // One wait cannot be longer than MaximumWait.
            long started = Stopwatch.GetTimestamp();
            TimeSpan remaining = limit;
            while (MaximumWait < remaining)
            {
                if (Wait(MaximumWait))
                {
                    return true;
                }
                remaining = limit - StopwatchTimestamp.Since(started);
            }
            return Wait(remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining);

            bool Wait(TimeSpan duration)
            {
                return tasks == null ? completion.Wait(duration) : Task.WaitAll(tasks, duration);
            }
#endif
        }

        internal static Task<FileOperationResult<T>> EnqueueWorker<T>(
            string path,
            Func<string, string> resolve,
            CancellationToken cancellationToken,
            Func<string, Func<T>> prepare
        )
        {
            return EnqueueWorker(path, resolve, cancellationToken, prepare, static (value, error) =>
                new FileOperationResult<T>(value, error)
            );
        }

        // Complete the public result on the worker before path waiters can observe completion.
        internal static Task<TResult> EnqueueWorker<T, TResult>(
            string path,
            Func<string, string> resolve,
            CancellationToken cancellationToken,
            Func<string, Func<T>> prepare,
            Func<T, Exception, TResult> makeResult
        )
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
#if SINGLE_THREADED || (UNITY_WEBGL && !UNITY_EDITOR)
                throw new PlatformNotSupportedException("Background file access requires threads.");
#else
                // Bind relative paths and mutable inputs before returning. Only the queue key drops trailing separators.
                string fullPath = resolve(path);
                Func<T> operation = prepare(fullPath);
                return Enqueue(
                    fullPath,
                    _ =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return operation();
                    },
                    makeResult
                );
#endif
            }
            catch (Exception error)
            {
                return Task.FromResult(makeResult(default, error));
            }
        }

        private static bool IsTask(Type type)
        {
            return typeof(Task).IsAssignableFrom(type)
                || type == typeof(ValueTask)
                || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>));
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

        private static bool IsSeparator(char value)
        {
            return value == Path.DirectorySeparatorChar || value == Path.AltDirectorySeparatorChar;
        }

        private static bool TryNormalize(string path, out string fullPath, out Exception error)
        {
            try
            {
                string normalized = LatestWriteFile.NormalizePath(path);
                // "folder" and "folder/" are one path, but the separator of a root belongs to it.
                int length = normalized.Length;
                int rootLength = Path.GetPathRoot(normalized).Length;
                while (rootLength < length && IsSeparator(normalized[length - 1]))
                {
                    --length;
                }
                fullPath = normalized.Substring(0, length);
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
            lock (LastOperations)
            {
                string path = operation.path;
                if (LastOperations.TryGetValue(path, out Operation last))
                {
                    last.next = operation;
                    LastOperations[path] = operation;
                    return;
                }
                LastOperations.Add(path, operation);
            }
            /*
                The thread pool runs an operation only when it has a free thread, so pool threads that
                wait for an operation could keep it from starting. It is used only if no thread starts.
            */
            if (TryStartWorker(operation))
            {
                return;
            }
            Exception refusal;
            try
            {
                if (ThreadPool.UnsafeQueueUserWorkItem(RunOperations, operation))
                {
                    return;
                }
                refusal = new InvalidOperationException("No worker accepted the file operation.");
            }
            catch (Exception error)
            {
                refusal = error;
            }

            // A retry can start as soon as the first refusal is observed. Waiters still need the old tail.
            Operation lastRejected;
            lock (LastOperations)
            {
                if (!LastOperations.Remove(operation.path, out lastRejected))
                {
                    lastRejected = operation;
                }
                Refusing.Add(lastRejected);
            }
            try
            {
                while (operation != null)
                {
                    Operation next = operation.next;
                    operation.next = null;
                    operation.Refuse(refusal);
                    operation = next;
                }
            }
            finally
            {
                lock (LastOperations)
                {
                    Refusing.Remove(lastRejected);
                }
            }
        }

        private static bool TryStartWorker(Operation operation)
        {
            // A worker serves every caller of its path, so it must not carry the first one's async state.
            bool restoreFlow = false;
            try
            {
                if (!ExecutionContext.IsFlowSuppressed())
                {
                    ExecutionContext.SuppressFlow();
                    restoreFlow = true;
                }
                Thread worker = new(RunDedicatedWorker)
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

        private static void RunDedicatedWorker(object firstOperation)
        {
            try
            {
                RunOperations(firstOperation);
            }
            finally
            {
                DisposalLeases.ReturnThreadSlots();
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

            internal abstract void Refuse(Exception error);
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

            internal override void Refuse(Exception error)
            {
                _action = null;
                FileOperationResult result = new(error);
                source.SetResult(result);
            }
        }

        private sealed class FunctionOperation<T, TResult> : Operation
        {
            internal override Task Completion => source.Task;

            internal readonly TaskCompletionSource<TResult> source = new(
                TaskCreationOptions.RunContinuationsAsynchronously
            );

            private readonly Func<T, Exception, TResult> _makeResult;
            private Func<string, T> _function;

            internal FunctionOperation(
                string path,
                Func<string, T> function,
                Func<T, Exception, TResult> makeResult
            )
                : base(path)
            {
                _function = function;
                _makeResult = makeResult;
            }

            internal override void Run()
            {
                Func<string, T> function = _function;
                _function = null;
                T value;
                try
                {
                    value = function(path);
                }
                catch (Exception exception)
                {
                    Refuse(exception);
                    return;
                }
                source.SetResult(_makeResult(value, null));
            }

            internal override void Refuse(Exception error)
            {
                _function = null;
                source.SetResult(_makeResult(default, error));
            }
        }
    }
}
