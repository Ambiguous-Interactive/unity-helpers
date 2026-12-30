// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;
    using System.Runtime.CompilerServices;
    using System.Text.RegularExpressions;
    using System.Threading;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [SuppressMessage("ReSharper", "AccessToModifiedClosure")]
    public sealed class UnityLogTagFormatterEdgeTests : CommonTestBase
    {
        private static void ExpectLogContaining(string value)
        {
            LogAssert.Expect(LogType.Log, new Regex(Regex.Escape(value)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void UnknownTagFallsBack(bool pretty)
        {
            /*
                The logger is compiled out in non-development players, making log-count assertions unmeasurable
                there.
            */
            if (!IsWallstopLogCompiledIn(LogType.Log))
            {
                Assert.Ignore("Package logging is compiled out in this build.");
            }

            GameObject go = Track(
                new GameObject(nameof(UnknownTagFallsBack), typeof(SpriteRenderer))
            );

            int logCount = 0;
            Exception exception = null;
            Action<string> assertion = null;
            Application.logMessageReceived += HandleMessageReceived;

            try
            {
                int expectedLogCount = 0;
                assertion = message =>
                {
                    if (pretty)
                    {
                        Assert.IsTrue(message.Contains(nameof(UnknownTagFallsBack)), message);
                        Assert.IsTrue(message.Contains(nameof(GameObject)), message);
                        Assert.IsTrue(message.Contains("Hello world"), message);
                    }
                    else
                    {
                        Assert.AreEqual("Hello world", message);
                    }
                };

                ExpectLogContaining("Hello world");
                go.Log($"Hello {"world":does_not_exist}", pretty: pretty);
                Assert.AreEqual(++expectedLogCount, logCount);
                Assert.IsTrue(exception == null, exception?.ToString());
            }
            finally
            {
                Application.logMessageReceived -= HandleMessageReceived;
            }

            return;

            void HandleMessageReceived(string message, string stackTrace, LogType type)
            {
                ++logCount;
                try
                {
                    assertion?.Invoke(message);
                }
                catch (Exception e)
                {
                    exception = e;
                    throw;
                }
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RepeatedSeparatorsAreIgnored(bool pretty)
        {
            if (!IsWallstopLogCompiledIn(LogType.Log))
            {
                Assert.Ignore("Package logging is compiled out in this build.");
            }

            GameObject go = Track(
                new GameObject(nameof(RepeatedSeparatorsAreIgnored), typeof(SpriteRenderer))
            );

            int logCount = 0;
            Exception exception = null;
            Action<string> assertion = null;
            Application.logMessageReceived += HandleMessageReceived;

            try
            {
                int expectedLogCount = 0;
                assertion = message =>
                {
                    if (pretty)
                    {
                        Assert.IsTrue(
                            message.Contains(nameof(RepeatedSeparatorsAreIgnored)),
                            message
                        );
                        Assert.IsTrue(message.Contains(nameof(GameObject)), message);
                        Assert.IsTrue(message.Contains("<b>value</b>"), message);
                    }
                    else
                    {
                        Assert.AreEqual("<b>value</b>", message);
                    }
                };

                ExpectLogContaining("<b>value</b>");
                go.Log($"{"value":b,,,,,}", pretty: pretty);
                Assert.AreEqual(++expectedLogCount, logCount);
                Assert.IsTrue(exception == null, exception?.ToString());
            }
            finally
            {
                Application.logMessageReceived -= HandleMessageReceived;
            }

            return;

            void HandleMessageReceived(string message, string stackTrace, LogType type)
            {
                ++logCount;
                try
                {
                    assertion?.Invoke(message);
                }
                catch (Exception e)
                {
                    exception = e;
                    throw;
                }
            }
        }

        /// <remarks>
        /// The stack trace is the entire cost of a repeated diagnostic: Unity captures one for every
        /// log whose type is configured ScriptOnly, and that capture measured 178.4 us of a 178.4 us
        /// call on 6000.4.6f1, against 13.3 us for the same message without it (#564). What must not
        /// change is the message, so both halves are asserted: the rendered text is identical, and
        /// only the delivered stack differs.
        /// The default case is the CONTROL, and it decides whether this platform can be measured at
        /// all -- a build with stack traces switched off delivers an empty stack for BOTH cases, and
        /// asserting the subject there would be the absence of a measurement rather than a pass.
        /// </remarks>
        [Test]
        public void SuppressingTheStackTraceKeepsTheMessage()
        {
            UnityLogTagFormatter formatter = new();
            string message = nameof(SuppressingTheStackTraceKeepsTheMessage);

            string capturedStack = null;
            string capturedCondition = null;
            void Capture(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Error && condition.Contains(message))
                {
                    capturedCondition = condition;
                    capturedStack = stackTrace;
                }
            }

            Application.logMessageReceived += Capture;
            try
            {
                ExpectError(LogType.Error, new Regex($"(?s).*{message}.*"));
                string withStack = formatter.LogError(
                    $"{message}",
                    context: null,
                    e: null,
                    pretty: false
                );
                string controlStack = capturedStack;
                string controlCondition = capturedCondition;

                if (string.IsNullOrEmpty(controlStack))
                {
                    Assert.Ignore(
                        "This build delivers no stack trace for an error log, so suppressing one is not observable here."
                    );
                }

                capturedStack = null;
                capturedCondition = null;

                ExpectError(LogType.Error, new Regex($"(?s).*{message}.*"));
                string withoutStack = formatter.LogError(
                    $"{message}",
                    context: null,
                    e: null,
                    pretty: false,
                    stackTrace: false
                );

                Assert.AreEqual(withStack, withoutStack, "The rendered message must not change.");
                Assert.AreEqual(
                    controlCondition,
                    capturedCondition,
                    "The console text must not change."
                );
                Assert.IsTrue(
                    string.IsNullOrEmpty(capturedStack),
                    $"Expected no stack trace, got: {capturedStack}"
                );
            }
            finally
            {
                Application.logMessageReceived -= Capture;
            }
        }

        [Test]
        public void ExceptionLoggingFormatsOutput()
        {
            UnityLogTagFormatter formatter = new();
            string message = nameof(ExceptionLoggingFormatsOutput);
            Exception testException = new($"{nameof(ExceptionLoggingFormatsOutput)}Boom");

            LogAssert.Expect(LogType.Log, new Regex($"(?s).*{message}.*{testException.Message}.*"));
            string logged = formatter.Log(
                $"{message}Log",
                context: null,
                e: testException,
                pretty: true
            );
            Assert.IsTrue(logged.Contains("NO_NAME[NO_TYPE]"), logged);
            Assert.IsTrue(logged.Contains($"{message}Log"), logged);
            Assert.IsTrue(logged.Contains(testException.Message), logged);

            ExpectError(LogType.Warning, new Regex($"(?s).*{message}.*{testException.Message}.*"));
            string warned = formatter.LogWarn(
                $"{message}Warning",
                context: null,
                e: testException,
                pretty: false
            );
            Assert.IsTrue(warned.Contains($"{message}Warning"), warned);
            Assert.IsTrue(warned.Contains(testException.Message), warned);

            ExpectError(LogType.Error, new Regex($"(?s).*{message}.*{testException.Message}.*"));
            string errored = formatter.LogError(
                $"{message}Error",
                context: null,
                e: testException,
                pretty: false
            );
            Assert.IsTrue(errored.Contains($"{message}Error"), errored);
            Assert.IsTrue(errored.Contains(testException.Message), errored);

            LogAssert.NoUnexpectedReceived();
        }

        [TestCase("b", "<b>Warning</b>")]
        [TestCase("italic", "<i>Warning</i>")]
        public void EnumTagDeliversOneMessageAtEachSeverity(string tag, string editorText)
        {
            UnityLogTagFormatter formatter = new();
            GameObject context = Track(
                new GameObject(nameof(EnumTagDeliversOneMessageAtEachSeverity))
            );
            FormattableString message = FormattableStringFactory.Create(
                "Level {0:" + tag + "}",
                LogType.Warning
            );
            string expected = "Level " + (Application.isEditor ? editorText : "Warning");
            CapturingLogHandler handler = new();
            ILogHandler previous = Debug.unityLogger.logHandler;
            Debug.unityLogger.logHandler = handler;
            try
            {
                formatter.Log(message, context, pretty: false);
                formatter.LogWarn(message, context, pretty: false);
                formatter.LogError(message, context, pretty: false);
                WallstopStudiosLogger.LogWarnAlways(message, context, pretty: false);
                WallstopStudiosLogger.LogErrorAlways(message, context, pretty: false);
            }
            finally
            {
                Debug.unityLogger.logHandler = previous;
            }

            CollectionAssert.AreEqual(
                new[]
                {
                    (LogType.Log, (UnityEngine.Object)context, expected),
                    (LogType.Warning, context, expected),
                    (LogType.Error, context, expected),
                    (LogType.Warning, context, expected),
                    (LogType.Error, context, expected),
                },
                handler.Messages
            );
        }

        [TestCase("BOLD", LogType.Warning, "<b>Warning</b>", "Warning")]
        [TestCase("!", LogType.Warning, "<b>Warning</b>", "Warning")]
        [TestCase("I", LogType.Warning, "<i>Warning</i>", "Warning")]
        [TestCase("_", LogType.Warning, "<i>Warning</i>", "Warning")]
        [TestCase("#red", LogType.Warning, "<color=#FF0000FF>Warning</color>", "Warning")]
        [TestCase("#notacolor", LogType.Warning, "Warning", "Warning")]
        [TestCase("size=25", LogType.Warning, "<size=25>Warning</size>", "Warning")]
        [TestCase("#,##0", LogType.Warning, "Warning", "Warning")]
        [TestCase(
            "b,color=red",
            LogType.Warning,
            "<color=#FF0000FF><b>Warning</b></color>",
            "Warning"
        )]
        [TestCase("b", 42, "<b>42</b>", "42")]
        [TestCase("bold", 42, "<b>42</b>", "42")]
        [TestCase("#00FF00", 42, "<color=#00FF00>42</color>", "42")]
        [TestCase("color=#FF4444", 42, "<color=#FF4444>42</color>", "42")]
        [TestCase("10", 42, "<size=10>42</size>", "42")]
        [TestCase("b,x", 42, "<b>42</b>", "42")]
        [TestCase("000", 7, "<size=0>7</size>", "007")]
        [TestCase("#0", 7, "7", "7")]
        [TestCase("#000", 7, "<color=#000>7</color>", "007")]
        [TestCase("#0000", 7, "<color=#0000>7</color>", "0007")]
        [TestCase("#000000", 7, "<color=#000000>7</color>", "000007")]
        [TestCase("#00000000", 7, "<color=#00000000>7</color>", "00000007")]
        [TestCase("#000", LogType.Warning, "<color=#000>Warning</color>", "Warning")]
        [TestCase("D", LogType.Warning, "2", "2")]
        [TestCase("x", LogType.Warning, "00000002", "00000002")]
        [TestCase("G", LogType.Warning, "Warning", "Warning")]
        [TestCase("X4", 255, "00FF", "00FF")]
        public void EditorOnlyTagLeavesReadableTextInPlayers(
            string tag,
            object value,
            string editorText,
            string playerText
        )
        {
            UnityLogTagFormatter formatter = new();

            string formatted = formatter.Format(tag, value, formatter);

            Assert.AreEqual(Application.isEditor ? editorText : playerText, formatted);
        }

        [Test]
        public void EditorOnlyTagLeavesReadableTextForOtherFormattableValues()
        {
            IFormattable[] values =
            {
                new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"),
                new DateTime(2026, 12, 28, 1, 2, 3, DateTimeKind.Utc),
                TimeSpan.FromSeconds(90),
                new Vector3(1f, 2f, 3f),
            };
            UnityLogTagFormatter formatter = new();

            foreach (IFormattable value in values)
            {
                string expected = Application.isEditor
                    ? $"<b>{value}</b>"
                    : value.ToString(null, CultureInfo.CurrentCulture);
                Assert.AreEqual(expected, formatter.Format("bold", value, formatter));
                Assert.AreEqual(expected, formatter.Format("b", value, formatter));
            }

            DateTime date = new(2026, 12, 28, 1, 2, 3, DateTimeKind.Utc);
            Assert.AreEqual(date.ToString(), formatter.Format("#notacolor", date, formatter));
        }

        [Test]
        public void EditorOnlyTagKeepsTheFormattingOfTheValueInPlayers()
        {
            UnityLogTagFormatter formatter = new();
            List<int> values = new() { 1, 2 };
            FormattableString nested = $"{values:json}";

            Assert.AreEqual(
                Application.isEditor ? "<b>readable</b>" : "readable",
                formatter.Format("b", new FormatOnlyValue(), formatter)
            );
            string expected = Application.isEditor ? $"<b>{nested}</b>" : "[1,2]";
#if ENABLE_IL2CPP && !UNITY_EDITOR
            try
            {
                Assert.AreEqual(expected, ((object)values).ToJson());
            }
            catch (System.Reflection.TargetInvocationException error)
                when (string.Equals(
                        error.InnerException?.GetType().FullName,
                        "System.ExecutionEngineException",
                        StringComparison.Ordinal
                    ) && error.InnerException.Message.Contains("ListOfTConverter")
                )
            {
                // Older IL2CPP players can lack generated code for the list converter.
                expected = "\"[unavailable]\"";
            }
#endif
            Assert.AreEqual(expected, formatter.Format("b", nested, formatter));
        }

        /// <summary>A failed JSON argument stays valid JSON without dropping adjacent text.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void UnavailableJsonKeepsTheRestOfTheMessage(bool textFails)
        {
            UnityLogTagFormatter formatter = new();
            UnreadableValue value = new(textFails);
            FormattableString message = $"start {value:json} end {42:json}";
            Assert.AreEqual("start \"[unavailable]\" end 42", message.ToString(formatter));
            Assert.IsFalse(value.TextRequested);
            Assert.AreEqual("{}", formatter.Format("json", null, formatter));
            Assert.AreEqual("\"next\"", formatter.Format("json", "next", formatter));
        }

        [Test]
        public void ThousandsSeparatorStillFormatsNumbersInPlayers()
        {
            UnityLogTagFormatter formatter = new();
            const int value = 1234567;

            Assert.AreEqual(
                Application.isEditor ? "1234567" : value.ToString("#,##0"),
                formatter.Format("#,##0", value, formatter)
            );
        }

        [Test]
        public void UnknownEnumFormatStillThrows()
        {
            UnityLogTagFormatter formatter = new();

            Assert.Throws<FormatException>(() =>
                formatter.Format("unknown", LogType.Warning, formatter)
            );
        }

        [Test]
        public void FailingEditorOnlyPredicateKeepsTheMessageInPlayers()
        {
            UnityLogTagFormatter formatter = new();
            formatter.AddDecoration(
                _ => throw new InvalidOperationException("Predicate failed"),
                (_, value) => value.ToString(),
                "FailingEditorTag",
                editorOnly: true
            );

            if (Application.isEditor)
            {
                Assert.Throws<InvalidOperationException>(() =>
                    formatter.Format("X4", 255, formatter)
                );
                return;
            }

            Assert.AreEqual("00FF", formatter.Format("X4", 255, formatter));
            Assert.AreEqual("Warning", formatter.Format("b", LogType.Warning, formatter));
        }

        [TestCase(true, TestName = "NestedFormat.EditorOnlyPredicate")]
        [TestCase(false, TestName = "NestedFormat.Predicate")]
        public void APredicateCanFormatTextWithTheSameFormatter(bool editorOnly)
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);
            List<string> nested = new();
            formatter.AddDecoration("badge", value => $"[{value}]", "Badge");
            formatter.AddDecoration(
                key =>
                {
                    if (string.Equals(key, "outer", StringComparison.Ordinal))
                    {
                        nested.Add(formatter.Format("badge", 1, formatter));
                    }

                    return false;
                },
                (_, value) => value.ToString(),
                "FormatsText",
                editorOnly: editorOnly
            );

            Assert.AreEqual("[255]", formatter.Format("badge,outer", 255, formatter));
            CollectionAssert.AreEqual(new[] { "[1]" }, nested);
            Assert.AreEqual("00FF", formatter.Format("X4", 255, formatter));
        }

        [TestCase(true, TestName = "NestedFormat.EditorOnlyFormat")]
        [TestCase(false, TestName = "NestedFormat.Format")]
        public void ATagCanFormatTextWithTheSameFormatter(bool editorOnly)
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);
            formatter.AddDecoration("badge", value => $"[{value}]", "Badge");
            formatter.AddDecoration(
                "outer",
                value => formatter.Format("badge", 1, formatter) + value,
                "FormatsText",
                editorOnly: editorOnly
            );

            string expected = editorOnly && !Application.isEditor ? "[255]" : "[[1]255]";
            Assert.AreEqual(expected, formatter.Format("outer,badge", 255, formatter));
            Assert.AreEqual(expected, formatter.Format("outer,badge", 255, formatter));
        }

        [Test]
        public void EditorOnlyCustomTagOwnsItsKeyInPlayers()
        {
            UnityLogTagFormatter formatter = new();
            formatter.AddDecoration("x", value => $"<X>{value}</X>", "EditorHex", editorOnly: true);
            formatter.AddDecoration("badge", value => $"[{value}]", "Badge");

            Assert.AreEqual(
                Application.isEditor ? "<X>255</X>" : "255",
                formatter.Format("x", 255, formatter)
            );
            Assert.AreEqual(
                Application.isEditor ? "[<b>Warning</b>]" : "[Warning]",
                formatter.Format("b,badge", LogType.Warning, formatter)
            );
        }

        [Test]
        public void CustomDecorationPriorityControlsOrder()
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);

            formatter.AddDecoration(
                predicate: x => string.Equals(x, "x", StringComparison.OrdinalIgnoreCase),
                format: (_, v) => $"<A>{v}</A>",
                tag: "A",
                priority: 10,
                editorOnly: false,
                force: true
            );

            formatter.AddDecoration(
                predicate: x => string.Equals(x, "x", StringComparison.OrdinalIgnoreCase),
                format: (_, v) => $"<B>{v}</B>",
                tag: "B",
                priority: -10,
                editorOnly: false,
                force: true
            );

            ExpectLogContaining("<A><B>value</B></A>");
            string formatted = formatter.Log($"{"value":x}", pretty: false);
            Assert.AreEqual("<A><B>value</B></A>", formatted);
        }

        [Test]
        public void ForceOverrideMovesPriority()
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);

            formatter.AddDecoration(
                match: "demo",
                format: v => $"<P5>{v}</P5>",
                tag: "Demo",
                priority: 5,
                editorOnly: false,
                force: true
            );
            ExpectLogContaining("<P5>value</P5>");
            string formatted = formatter.Log($"{"value":demo}", pretty: false);
            Assert.AreEqual("<P5>value</P5>", formatted);

            formatter.AddDecoration(
                match: "demo",
                format: v => $"<P1>{v}</P1>",
                tag: "Demo",
                priority: 1,
                editorOnly: false,
                force: true
            );
            ExpectLogContaining("<P1>value</P1>");
            formatted = formatter.Log($"{"value":demo}", pretty: false);
            Assert.AreEqual("<P1>value</P1>", formatted);
        }

        [Test]
        public void ForceOverrideAtSamePriorityReplacesFormatter()
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);

            formatter.AddDecoration(
                match: "demo",
                format: value => $"<Initial>{value}</Initial>",
                tag: "Demo",
                priority: 3,
                editorOnly: false,
                force: true
            );
            formatter.AddDecoration(
                match: "demo",
                format: value => $"<Updated>{value}</Updated>",
                tag: "Demo",
                priority: 3,
                editorOnly: false,
                force: true
            );

            ExpectLogContaining("<Updated>value</Updated>");
            string formatted = formatter.Log($"{"value":demo}", pretty: false);
            Assert.AreEqual("<Updated>value</Updated>", formatted);
        }

        [Test]
        public void DuplicateTagWithoutForceReturnsFalse()
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);

            bool firstResult = formatter.AddDecoration(
                match: "demo",
                format: value => $"<Initial>{value}</Initial>",
                tag: "Demo",
                priority: 0,
                editorOnly: false,
                force: false
            );
            Assert.IsTrue(firstResult);

            bool secondResult = formatter.AddDecoration(
                match: "demo",
                format: value => $"<Ignored>{value}</Ignored>",
                tag: "Demo",
                priority: 10,
                editorOnly: false,
                force: false
            );
            Assert.IsFalse(secondResult);

            ExpectLogContaining("<Initial>value</Initial>");
            string formatted = formatter.Log($"{"value":demo}", pretty: false);
            Assert.AreEqual("<Initial>value</Initial>", formatted);
        }

        [Test]
        public void RemoveDecorationRemovesFormatter()
        {
            UnityLogTagFormatter formatter = new(createDefaultDecorators: false);

            formatter.AddDecoration(
                match: "demo",
                format: value => $"<Removed>{value}</Removed>",
                tag: "Demo",
                priority: 0,
                editorOnly: false,
                force: true
            );

            bool removed = formatter.RemoveDecoration(
                "Demo",
                out DecorationEntry removedDecoration
            );

            Assert.IsTrue(removed);
            Assert.AreEqual("Demo", removedDecoration.Tag);

            ExpectLogContaining("value");
            string formatted = formatter.Log($"{"value":demo}", pretty: false);
            Assert.AreEqual("value", formatted);
        }

        [Test]
        public void PrettyLogOmitsMainThreadMetadata()
        {
            UnityLogTagFormatter formatter = new();

            ExpectLogContaining("Hello");
            string logged = formatter.Log($"Hello", pretty: true);

            StringAssert.DoesNotMatch(@"\|(unity|editor)-main#\d+\|", logged);
            StringAssert.IsMatch(@"^\d+(\.\d+)?\|NO_NAME\[NO_TYPE\]\|Hello$", logged);
        }

        [Test]
        public void PrettyLogIncludesWorkerThreadMetadata()
        {
            using ManualResetEventSlim completed = new(false);

            string loggedMessage = null;
            int workerThreadId = -1;
            ExpectLogContaining("Worker");
            Thread worker = new(() =>
            {
                UnityLogTagFormatter workerFormatter = new();
                workerThreadId = Thread.CurrentThread.ManagedThreadId;
                loggedMessage = workerFormatter.Log($"Worker", pretty: true);
                completed.Set();
            })
            {
                IsBackground = true,
            };

            try
            {
                worker.Start();
                Assert.IsTrue(
                    completed.Wait(TimeSpan.FromSeconds(5)),
                    "Timed out waiting for worker thread log."
                );
                worker.Join();

                Assert.IsTrue(loggedMessage != null, "Worker log was not captured.");
                StringAssert.Contains($"worker#{workerThreadId}", loggedMessage);
            }
            finally
            {
                if (worker.IsAlive)
                {
                    worker.Join();
                }
            }
        }

        private sealed class UnreadableValue : System.Collections.IEnumerable
        {
            internal bool TextRequested { get; private set; }

            private readonly bool _textFails;

            internal UnreadableValue(bool textFails)
            {
                _textFails = textFails;
            }

            public System.Collections.IEnumerator GetEnumerator()
            {
                throw new InvalidOperationException("Cannot enumerate.");
            }

            public override string ToString()
            {
                TextRequested = true;
                return _textFails ? throw new InvalidOperationException("No text.") : "readable";
            }
        }

        private sealed class FormatOnlyValue : IFormattable
        {
            public string ToString(string format, IFormatProvider formatProvider)
            {
                return "readable";
            }
        }

        private sealed class CapturingLogHandler : ILogHandler
        {
            internal List<(LogType, UnityEngine.Object, string)> Messages { get; } = new();

            public void LogFormat(
                LogType logType,
                UnityEngine.Object context,
                string format,
                params object[] args
            )
            {
                Messages.Add((logType, context, string.Format(format, args)));
            }

            public void LogException(Exception exception, UnityEngine.Object context)
            {
                Messages.Add((LogType.Exception, context, exception.ToString()));
            }
        }
    }
}
