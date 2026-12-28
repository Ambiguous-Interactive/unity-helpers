// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    internal sealed class ErrorContextLogHandler : ILogHandler
    {
        internal List<UnityEngine.Object> ErrorContexts { get; } = new();
        internal string LastError { get; private set; }
        internal ILogHandler Inner { get; }

        internal ErrorContextLogHandler(ILogHandler inner)
        {
            Inner = inner;
        }

        public void LogFormat(
            LogType logType,
            UnityEngine.Object context,
            string format,
            params object[] args
        )
        {
            if (logType == LogType.Error)
            {
                ErrorContexts.Add(context);
                LastError =
                    string.Equals(format, "{0}", StringComparison.Ordinal)
                    && args is { Length: 1 }
                    && args[0] is string text
                        ? text
                        : format;
                return;
            }

            Inner.LogFormat(logType, context, format, args);
        }

        public void LogException(Exception exception, UnityEngine.Object context)
        {
            Inner.LogException(exception, context);
        }
    }
}
