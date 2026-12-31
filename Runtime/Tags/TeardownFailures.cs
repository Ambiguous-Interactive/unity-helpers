// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.ExceptionServices;
    using Core;
    using Core.Extension;
    using Object = UnityEngine.Object;

    /// <summary>
    /// Keeps the first callback failure across all phases of one removal or batch.
    /// Direct removals report later failures immediately. Batches defer reports until every entry was visited.
    /// </summary>
    internal struct TeardownFailures
    {
        private readonly bool _deferReports;
        private ExceptionDispatchInfo _first;
        private List<(Object context, Exception failure)> _later;

        internal TeardownFailures(bool deferReports)
            : this()
        {
            _deferReports = deferReports;
        }

        /// <summary>
        /// Keeps the first exception and attempts to report later failures through the package logger.
        /// </summary>
        /// <param name="context">The object the dropped failure is attributed to.</param>
        /// <param name="firstFailure">The failure already recorded, or <c>null</c>.</param>
        /// <param name="failure">The failure just caught, or <c>null</c>.</param>
        /// <returns>The failure to carry forward, or <c>null</c> when neither is set.</returns>
        internal static Exception KeepFirst(
            Object context,
            Exception firstFailure,
            Exception failure
        )
        {
            if (failure == null)
            {
                return firstFailure;
            }

            if (firstFailure == null)
            {
                return failure;
            }

            Report(
                context,
                $"Effect teardown raised a second exception, which is dropped in favour of the first.",
                failure
            );
            return firstFailure;
        }

        /// <summary>Reports a failure without interrupting cleanup or replacing the original exception.</summary>
        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.ErrorLogging)]
        internal static void Report(Object context, FormattableString message, Exception failure)
        {
            try
            {
                WallstopStudiosLogger.LogErrorCore(context, message, failure, pretty: true);
            }
            catch (Exception)
            {
                // Formatting the exception can itself throw. Retry without reading its details.
                try
                {
                    WallstopStudiosLogger.LogErrorCore(
                        context,
                        $"{message} Its details could not be logged.",
                        e: null,
                        pretty: false
                    );
                }
                catch (Exception)
                {
                    // A custom log handler can reject even the fallback. Teardown must continue.
                }
            }
        }

        internal void Record(Object context, Exception failure)
        {
            if (failure == null)
            {
                return;
            }
            if (_first == null)
            {
                // A later callback can throw the same object, even while returning a pool lease.
                _first = ExceptionDispatchInfo.Capture(failure);
                return;
            }

            if (_deferReports)
            {
                QueueReport(context, failure);
            }
            else
            {
                _ = KeepFirst(context, _first.SourceException, failure);
            }
        }

        internal ExceptionDispatchInfo Finish()
        {
            // A log sink can invoke gameplay code. Let it see the completed selection.
            if (_later != null)
            {
                foreach ((Object context, Exception failure) in _later)
                {
                    _ = KeepFirst(context, _first.SourceException, failure);
                }
            }

            return _first;
        }

        [System.Diagnostics.Conditional(CompilationSymbols.EnableUberLogging)]
#pragma warning disable UAC0009 // Development builds are part of the public logging contract.
        [System.Diagnostics.Conditional(CompilationSymbols.DevelopmentBuild)]
#pragma warning restore UAC0009
        [System.Diagnostics.Conditional(CompilationSymbols.Debug)]
        [System.Diagnostics.Conditional(CompilationSymbols.UnityEditor)]
        [System.Diagnostics.Conditional(CompilationSymbols.ErrorLogging)]
        private void QueueReport(Object context, Exception failure)
        {
            _later ??= new List<(Object context, Exception failure)>();
            _later.Add((context, failure));
        }
    }
}
