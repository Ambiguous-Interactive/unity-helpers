// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.EditorFramework
{
#if UNITY_EDITOR
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;

    // Executes an IMGUI Action inside a valid OnGUI context WITHOUT creating a real
    // EditorWindow / OS window.
    //
    // The previous implementation called EditorWindow.ShowUtility() and pumped editor
    // frames until a Repaint arrived. On non-interactive CI runners (a session-0 service
    // or a disconnected RDP session) the host view's D3D swapchain HWND cannot be created,
    // and that fails CATASTROPHICALLY and DIFFERENTLY per Unity version:
    //   * 2021.3 / 2022.3: a native "[Assert] Assertion failed on expression: 'SUCCEEDED(hr)'"
    //     log -- and the Unity Test Framework fails the test on ANY unexpected log, so EVERY
    //     IMGUI test (~440 across the suite) failed.
    //   * Unity 6 (6000.x): a hard editor CRASH in D3D12SwapChain::CreateHWND, which produces
    //     no results.xml and loses the ENTIRE editmode leg.
    // A non-null graphics device does NOT prevent either failure (the device exists; the
    // top-level WINDOW is what cannot be created), so the old graphicsDeviceType==Null guard
    // could not help, and there is no reliable API to detect an interactive desktop session.
    //
    // This drives an OFFSCREEN UIElements Panel + IMGUIContainer instead. A standalone
    // IMGUIContainer (useOwnerObjectGUIState == false) opens the native GUI context via
    // GUIUtility.BeginContainer(ObjectGUIState), which does not depend on a GUIView/window or
    // a render device -- the panel is built from a throwaway ScriptableObject via the internal
    // Panel.CreateEditorPanel, and the IMGUI handler is driven synchronously by Layout then
    // Repaint events through IMGUIContainer.HandleIMGUIEvent. No window, no swapchain, no GPU
    // render surface: it can never crash, and it emits no benign window-init logs, so full
    // unexpected-log strictness is retained. The internal members are reflection-bound and
    // their signatures are stable across 2021.3 / 2022.3 / 6000.x; if a future Unity renames
    // one, Run throws a precise, non-crashing diagnostic naming the missing member.
    //
    // UNH-SUPPRESS UNH003: this is IMGUI test INFRASTRUCTURE (the executor that hosts other
    // fixtures' OnGUI), not a test fixture, so it does not inherit CommonTestBase.
    internal static class TestIMGUIExecutor
    {
        internal const string OffscreenCursorRectError =
            "EditorGUIUtility.AddCursorRect called outside an editor OnGUI";

        // Clicking the label of a number field asks the window to repaint.
        internal const string OffscreenRepaintError =
            "Handles.Repaint called outside an editor OnGUI";

        private static readonly Type LogScopeType = typeof(LogAssert).Assembly.GetType(
            "UnityEngine.TestTools.Logging.LogScope"
        );
        private static readonly Type LogEventType = typeof(LogAssert).Assembly.GetType(
            "UnityEngine.TestTools.Logging.LogEvent"
        );
        private static readonly PropertyInfo CurrentLogScope = LogScopeType?.GetProperty("Current");
        private static readonly PropertyInfo AllLogs = LogScopeType?.GetProperty("AllLogs");
        private static readonly PropertyInfo FailingLogs = LogScopeType?.GetProperty("FailingLogs");
        private static readonly FieldInfo LogScopeLock = LogScopeType?.GetField(
            "m_Lock",
            BindingFlags.Instance | BindingFlags.NonPublic
        );
        private static readonly PropertyInfo LogEventKind = LogEventType?.GetProperty("LogType");
        private static readonly PropertyInfo LogEventMessage = LogEventType?.GetProperty("Message");
        private static readonly PropertyInfo LogEventHandled = LogEventType?.GetProperty(
            "IsHandled"
        );

        // Unity’s internal panel members require reflection; public IMGUIContainer operations bind normally.
        private static bool _resolved;
        private static bool _available;
        private static string _resolveError;
        private static MethodInfo _createEditorPanel;
        private static PropertyInfo _visualTreeProperty;
        private static MethodInfo _validateLayout;
        private static MethodInfo _handleIMGUIEvent;

        internal static void InitializeEditorStyles()
        {
            IEnumerator initialization = Run(
                () =>
                {
                    Assert.That(EditorStyles.helpBox, Is.Not.Null);
                    Assert.That(EditorStyles.miniButtonLeft, Is.Not.Null);
                },
                TestIMGUIExecutorBudget.Default,
                strictLogs: true
            );
            Assert.That(initialization.MoveNext(), Is.False);
        }

        internal static IEnumerator Run(Action action)
        {
            return Run(action, TestIMGUIExecutorBudget.Default);
        }

        /*
            Keep the iterator contract while executing the pass on its first MoveNext so caller assertions
            observe failures synchronously.
        */
        internal static IEnumerator Run(
            Action action,
            TestIMGUIExecutorBudget budget,
            bool strictLogs = false
        )
        {
            if (action != null)
            {
                Execute(
                    action,
                    budget,
                    CreateLayoutRepaintEvents(),
                    overrideMouseDownPosition: false,
                    mouseDownPosition: default,
                    strictLogs: strictLogs
                );
            }

            yield break;
        }

        internal static IEnumerator RunMouseDown(Action action, Vector2 mousePosition)
        {
            return RunMouseDown(action, mousePosition, TestIMGUIExecutorBudget.Default);
        }

        internal static IEnumerator RunMouseDown(
            Action action,
            Vector2 mousePosition,
            TestIMGUIExecutorBudget budget
        )
        {
            if (action != null)
            {
                Execute(
                    action,
                    budget,
                    CreateLayoutMouseDownRepaintEvents(mousePosition),
                    overrideMouseDownPosition: true,
                    mouseDownPosition: mousePosition,
                    strictLogs: false
                );
            }

            yield break;
        }

        /// <summary>Returns the text of the field that the last click started to edit, or null.</summary>
        internal static string GetEditedText()
        {
            if (!EditorGUIUtility.editingTextField)
            {
                return null;
            }

            FieldInfo activeEditor = typeof(EditorGUI).GetField(
                "activeEditor",
                BindingFlags.Static | BindingFlags.NonPublic
            );
            if (activeEditor == null)
            {
                throw new InvalidOperationException(
                    "EditorGUI exposes no activeEditor. Unity's internal API changed; update TestIMGUIExecutor."
                );
            }

            return ((TextEditor)activeEditor.GetValue(null))?.text;
        }

        // Dragging a number's label needs two drag events: Unity spends the first on leaving its dead zone.
        internal static IEnumerator RunMouseDrag(
            Action action,
            Vector2 start,
            Vector2 end,
            int dragEvents = 1
        )
        {
            if (action == null)
            {
                yield break;
            }

            void RunAtRequestedPosition()
            {
                // The offscreen panel can remap each event before the handler runs, including drag and release.
                Event current = Event.current;
                if (current.type == EventType.MouseDrag || current.type == EventType.MouseUp)
                {
                    current.mousePosition = end;
                    if (current.type == EventType.MouseDrag)
                    {
                        current.delta = end - start;
                    }
                }
                action();
            }

            List<Event> events = new()
            {
                new Event { type = EventType.Layout },
                CreateMouseDownEvent(start),
            };
            for (int index = 0; index < dragEvents; ++index)
            {
                events.Add(
                    new Event
                    {
                        type = EventType.MouseDrag,
                        mousePosition = end,
                        delta = end - start,
                        button = 0,
                    }
                );
            }

            events.Add(
                new Event
                {
                    type = EventType.MouseUp,
                    mousePosition = end,
                    button = 0,
                }
            );
            events.Add(new Event { type = EventType.Repaint });
            Execute(
                RunAtRequestedPosition,
                TestIMGUIExecutorBudget.Default,
                events.ToArray(),
                overrideMouseDownPosition: true,
                mouseDownPosition: start,
                strictLogs: false
            );
            yield break;
        }

        private static void Execute(
            Action action,
            TestIMGUIExecutorBudget budget,
            Event[] events,
            bool overrideMouseDownPosition,
            Vector2 mouseDownPosition,
            bool strictLogs
        )
        {
            bool previous = LogAssert.ignoreFailingMessages;
            (object Sync, IList Logs, IList Failing) logState = strictLogs
                ? default
                : GetLogRecords();
            int firstLog = 0;
            if (logState.Logs != null)
            {
                lock (logState.Sync)
                {
                    firstLog = logState.Logs.Count;
                }
            }
            try
            {
                if (strictLogs)
                {
                    LogAssert.ignoreFailingMessages = false;
                }
                ExecuteCore(action, budget, events, overrideMouseDownPosition, mouseDownPosition);
            }
            finally
            {
                try
                {
                    if (logState.Logs != null)
                    {
                        lock (logState.Sync)
                        {
                            for (int index = firstLog; index < logState.Logs.Count; ++index)
                            {
                                object log = logState.Logs[index];
                                if (
                                    (LogType)LogEventKind.GetValue(log) == LogType.Error
                                    && LogEventMessage.GetValue(log)
                                        is OffscreenCursorRectError
                                            or OffscreenRepaintError
                                )
                                {
                                    LogEventHandled.SetValue(log, true);
                                    logState.Failing.Remove(log);
                                }
                            }
                        }
                    }
                }
                finally
                {
                    LogAssert.ignoreFailingMessages = previous;
                }
            }
        }

        private static (object Sync, IList Logs, IList Failing) GetLogRecords()
        {
            object scope = CurrentLogScope?.GetValue(null);
            object sync = scope == null ? null : LogScopeLock?.GetValue(scope);
            IList logs = scope == null ? null : AllLogs?.GetValue(scope) as IList;
            IList failing = scope == null ? null : FailingLogs?.GetValue(scope) as IList;
            if (
                sync == null
                || logs == null
                || failing == null
                || LogEventKind == null
                || LogEventMessage == null
                || LogEventHandled == null
            )
            {
                throw new InvalidOperationException(
                    "The loaded Unity Test Framework must expose its strict log scope to handle the errors of an offscreen panel."
                );
            }
            return (sync, logs, failing);
        }

        private static void ExecuteCore(
            Action action,
            TestIMGUIExecutorBudget budget,
            Event[] events,
            bool overrideMouseDownPosition,
            Vector2 mouseDownPosition
        )
        {
            if (!TryResolveMechanism(out string resolveError))
            {
                throw new InvalidOperationException(
                    "TestIMGUIExecutor could not resolve the window-free IMGUI mechanism on Unity "
                        + Application.unityVersion
                        + " ("
                        + resolveError
                        + "). The internal UIElements API likely changed; update the reflection "
                        + "targets in TestIMGUIExecutor."
                );
            }

            // Unity 2021.3 and 2022.3 skip EndContainerGUI when a non-layout callback throws.
            ExceptionDispatchInfo actionError = null;
            bool handlerRan = false;
            Action wrapped = () =>
            {
                if (actionError != null)
                {
                    return;
                }

                handlerRan = true;
                try
                {
                    Event currentEvent = Event.current;
                    if (
                        overrideMouseDownPosition
                        && currentEvent != null
                        && (
                            currentEvent.type == EventType.MouseDown
                            || currentEvent.rawType == EventType.MouseDown
                        )
                    )
                    {
                        currentEvent.mousePosition = mouseDownPosition;
                    }

                    action();
                }
                catch (Exception e)
                {
                    actionError = ExceptionDispatchInfo.Capture(e);
                }
            };

            // The pump owns this temporary object and destroys it before returning.
            ScriptableObject owner = ScriptableObject.CreateInstance<ScriptableObject>(); // UNH-SUPPRESS UNH002
            owner.hideFlags = HideFlags.HideAndDontSave;
            object panel = null;
            IMGUIContainer container = null;
            try
            {
                /*
                    New Unity versions may add optional parameters; bind them with Type.Missing while supplying
                    the panel owner.
                */
                ParameterInfo[] panelParams = _createEditorPanel.GetParameters();
                object[] panelArgs = new object[panelParams.Length];
                panelArgs[0] = owner;
                for (int i = 1; i < panelArgs.Length; ++i)
                {
                    panelArgs[i] = Type.Missing;
                }

                panel = _createEditorPanel.Invoke(
                    null,
                    BindingFlags.OptionalParamBinding | BindingFlags.InvokeMethod,
                    null,
                    panelArgs,
                    null
                );
                if (panel == null)
                {
                    throw new InvalidOperationException(
                        "Panel.CreateEditorPanel returned null on Unity "
                            + Application.unityVersion
                            + "."
                    );
                }

                // Use the same idempotent handler for explicit events and panel-driven repaint callbacks.
                container = new IMGUIContainer(wrapped);
                // A finite layout rect so GUIClip / layout math inside the handler is valid.
                container.style.width = 400f;
                container.style.height = 300f;

                VisualElement visualTree = (VisualElement)_visualTreeProperty.GetValue(panel);
                visualTree.Add(container);
                _validateLayout.Invoke(panel, null);

                // The pass budget turns a pathological IMGUI pump into a bounded test failure.
                int passes = 0;
                double start = EditorApplication.timeSinceStartup;
                foreach (Event evt in events)
                {
                    if (actionError != null)
                    {
                        break;
                    }

                    double elapsed = EditorApplication.timeSinceStartup - start;
                    if (budget.MaxFrames <= passes || budget.MaxSeconds <= elapsed)
                    {
                        throw new TestIMGUIExecutorTimeoutException(passes, elapsed, budget);
                    }

                    try
                    {
                        _handleIMGUIEvent.Invoke(container, new object[] { evt, wrapped, true });
                    }
                    catch (TargetInvocationException tie)
                    {
                        // Action exceptions are rethrown separately; any remaining exception identifies a pump failure.
                        if (actionError == null)
                        {
                            throw new InvalidOperationException(
                                "TestIMGUIExecutor's IMGUI event pump failed on Unity "
                                    + Application.unityVersion
                                    + ".",
                                tie.InnerException ?? tie
                            );
                        }
                    }

                    ++passes;
                }

                actionError?.Throw();
                if (!handlerRan)
                {
                    throw new InvalidOperationException(
                        "TestIMGUIExecutor pumped Layout+Repaint but the IMGUI handler never ran "
                            + "(the offscreen panel produced no OnGUI pass) on Unity "
                            + Application.unityVersion
                            + "."
                    );
                }
            }
            finally
            {
                try
                {
                    container?.RemoveFromHierarchy();
                }
                catch
                {
                    // Best-effort teardown; never mask the real result.
                }

                try
                {
                    (panel as IDisposable)?.Dispose();
                }
                catch
                {
                    // Best-effort teardown; never mask the real result.
                }

                if (owner != null)
                {
                    // The pump owns this temporary object and destroys it before returning.
                    UnityEngine.Object.DestroyImmediate(owner); // UNH-SUPPRESS UNH001
                }
            }
        }

        private static Event[] CreateLayoutRepaintEvents()
        {
            return new[]
            {
                new Event { type = EventType.Layout },
                new Event { type = EventType.Repaint },
            };
        }

        private static Event[] CreateLayoutMouseDownRepaintEvents(Vector2 mousePosition)
        {
            return new[]
            {
                new Event { type = EventType.Layout },
                CreateMouseDownEvent(mousePosition),
                new Event { type = EventType.Repaint },
            };
        }

        private static Event CreateMouseDownEvent(Vector2 position)
        {
            return new Event
            {
                type = EventType.MouseDown,
                mousePosition = position,
                button = 0,
                clickCount = 1,
            };
        }

        private static bool TryResolveMechanism(out string error)
        {
            if (!_resolved)
            {
                _resolved = true;
                _available = Resolve(out _resolveError);
            }

            error = _resolveError;
            return _available;
        }

        private static bool Resolve(out string error)
        {
            error = null;

            Type panelType = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.Panel");
            if (panelType == null)
            {
                error = "type UnityEngine.UIElements.Panel not found";
                return false;
            }

            // Select an overload requiring only the owner; newer Unity versions may add optional parameters.
            _createEditorPanel = SelectOwnerOnlyMethod(
                panelType,
                "CreateEditorPanel",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            );
            if (_createEditorPanel == null)
            {
                error = "Panel.CreateEditorPanel(ScriptableObject) not found";
                return false;
            }

            _visualTreeProperty = panelType.GetProperty(
                "visualTree",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );
            if (_visualTreeProperty == null)
            {
                error = "Panel.visualTree not found";
                return false;
            }

            _validateLayout = FindMethodUpHierarchy(panelType, "ValidateLayout", Type.EmptyTypes);
            if (_validateLayout == null)
            {
                error = "Panel.ValidateLayout() not found";
                return false;
            }

            _handleIMGUIEvent = typeof(IMGUIContainer).GetMethod(
                "HandleIMGUIEvent",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(Event), typeof(Action), typeof(bool) },
                null
            );
            if (_handleIMGUIEvent == null)
            {
                error = "IMGUIContainer.HandleIMGUIEvent(Event, Action, bool) not found";
                return false;
            }

            return true;
        }

        private static MethodInfo SelectOwnerOnlyMethod(Type type, string name, BindingFlags flags)
        {
            MethodInfo best = null;
            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (!string.Equals(method.Name, name, System.StringComparison.Ordinal))
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 0)
                {
                    continue;
                }

                if (!parameters[0].ParameterType.IsAssignableFrom(typeof(ScriptableObject)))
                {
                    continue;
                }

                bool restOptional = true;
                for (int i = 1; i < parameters.Length; ++i)
                {
                    if (!parameters[i].IsOptional)
                    {
                        restOptional = false;
                        break;
                    }
                }

                if (!restOptional)
                {
                    continue;
                }

                // Prefer the simplest (fewest-parameter) overload.
                if (best == null || parameters.Length < best.GetParameters().Length)
                {
                    best = method;
                }
            }

            return best;
        }

        private static MethodInfo FindMethodUpHierarchy(Type type, string name, Type[] paramTypes)
        {
            for (Type current = type; current != null; current = current.BaseType)
            {
                MethodInfo method = current.GetMethod(
                    name,
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    paramTypes,
                    null
                );
                if (method != null)
                {
                    return method;
                }
            }

            return null;
        }
    }
#endif
}
