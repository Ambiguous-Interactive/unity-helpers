// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper.Logging
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using Extension;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;
    using Debug = UnityEngine.Debug;
    using Object = UnityEngine.Object;
#if UNITY_EDITOR
    using UnityEditor;
#endif

    public readonly struct DecorationEntry : global::System.IEquatable<DecorationEntry>
    {
        internal string Tag { get; }
        internal bool EditorOnly { get; }
        internal Func<string, bool> Predicate { get; }
        internal Func<string, object, string> Formatter { get; }

        internal DecorationEntry(
            string tag,
            bool editorOnly,
            Func<string, bool> predicate,
            Func<string, object, string> formatter
        )
        {
            Tag = tag;
            EditorOnly = editorOnly;
            Predicate = predicate;
            Formatter = formatter;
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(DecorationEntry other)
        {
            return EqualityComparer<string>.Default.Equals(Tag, other.Tag)
                && EditorOnly.Equals(other.EditorOnly)
                && EqualityComparer<Func<string, bool>>.Default.Equals(Predicate, other.Predicate)
                && EqualityComparer<Func<string, object, string>>.Default.Equals(
                    Formatter,
                    other.Formatter
                );
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is DecorationEntry other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                Tag,
                EditorOnly,
                Predicate,
                Formatter
            );
        }
    }

    /// <summary>
    /// Default supported formats:
    ///     b -> Bold text
    ///     bold -> Bold text
    ///     ! -> Bold text
    ///     i -> Italic text
    ///     italic -> Italic text
    ///     _ -> Italic text
    ///     json -> format as JSON, or plain text if serialization fails
    ///     #color-hex -> Colored text
    ///     #color-name -> Colored text
    ///     color=value -> Colored text
    ///     1-100 -> Sized text
    ///     size=1-100 -> Sized text
    /// </summary>
    public sealed class UnityLogTagFormatter : IFormatProvider, ICustomFormatter
    {
        public const char Separator = ',';

        private static readonly string NewLine = Environment.NewLine;

        private static readonly Dictionary<string, string> ColorNamesToHex = LoadColorNamesToHex();
        private static readonly Stopwatch FallbackStopwatch = Stopwatch.StartNew();
        private static int _unityMainThreadId;
        private static int _mainThreadCaptured;

        /// <summary>
        /// All currently registered decorations by tag.
        /// </summary>
        public IEnumerable<string> Decorations
        {
            get
            {
                foreach (List<DecorationEntry> entries in _matchingDecorations.Values)
                {
                    foreach (DecorationEntry entry in entries)
                    {
                        yield return entry.Tag;
                    }
                }
            }
        }

        public IReadOnlyCollection<IReadOnlyList<DecorationEntry>> MatchingDecorations =>
            _matchingDecorations.Values;

        private readonly SortedDictionary<int, List<DecorationEntry>> _matchingDecorations = new();
        private readonly Dictionary<
            int,
            PooledResource<List<DecorationEntry>>
        > _matchingDecorationLeases = new();
        private readonly Dictionary<string, (int priority, int index)> _decorationLookup = new(
            StringComparer.OrdinalIgnoreCase
        );
        private readonly StringBuilder _cachedStringBuilder = new();

        // Null while a Format call uses them.
        private List<string> _cachedDecorators;
        private HashSet<string> _cachedAppliedTags;

        public UnityLogTagFormatter()
            : this(true) { }

        /// <summary>
        /// Creates a new UnityLogTagFormatter.
        /// </summary>
        /// <param name="createDefaultDecorators">If true, applies default decorators (bold, italic, color, size, and json).</param>
        public UnityLogTagFormatter(bool createDefaultDecorators)
        {
            if (!createDefaultDecorators)
            {
                return;
            }

            AddDecoration(
                format =>
                    string.Equals(format, "b", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(format, "bold", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(format, "!", StringComparison.OrdinalIgnoreCase),
                format: (_, value) => $"<b>{value}</b>",
                tag: "Bold",
                editorOnly: true,
                force: true
            );

            AddDecoration(
                format =>
                    string.Equals(format, "i", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(format, "italic", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(format, "_", StringComparison.OrdinalIgnoreCase),
                format: (_, value) => $"<i>{value}</i>",
                tag: "Italic",
                editorOnly: true,
                force: true
            );

            AddDecoration(
                match: "json",
                format: FormatJson,
                tag: "JSON",
                editorOnly: false,
                force: true
            );

            const char colorCharCheck = '#';
            const string colorStringCheck = "color=";
            AddDecoration(
                format =>
                    format.StartsWith(colorCharCheck)
                    || format.StartsWith(colorStringCheck, StringComparison.OrdinalIgnoreCase),
                format: (format, value) =>
                {
                    string baseColor = format.StartsWith(
                        colorStringCheck,
                        StringComparison.OrdinalIgnoreCase
                    )
                        ? format.Substring(colorStringCheck.Length)
                        : format;

                    string hexCode = ColorNamesToHex.GetValueOrDefault(
                        format.StartsWith(colorCharCheck) ? format.Substring(1) : baseColor,
                        baseColor
                    );

                    // Invalid color tags render literally; omit the tag so the message remains readable.
                    return ColorUtility.TryParseHtmlString(hexCode, out Color _)
                        ? $"<color={hexCode}>{value}</color>"
                        : $"{value}";
                },
                tag: "Color",
                editorOnly: true,
                force: true
            );

            const string sizeCheck = "size=";
            AddDecoration(
                format =>
                    format.StartsWith(sizeCheck, StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(format.Substring(sizeCheck.Length), out _)
                    || int.TryParse(format, out _),
                format: (format, value) =>
                {
                    if (!int.TryParse(format, out int size))
                    {
                        size = int.Parse(format.Substring(sizeCheck.Length));
                    }
                    return $"<size={size}>{value}</size>";
                },
                tag: "Size",
                editorOnly: true,
                force: true
            );
        }

        private static Dictionary<string, string> LoadColorNamesToHex()
        {
            Dictionary<string, string> colors = new(StringComparer.OrdinalIgnoreCase);
            foreach (
                KeyValuePair<
                    string,
                    System.Reflection.PropertyInfo
                > property in ReflectionHelpers.LoadStaticPropertiesForType<Color>()
            )
            {
                if (property.Value.PropertyType == typeof(Color))
                {
                    colors.Add(property.Key, ((Color)property.Value.GetValue(null)).ToHex());
                }
            }

            return colors;
        }

        private static string FormatJson(object value)
        {
            try
            {
                return value?.ToJson() ?? "{}";
            }
            catch (Exception)
            {
                // A missing AOT converter or a failing getter must not erase the log message.
                try
                {
                    return ToSafeString(value);
                }
                catch (Exception)
                {
                    return "<unavailable>";
                }
            }
        }

        private static bool MatchesSkippedTag(in DecorationEntry entry, string key)
        {
            try
            {
                return entry.Predicate(key);
            }
            catch (Exception)
            {
                // The tag never applies in a player, so its failure must not stop the message.
                return false;
            }
        }

        // The size and color tags also match number formats such as "000", "#000" and "#,##0".
        private static bool IsNumberFormat(string key)
        {
            if (key[0] != '#')
            {
                return int.TryParse(key, out int size) && size == 0;
            }

            bool isHexColor =
                key.Length is 4 or 5 or 7 or 9
                && uint.TryParse(
                    key.AsSpan(1),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out uint color
                )
                && color != 0;
            bool isNamedColor =
                1 < key.Length
                && char.IsLetter(key[1])
                && ColorNamesToHex.ContainsKey(key.Substring(1));
            return !isHexColor && !isNamedColor;
        }

        [HideInCallstack]
        private static string FormatWithoutTags(
            string format,
            IFormattable value,
            bool isNumberFormat,
            IFormatProvider formatProvider
        )
        {
            // A date accepts any text as a format and would print the tag instead of its value.
            if (isNumberFormat && value is not (DateTime or DateTimeOffset))
            {
                try
                {
                    return value.ToString(format, formatProvider);
                }
                catch (FormatException)
                {
                    // An enum has no such format. Its plain text is still readable.
                }
            }

            return value.ToString(null, formatProvider);
        }

        [HideInCallstack]
        private static string ToSafeString(object arg)
        {
            if (arg is Object unityObj)
            {
                return unityObj != null ? unityObj.ToString() : string.Empty;
            }
            return arg?.ToString() ?? string.Empty;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void CaptureRuntimeMainThread()
        {
            CaptureUnityMainThread(Thread.CurrentThread);
        }

        [HideInCallstack]
        public object GetFormat(Type formatType)
        {
            return formatType.IsAssignableFrom(typeof(ICustomFormatter)) ? this : null;
        }

        [HideInCallstack]
        public string Format(string format, object arg, IFormatProvider formatProvider)
        {
            if (string.IsNullOrWhiteSpace(format))
            {
                return ToSafeString(arg);
            }

            // The code of a tag can format text too, and must not change the collections of this call.
            List<string> decorators = _cachedDecorators ?? new List<string>();
            HashSet<string> appliedTags = _cachedAppliedTags
                ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _cachedDecorators = null;
            _cachedAppliedTags = null;

            decorators.Clear();
            if (!format.Contains(Separator))
            {
                decorators.Add(format);
            }
            else
            {
                _cachedStringBuilder.Clear();
                foreach (char element in format)
                {
                    if (element == Separator)
                    {
                        if (0 < _cachedStringBuilder.Length)
                        {
                            decorators.Add(_cachedStringBuilder.ToString());
                            _cachedStringBuilder.Clear();
                        }
                    }
                    else
                    {
                        _cachedStringBuilder.Append(element);
                    }
                }
                if (0 < _cachedStringBuilder.Length)
                {
                    decorators.Add(_cachedStringBuilder.ToString());
                    _cachedStringBuilder.Clear();
                }
            }

            appliedTags.Clear();
            object formatted = arg;
            IFormattable formattable = arg as IFormattable;
            bool skippedTag = false;
            bool isNumberFormat = true;
            foreach (string key in decorators)
            {
                foreach (List<DecorationEntry> matchingDecoration in _matchingDecorations.Values)
                {
                    foreach (DecorationEntry entry in matchingDecoration)
                    {
                        if (entry.EditorOnly && !Application.isEditor)
                        {
                            if (formattable != null && MatchesSkippedTag(entry, key))
                            {
                                skippedTag = true;
                                isNumberFormat = isNumberFormat && IsNumberFormat(key);
                            }
                            continue;
                        }

                        if (entry.Predicate(key) && appliedTags.Add(entry.Tag))
                        {
                            formatted = entry.Formatter(key, formatted);
                        }
                    }
                }
            }

            bool decorated = 0 < appliedTags.Count;
            _cachedDecorators = decorators;
            _cachedAppliedTags = appliedTags;
            if (decorated)
            {
                return formatted.ToString();
            }

            if (skippedTag)
            {
                return FormatWithoutTags(format, formattable, isNumberFormat, this);
            }

            return formattable != null ? formattable.ToString(format, this) : ToSafeString(arg);
        }

        /// <summary>
        /// Renders and emits an informational log.
        /// </summary>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="context">The object the log is attributed to, so clicking it pings the object.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats. Unity captures a managed stack
        /// trace for every log whose type is configured <c>ScriptOnly</c> - the default for all three -
        /// measured on 6000.4.6f1 at 178.4 us against 13.3 us without it.
        /// </param>
        /// <returns>The rendered message, as it was written to the console.</returns>
        [HideInCallstack]
        public string Log(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            string rendered = Render(message, context, e, pretty);
            if (!stackTrace)
            {
                // Suppress stack capture (13.4x here) and pass the message as an argument so braces cannot become format syntax.
                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, context, "{0}", rendered);
                return rendered;
            }

            if (context != null)
            {
                Debug.Log(rendered, context);
            }
            else
            {
                Debug.Log(rendered);
            }

            return rendered;
        }

        /// <summary>
        /// Renders and emits a warning.
        /// </summary>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="context">The object the log is attributed to, so clicking it pings the object.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats. Unity captures a managed stack
        /// trace for every log whose type is configured <c>ScriptOnly</c> - the default for all three -
        /// measured on 6000.4.6f1 at 178.4 us against 13.3 us without it.
        /// </param>
        /// <returns>The rendered message, as it was written to the console.</returns>
        [HideInCallstack]
        public string LogWarn(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            string rendered = Render(message, context, e, pretty);
            if (!stackTrace)
            {
                // Suppress stack capture (13.4x here) and pass the message as an argument so braces cannot become format syntax.
                Debug.LogFormat(LogType.Warning, LogOption.NoStacktrace, context, "{0}", rendered);
                return rendered;
            }

            if (context != null)
            {
                Debug.LogWarning(rendered, context);
            }
            else
            {
                Debug.LogWarning(rendered);
            }

            return rendered;
        }

        /// <summary>
        /// Renders and emits an error.
        /// </summary>
        /// <param name="message">The interpolated message. Formatter tags such as <c>:json</c> apply.</param>
        /// <param name="context">The object the log is attributed to, so clicking it pings the object.</param>
        /// <param name="e">An optional exception to append.</param>
        /// <param name="pretty">When <see langword="true"/>, prefixes the timestamp and context.</param>
        /// <param name="stackTrace">
        /// Pass <see langword="false"/> for a diagnostic that repeats. Unity captures a managed stack
        /// trace for every log whose type is configured <c>ScriptOnly</c> - the default for all three -
        /// measured on 6000.4.6f1 at 178.4 us against 13.3 us without it.
        /// </param>
        /// <returns>The rendered message, as it was written to the console.</returns>
        [HideInCallstack]
        public string LogError(
            FormattableString message,
            Object context = null,
            Exception e = null,
            bool pretty = true,
            bool stackTrace = true
        )
        {
            string rendered = Render(message, context, e, pretty);
            if (!stackTrace)
            {
                // Suppress stack capture (13.4x here) and pass the message as an argument so braces cannot become format syntax.
                Debug.LogFormat(LogType.Error, LogOption.NoStacktrace, context, "{0}", rendered);
                return rendered;
            }

            if (context != null)
            {
                Debug.LogError(rendered, context);
            }
            else
            {
                Debug.LogError(rendered);
            }

            return rendered;
        }

#if UNITY_EDITOR
        [InitializeOnLoadMethod]
        private static void CaptureEditorMainThread()
        {
            if (Application.isPlaying)
            {
                return;
            }

            CaptureUnityMainThread(Thread.CurrentThread);
        }
#endif

        private static void EnsureMainThreadCaptured()
        {
            if (_mainThreadCaptured == 1)
            {
                return;
            }

            CaptureUnityMainThread(Thread.CurrentThread);
        }

        private static void CaptureUnityMainThread(Thread thread)
        {
            if (thread == null)
            {
                return;
            }

            _unityMainThreadId = thread.ManagedThreadId;
            Interlocked.Exchange(ref _mainThreadCaptured, 1);
        }

        private static string BuildThreadLabel()
        {
            EnsureMainThreadCaptured();
            int currentId = Thread.CurrentThread.ManagedThreadId;

            if (_mainThreadCaptured == 1 && currentId == _unityMainThreadId)
            {
                return string.Empty;
            }

            string threadName = Thread.CurrentThread.Name;
            if (!string.IsNullOrWhiteSpace(threadName))
            {
                return $"{threadName}#{currentId}";
            }

            return $"worker#{currentId}";
        }

        private static float GetTimestamp()
        {
            if (UnityMainThreadGuard.IsMainThread)
            {
                return Time.time;
            }

            return (float)FallbackStopwatch.Elapsed.TotalSeconds;
        }

        /// <summary>
        /// Attempts to add a decoration.
        /// </summary>
        /// <param name="match">An exact match for tag ("a" would correspond to ${value:a})</param>
        /// <param name="format">A formatter to apply to the matched object (typically something like <c>value =&gt; $"&lt;newFormat&gt;{value}&lt;/newFormat&gt;"</c>).</param>
        /// <param name="tag">A descriptive, unique identifier for the decoration (for example, "Bold", or "Color")</param>
        /// <param name="priority">The priority to register the decoration at. Lower values will be evaluated first.</param>
        /// <param name="editorOnly">If true, only the Unity Editor applies it. Players print the value without it.</param>
        /// <param name="force">
        ///     If true, will override any existing decorations for the same tag, regardless of priority.
        ///     If false, decorations with the same tag (compared OrdinalIgnoreCase) will cause the registration to fail.
        /// </param>
        /// <returns>True if the decoration was added, false if the decoration was not added.</returns>
        public bool AddDecoration(
            string match,
            Func<object, string> format,
            string tag = null,
            int priority = 0,
            bool editorOnly = false,
            bool force = false
        )
        {
            return AddDecoration(
                check => string.Equals(check, match, StringComparison.OrdinalIgnoreCase),
                format: (_, value) => format(value),
                tag: tag ?? match,
                priority: priority,
                editorOnly: editorOnly,
                force: force
            );
        }

        /// <summary>
        /// Attempts to add a decoration.
        /// </summary>
        /// <param name="predicate">
        ///     Tag matcher. Can be as complex as you want. For example, the default color matcher
        ///     is implemented something like tag => tag.StartsWith('#') || tag.StartsWith("color=")
        /// </param>
        /// <param name="format">
        ///     Custom formatting function. Takes in both the matched tag as well the current object to format. In
        ///     the same case of color matching, the implementation needs to be smart enough to handle the case where
        ///     the tag is "#red" or "color=red" or "color=#FF0000".
        /// </param>
        /// <param name="tag">A descriptive, unique identifier for the decoration (for example, "Bold", or "Color")</param>
        /// <param name="priority">The priority to register the decoration at. Lower values will be evaluated first.</param>
        /// <param name="editorOnly">If true, only the Unity Editor applies it. Players print the value without it.</param>
        /// <param name="force">
        ///     If true, will override any existing decorations for the same tag, regardless of priority.
        ///     If false, decorations with the same tag (compared OrdinalIgnoreCase) will cause the registration to fail.
        /// </param>
        /// <returns>True if the decoration was added, false if the decoration was not added.</returns>
        public bool AddDecoration(
            Func<string, bool> predicate,
            Func<string, object, string> format,
            string tag,
            int priority = 0,
            bool editorOnly = false,
            bool force = false
        )
        {
            if (_decorationLookup.TryGetValue(tag, out (int priority, int index) existing))
            {
                if (!force)
                {
                    return false;
                }

                if (
                    existing.priority == priority
                    && _matchingDecorations.TryGetValue(
                        priority,
                        out List<DecorationEntry> decorationsAtPriority
                    )
                )
                {
                    decorationsAtPriority[existing.index] = new DecorationEntry(
                        tag,
                        editorOnly,
                        predicate,
                        format
                    );
                    _decorationLookup[tag] = (priority, existing.index);
                    return true;
                }

                TryRemoveDecorationInternal(existing.priority, existing.index, out _);
            }

            if (
                !_matchingDecorations.TryGetValue(
                    priority,
                    out List<DecorationEntry> matchingDecorations
                )
            )
            {
                PooledResource<List<DecorationEntry>> lease = Buffers<DecorationEntry>.List.Get(
                    out matchingDecorations
                );
                _matchingDecorations[priority] = matchingDecorations;
                _matchingDecorationLeases[priority] = lease;
            }

            int indexToInsert = matchingDecorations.Count;
            matchingDecorations.Add(new DecorationEntry(tag, editorOnly, predicate, format));
            _decorationLookup[tag] = (priority, indexToInsert);
            return true;
        }

        /// <summary>
        /// Attempts to remove a decoration by its tag.
        /// </summary>
        /// <param name="tag">Tag for the decoration ("Bold", "Color", etc.)</param>
        /// <param name="decoration">The removed decoration, if one was found.</param>
        /// <returns>True if a decoration was found for that tag and removed, false otherwise.</returns>
        public bool RemoveDecoration(string tag, out DecorationEntry decoration)
        {
            if (!_decorationLookup.TryGetValue(tag, out (int priority, int index) existing))
            {
                decoration = default;
                return false;
            }

            return TryRemoveDecorationInternal(existing.priority, existing.index, out decoration);
        }

        /// <summary>Drops the tags in a format without touching the buffers of the main thread.</summary>
        /// <returns>The plain value, or null if no tag matches and the format belongs to the value.</returns>
        internal string FormatOffline(string format, object arg, IFormatProvider formatProvider)
        {
            if (string.IsNullOrWhiteSpace(format) || arg is not IFormattable formattable)
            {
                return null;
            }

            bool skippedTag = false;
            bool isNumberFormat = true;
            try
            {
                foreach (
                    string key in format.Split(Separator, StringSplitOptions.RemoveEmptyEntries)
                )
                {
                    foreach (
                        List<DecorationEntry> matchingDecoration in _matchingDecorations.Values
                    )
                    {
                        foreach (DecorationEntry entry in matchingDecoration)
                        {
                            if (entry.Predicate(key))
                            {
                                skippedTag = true;
                                isNumberFormat = isNumberFormat && IsNumberFormat(key);
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                /* A predicate can throw here, and the main thread can add or remove tags during the
                   lookup. Keep the matches found so far so the value still reaches the log. */
            }

            return skippedTag
                ? FormatWithoutTags(format, formattable, isNumberFormat, formatProvider)
                : null;
        }

        private bool TryRemoveDecorationInternal(
            int priority,
            int index,
            out DecorationEntry decoration
        )
        {
            if (
                !_matchingDecorations.TryGetValue(
                    priority,
                    out List<DecorationEntry> decorationsAtPriority
                )
            )
            {
                decoration = default;
                return false;
            }

            DecorationEntry removed = decorationsAtPriority[index];

            decorationsAtPriority.RemoveAt(index);
            _decorationLookup.Remove(removed.Tag);

            int decorationsAtPriorityCount = decorationsAtPriority.Count;
            for (int i = index; i < decorationsAtPriorityCount; ++i)
            {
                DecorationEntry entry = decorationsAtPriority[i];
                _decorationLookup[entry.Tag] = (priority, i);
            }

            if (decorationsAtPriority.Count == 0)
            {
                _matchingDecorations.Remove(priority);
                ReleasePriorityList(priority);
            }

            decoration = removed;
            return true;
        }

        private void ReleasePriorityList(int priority)
        {
            if (
                _matchingDecorationLeases.TryGetValue(
                    priority,
                    out PooledResource<List<DecorationEntry>> lease
                )
            )
            {
                lease.Dispose();
                _matchingDecorationLeases.Remove(priority);
            }
        }

        [HideInCallstack]
        private string Render(
            FormattableString message,
            Object unityObject,
            Exception e,
            bool pretty
        )
        {
            if (!pretty)
            {
                return e != null
                    ? $"{message.ToString(this)}{NewLine}    {e}"
                    : message.ToString(this);
            }

            float now = GetTimestamp();
            string threadLabel = BuildThreadLabel();
            bool hasThreadLabel = !string.IsNullOrWhiteSpace(threadLabel);
            string componentType;
            string gameObjectName;
            if (unityObject != null)
            {
                componentType = unityObject.GetType().Name;
                gameObjectName = unityObject.name;
            }
            else
            {
                componentType = "NO_TYPE";
                gameObjectName = "NO_NAME";
            }

            string contextLabel = $"{gameObjectName}[{componentType}]";
            string prefix = hasThreadLabel
                ? $"{now}|{threadLabel}|{contextLabel}"
                : $"{now}|{contextLabel}";

            return e != null
                ? $"{prefix}|{message.ToString(this)}{NewLine}    {e}"
                : $"{prefix}|{message.ToString(this)}";
        }
    }
}
