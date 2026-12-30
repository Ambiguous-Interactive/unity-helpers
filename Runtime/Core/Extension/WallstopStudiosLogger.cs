// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Threading;
    using Helper;
    using Helper.Logging;
    using UnityEngine;
    using Utils;
    using Object = UnityEngine.Object;
#if !SINGLE_THREADED
    using System.Collections.Concurrent;
#endif

    /// <summary>
    /// Logs interpolated messages with an optional Unity context and per-object logging control.
    /// </summary>
    /// <remarks>
    /// The extension methods and their <c>WithContext</c> counterparts use
    /// <see cref="System.Diagnostics.ConditionalAttribute"/>. If the calling assembly defines none
    /// of UNITY_EDITOR, DEVELOPMENT_BUILD, DEBUG, ENABLE_UBERLOGGING or the relevant per-level symbol
    /// (DEBUG_LOGGING, WARN_LOGGING or ERROR_LOGGING), the compiler removes the entire call including
    /// context and argument evaluation.
    /// <para>
    /// Use <see cref="LogWarnAlways"/> and <see cref="LogErrorAlways"/> for release diagnostics.
    /// They evaluate arguments in every build. All these entry points respect global and per-object
    /// filters before offering warnings and errors to <see cref="Sink"/> on the calling thread.
    /// Remaining messages are routed to Unity for formatting and output.
    /// </para>
    /// </remarks>
    public static class WallstopStudiosLogger
    {
        private const int LogsPerCacheClean = 5;

        // During startup we may receive a worker log before Unity has supplied a main thread.
        private static bool ShouldLogOnMainThread =>
            UnityMainThreadGuard.IsInitialized && UnityMainThreadGuard.IsMainThread;

        public static readonly UnityLogTagFormatter LogInstance = new(
            createDefaultDecorators: true
        );

        private static readonly FormattableString EmptyMessage = $"";
        private static IWallstopLogSink _sink;

        [ThreadStatic]
        private static bool _handlingSink;

        // Volatile integer access publishes worker changes without a separate synchronization barrier.
        private static int LoggingEnabled = 1;
        private static int _cacheAccessCount;

        // Reads and writes share the lock so log filtering cannot race set mutation.
        private static readonly object DisabledLock = new();
        private static readonly HashSet<Object> Disabled = new(
            ReferenceIdentityComparer<Object>.Instance
        );

#if !SINGLE_THREADED
        private static readonly ConcurrentDictionary<
            Type,
            (string, Func<object, object>)[]
        > MetadataCache = new();
#else
        private static readonly Dictionary<Type, (string, Func<object, object>)[]> MetadataCache =
            new();
#endif

        /// <summary>
        /// Gets or replaces the optional sink for warnings and errors that pass the runtime filters.
        /// </summary>
        /// <remarks>
        /// Calls run synchronously on the originating thread. Replacing the sink leaves any calls
        /// already in progress alone. Use <see cref="TryClearSink"/> to detach a particular instance.
        /// Register after subsystem initialization, which clears the sink for each play session.
        /// </remarks>
        public static IWallstopLogSink Sink
        {
            get => Volatile.Read(ref _sink);
            set => Volatile.Write(ref _sink, value);
        }

        /// <summary>Detaches a sink if it is still the registered instance.</summary>
        /// <param name="sink">The instance whose registration the caller owns.</param>
        /// <returns>True if this call removed that instance, false for null or a different owner.</returns>
        public static bool TryClearSink(IWallstopLogSink sink)
        {
            return sink != null
                && ReferenceEquals(Interlocked.CompareExchange(ref _sink, null, sink), sink);
        }

        /// <summary>
        /// Globally enables logging for all Unity Objects.
        /// </summary>
        /// <param name="component">The Unity Object requesting the enable (not used, can be any Object).</param>
        /// <remarks>
        /// Thread-safe: Yes.
        /// Performance: O(1).
        /// Allocations: None.
        /// Per-object disable settings remain in effect when global logging resumes.
        /// </remarks>
        public static void GlobalEnableLogging(this Object component)
        {
            Volatile.Write(ref LoggingEnabled, 1);
        }

        public static void GlobalDisableLogging(this Object component)
        {
            Volatile.Write(ref LoggingEnabled, 0);
        }

        /// <summary>
        /// Gets whether global logging is enabled.
        /// </summary>
        public static bool IsGlobalLoggingEnabled()
        {
            return Volatile.Read(ref LoggingEnabled) != 0;
        }

        /// <summary>
        /// Sets global logging enabled/disabled without requiring an Object instance.
        /// </summary>
        public static void SetGlobalLoggingEnabled(bool enabled)
        {
            Volatile.Write(ref LoggingEnabled, enabled ? 1 : 0);
        }

        /// <summary>Enables logging for this object without changing the global switch.</summary>
        /// <param name="component">The target object. A managed null reference has no effect.</param>
        public static void EnableLogging(this Object component)
        {
            lock (DisabledLock)
            {
                _ = Disabled.Remove(component);
            }
        }

        /// <summary>Disables logging for this object without changing the global switch.</summary>
        /// <param name="component">The target object. A managed null reference has no effect.</param>
        public static void DisableLogging(this Object component)
        {
            if (ReferenceEquals(component, null))
            {
                return;
            }

            lock (DisabledLock)
            {
                _ = Disabled.Add(component);
            }
        }

        [HideInCallstack]
        public static string GenericToString(this Object component)
        {
            if (component == null)
            {
                return "null";
            }

            (string, Func<object, object>)[] metadataAccess = MetadataCache.GetOrAdd(
                component.GetType(),
                static inType =>
                {
                    FieldInfo[] fields = inType.GetFields(
                        BindingFlags.Public | BindingFlags.Instance
                    );
                    PropertyInfo[] properties = inType.GetProperties(
                        BindingFlags.Public | BindingFlags.Instance
                    );

                    using PooledResource<List<(string, Func<object, object>)>> bufferResource =
                        Buffers<(string, Func<object, object>)>.List.Get(
                            out List<(string, Func<object, object>)> buffer
                        );

                    foreach (FieldInfo field in fields)
                    {
                        buffer.Add((field.Name, ReflectionHelpers.GetFieldGetter(field)));
                    }

                    foreach (PropertyInfo property in properties)
                    {
                        buffer.Add((property.Name, ReflectionHelpers.GetPropertyGetter(property)));
                    }

                    return buffer.ToArray();
                }
            );

            // Each description needs its own buffer so concurrent objects cannot mix field values.
            using PooledResource<Dictionary<string, object>> valuesResource = DictionaryBuffer<
                string,
                object
            >.Dictionary.Get(out Dictionary<string, object> values);
            foreach ((string name, Func<object, object> access) in metadataAccess)
            {
                try
                {
                    string valueFormat = ValueFormat(access(component));
                    if (valueFormat != null)
                    {
                        values[name] = valueFormat;
                    }
                }
                catch { }
            }

            return values.ToJson();
        }

        /// <summary>
        /// Logs an informational message through the package formatter.
        /// </summary>
        /// <param name="component">The context object the log is attributed to.</param>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats -- once per object at load, or
        /// once per frame. Unity captures a managed stack trace for every log by default, measured
        /// on 6000.4.6f1 at 178.4 us against 13.3 us without it, and for a message that already
        /// names its component, field and type that stack is the same internal path every time.
        /// </param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.DebugLogging)]
        public static void Log(
            this Object component,
            FormattableString message,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogDebugCore(component, message, e, pretty, stackTrace);
        }

        /// <summary>
        /// Logs a debug message through the package formatter.
        /// </summary>
        /// <param name="component">The context object the log is attributed to.</param>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats -- once per object at load, or
        /// once per frame. Unity captures a managed stack trace for every log by default, measured
        /// on 6000.4.6f1 at 178.4 us against 13.3 us without it, and for a message that already
        /// names its component, field and type that stack is the same internal path every time.
        /// </param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.DebugLogging)]
        public static void LogDebug(
            this Object component,
            FormattableString message,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogDebugCore(component, message, e, pretty, stackTrace);
        }

        /// <summary>
        /// Logs a warning through the package formatter.
        /// </summary>
        /// <param name="component">The context object the log is attributed to.</param>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats -- once per object at load, or
        /// once per frame. Unity captures a managed stack trace for every log by default, measured
        /// on 6000.4.6f1 at 178.4 us against 13.3 us without it, and for a message that already
        /// names its component, field and type that stack is the same internal path every time.
        /// </param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.WarnLogging)]
        public static void LogWarn(
            this Object component,
            FormattableString message,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogWarnCore(component, message, e, pretty, stackTrace);
        }

        /// <summary>
        /// Logs an error through the package formatter.
        /// </summary>
        /// <param name="component">The context object the log is attributed to.</param>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats -- once per object at load, or
        /// once per frame. Unity captures a managed stack trace for every log by default, measured
        /// on 6000.4.6f1 at 178.4 us against 13.3 us without it, and for a message that already
        /// names its component, field and type that stack is the same internal path every time.
        /// </param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.ErrorLogging)]
        public static void LogError(
            this Object component,
            FormattableString message,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogErrorCore(component, message, e, pretty, stackTrace);
        }

        /// <summary>Logs an informational message with the same call-site symbols as <see cref="Log"/>.</summary>
        /// <param name="message">An interpolated message with optional formatter tags.</param>
        /// <param name="context">Optional Unity object for filtering, pretty output and Console selection.</param>
        /// <param name="e">Optional exception to include with the message.</param>
        /// <param name="pretty">Include the time and context in the Unity output.</param>
        /// <param name="stackTrace">Request a stack trace from Unity when writing to the Console.</param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.DebugLogging)]
        public static void LogWithContext(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogDebugCore(context, message, e, pretty, stackTrace);
        }

        /// <summary>Logs a debug message with the same call-site symbols as <see cref="LogDebug"/>.</summary>
        /// <param name="message">An interpolated message with optional formatter tags.</param>
        /// <param name="context">Optional Unity object for filtering, pretty output and Console selection.</param>
        /// <param name="e">Optional exception to include with the message.</param>
        /// <param name="pretty">Include the time and context in the Unity output.</param>
        /// <param name="stackTrace">Request a stack trace from Unity when writing to the Console.</param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.DebugLogging)]
        public static void LogDebugWithContext(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogDebugCore(context, message, e, pretty, stackTrace);
        }

        /// <summary>Logs a warning with the same call-site symbols as <see cref="LogWarn"/>.</summary>
        /// <param name="message">An interpolated message with optional formatter tags.</param>
        /// <param name="context">Optional Unity object for filtering, pretty output and Console selection.</param>
        /// <param name="e">Optional exception to include with the message.</param>
        /// <param name="pretty">Include the time and context in the Unity output.</param>
        /// <param name="stackTrace">Request a stack trace from Unity when writing to the Console.</param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.WarnLogging)]
        public static void LogWarnWithContext(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogWarnCore(context, message, e, pretty, stackTrace);
        }

        /// <summary>Logs an error with the same call-site symbols as <see cref="LogError"/>.</summary>
        /// <param name="message">An interpolated message with optional formatter tags.</param>
        /// <param name="context">Optional Unity object for filtering, pretty output and Console selection.</param>
        /// <param name="e">Optional exception to include with the message.</param>
        /// <param name="pretty">Include the time and context in the Unity output.</param>
        /// <param name="stackTrace">Request a stack trace from Unity when writing to the Console.</param>
        [HideInCallstack]
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.ErrorLogging)]
        public static void LogErrorWithContext(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogErrorCore(context, message, e, pretty, stackTrace);
        }

        /// <summary>Logs a warning in every build, subject to the runtime filters.</summary>
        /// <param name="message">An interpolated message with optional formatter tags.</param>
        /// <param name="context">Optional Unity object for filtering, pretty output and Console selection.</param>
        /// <param name="e">Optional exception to include with the message.</param>
        /// <param name="pretty">Include the time and context in the Unity output.</param>
        /// <param name="stackTrace">Request a stack trace from Unity when writing to the Console.</param>
        [HideInCallstack]
        public static void LogWarnAlways(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogWarnCore(context, message, e, pretty, stackTrace);
        }

        /// <summary>Logs an error in every build, subject to the runtime filters.</summary>
        /// <param name="message">An interpolated message with optional formatter tags.</param>
        /// <param name="context">Optional Unity object for filtering, pretty output and Console selection.</param>
        /// <param name="e">Optional exception to include with the message.</param>
        /// <param name="pretty">Include the time and context in the Unity output.</param>
        /// <param name="stackTrace">Request a stack trace from Unity when writing to the Console.</param>
        [HideInCallstack]
        public static void LogErrorAlways(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            LogErrorCore(context, message, e, pretty, stackTrace);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetSink()
        {
            Sink = null;
        }

        // Use unconditional cores internally: Conditional calls depend on the calling assembly symbols.
        [HideInCallstack]
        internal static void LogDebugCore(
            Object component,
            FormattableString message,
            Exception e,
            bool pretty,
            bool stackTrace = true
        )
        {
            Publish(LogType.Log, component, message, e, pretty, stackTrace);
        }

        [HideInCallstack]
        internal static void LogWarnCore(
            Object component,
            FormattableString message,
            Exception e,
            bool pretty,
            bool stackTrace = true
        )
        {
            Publish(LogType.Warning, component, message, e, pretty, stackTrace);
        }

        [HideInCallstack]
        internal static void LogErrorCore(
            Object component,
            FormattableString message,
            Exception e,
            bool pretty,
            bool stackTrace = true
        )
        {
            Publish(LogType.Error, component, message, e, pretty, stackTrace);
        }

        [HideInCallstack]
        private static void Publish(
            LogType level,
            Object context,
            FormattableString message,
            Exception exception,
            bool pretty,
            bool stackTrace
        )
        {
            if (!LoggingAllowed(context))
            {
                return;
            }

            WallstopLogRecord record = new(level, context, message ?? EmptyMessage, exception);
            if (level != LogType.Log && TryHandle(in record))
            {
                return;
            }

            if (ShouldLogOnMainThread)
            {
                WriteToUnity(in record, pretty, stackTrace);
            }
            else
            {
                DispatchToUnity(level, context, record.Message, exception, pretty, stackTrace);
            }
        }

        [HideInCallstack]
        private static bool TryHandle(in WallstopLogRecord record)
        {
            IWallstopLogSink sink = Sink;
            if (sink == null)
            {
                return false;
            }

            bool wasHandlingSink = _handlingSink;
            if (wasHandlingSink)
            {
                return false;
            }

            // A callback can log, change filters or replace itself. Hold no logger lock here.
            _handlingSink = true;
            try
            {
                return sink.TryHandle(in record);
            }
            catch (Exception)
            {
                // Keep the original diagnostic even when the reporting service fails.
                return false;
            }
            finally
            {
                _handlingSink = wasHandlingSink;
            }
        }

        [HideInCallstack]
        private static void WriteToUnity(in WallstopLogRecord record, bool pretty, bool stackTrace)
        {
            switch (record.Level)
            {
                case LogType.Warning:
                    LogInstance.LogWarn(
                        record.Message,
                        record.Context,
                        record.Exception,
                        pretty,
                        stackTrace
                    );
                    break;
                case LogType.Error:
                    LogInstance.LogError(
                        record.Message,
                        record.Context,
                        record.Exception,
                        pretty,
                        stackTrace
                    );
                    break;
                default:
                    LogInstance.Log(
                        record.Message,
                        record.Context,
                        record.Exception,
                        pretty,
                        stackTrace
                    );
                    break;
            }
        }

        // Keep the closure on the worker path. A consumed record never needs one.
        [HideInCallstack]
        private static void DispatchToUnity(
            LogType level,
            Object context,
            FormattableString pending,
            Exception exception,
            bool pretty,
            bool stackTrace
        )
        {
            if (
                !UnityMainThreadDispatcher.TryDispatchWithResult(Complete)
                && !UnityMainThreadGuard.TryPostToMainThread(() => Complete(true))
            )
            {
                Complete(false);
            }

            void Complete(bool dispatched)
            {
                /* A context can enqueue a callback and then throw during shutdown. The original
                   message is never null here. Only one of the callback and fallback can take it. */
                FormattableString message = Interlocked.Exchange(ref pending, null);
                if (message == null)
                {
                    return;
                }
                WallstopLogRecord record = new(level, context, message, exception);
                // The post can outlive delivery. Only this local record still needs its arguments.
                context = null;
                exception = null;
                if (dispatched && ShouldLogOnMainThread)
                {
                    WriteToUnity(in record, pretty, stackTrace);
                }
                else
                {
                    LogOffline(in record);
                }
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InitializeMainThread()
        {
            UnityMainThreadGuard.Capture(Thread.CurrentThread);
            lock (DisabledLock)
            {
                Disabled.Clear();
                _cacheAccessCount = 0;
            }
        }

        [HideInCallstack]
        private static string ValueFormat(object value)
        {
            if (value is Object obj)
            {
                return obj != null ? obj.name : "null";
            }
            return value?.ToString();
        }

        [HideInCallstack]
        private static bool LoggingAllowed(Object component)
        {
            if (Volatile.Read(ref LoggingEnabled) == 0)
            {
                return false;
            }

            lock (DisabledLock)
            {
                // With no disabled objects there is nothing to sweep or to look up.
                if (Disabled.Count == 0)
                {
                    return true;
                }
                if (++_cacheAccessCount < LogsPerCacheClean)
                {
                    return !Disabled.Contains(component);
                }
                _cacheAccessCount = 0;
            }

            // Unity liveness checks stay outside the lock and on the main thread.
            if (ShouldLogOnMainThread)
            {
                SweepDestroyedDisabledObjects();
            }

            lock (DisabledLock)
            {
                return !Disabled.Contains(component);
            }
        }

        /// <summary>
        /// Drops entries whose Unity object has been destroyed. Only the main thread runs it:
        /// <c>Object</c>'s <c>==</c> is a native aliveness check, so a worker asking it is asking
        /// the engine a question from the wrong thread.
        /// </summary>
        private static void SweepDestroyedDisabledObjects()
        {
            using PooledResource<List<Object>> bufferResource = Buffers<Object>.List.Get(
                out List<Object> buffer
            );
            lock (DisabledLock)
            {
                buffer.AddRange(Disabled);
            }

            using PooledResource<List<Object>> destroyedResource = Buffers<Object>.List.Get(
                out List<Object> destroyed
            );
            foreach (Object disabled in buffer)
            {
                if (disabled == null)
                {
                    destroyed.Add(disabled);
                }
            }

            if (destroyed.Count == 0)
            {
                return;
            }

            lock (DisabledLock)
            {
                foreach (Object disabled in destroyed)
                {
                    _ = Disabled.Remove(disabled);
                }
            }
        }

        private static string FormatOffline(FormattableString message)
        {
            object[] arguments = message.GetArguments();
            int argumentCount = arguments.Length;
            object[] safeArguments = null;
            for (int i = 0; i < argumentCount; ++i)
            {
                if (arguments[i] is Object unityObject)
                {
                    /* Unity's ToString reads native state. Replace just those arguments in a
                       private copy so the sink and caller retain their original references. */
                    if (safeArguments == null)
                    {
                        safeArguments = new object[argumentCount];
                        arguments.CopyTo(safeArguments, 0);
                    }
                    safeArguments[i] = $"[{unityObject.GetType().Name}]";
                }
            }
            return string.Format(
                OfflineFormatter.Instance,
                message.Format,
                safeArguments ?? arguments
            );
        }

        [HideInCallstack]
        private static void LogOffline(in WallstopLogRecord record)
        {
            try
            {
                string contextLabel = ReferenceEquals(record.Context, null)
                    ? "null"
                    : record.Context.GetType().Name;
                string formattedMessage;
                try
                {
                    formattedMessage = FormatOffline(record.Message);
                }
                catch (Exception)
                {
                    // A custom tag or argument can require the Unity formatter. Keep the template.
                    formattedMessage = record.Message.Format;
                }
                if (record.Exception != null)
                {
                    string details;
                    try
                    {
                        details = record.Exception.ToString();
                    }
                    catch (Exception)
                    {
                        details = record.Exception.GetType().Name;
                    }
                    formattedMessage = $"{formattedMessage} :: {details}";
                }

                Debug.unityLogger.Log(
                    record.Level,
                    $"[WallstopMainThreadLogger:{contextLabel}] {formattedMessage}"
                );
            }
            catch (Exception)
            {
                // A failing Unity handler must not interrupt dispatcher teardown.
            }
        }

        private sealed class OfflineFormatter : IFormatProvider, ICustomFormatter
        {
            internal static readonly OfflineFormatter Instance = new();

            public object GetFormat(Type formatType)
            {
                return formatType == typeof(ICustomFormatter) ? this : null;
            }

            public string Format(string format, object arg, IFormatProvider formatProvider)
            {
                // A null result tells string.Format to use the value's own formatting.
                return LogInstance.FormatOffline(format, arg, formatProvider);
            }
        }
    }
}
