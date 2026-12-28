// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils.WButton
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Threading;

    internal static class WButtonStateRepository
    {
        private static readonly ConditionalWeakTable<
            UnityEngine.Object,
            WButtonTargetState
        > TargetStates = new();

        // Cache the method-group delegate because Unity's C# version does not cache its conversion.
        private static readonly ConditionalWeakTable<
            UnityEngine.Object,
            WButtonTargetState
        >.CreateValueCallback StateFactory = CreateState;

        internal static WButtonTargetState GetOrCreate(UnityEngine.Object target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return TargetStates.GetValue(target, StateFactory);
        }

        private static WButtonTargetState CreateState(UnityEngine.Object target)
        {
            Type targetType = target.GetType();
            return new WButtonTargetState(targetType);
        }
    }

    internal sealed class WButtonTargetState
    {
        internal Type TargetType { get; }

        private readonly Dictionary<MethodKey, WButtonMethodState> _methodStates = new();

        internal WButtonTargetState(Type targetType)
        {
            TargetType = targetType ?? typeof(UnityEngine.Object);
        }

        internal WButtonMethodState GetOrCreateMethodState(WButtonMethodMetadata metadata)
        {
            if (metadata == null)
            {
                throw new ArgumentNullException(nameof(metadata));
            }

            MethodKey key = new(metadata.Method);
            if (_methodStates.TryGetValue(key, out WButtonMethodState state))
            {
                return state;
            }

            state = new WButtonMethodState(metadata);
            _methodStates[key] = state;
            return state;
        }
    }

    internal sealed class WButtonMethodState
    {
        internal WButtonMethodMetadata Metadata { get; }

        internal WButtonParameterState[] Parameters { get; }

        internal WButtonInvocationHandle ActiveInvocation { get; set; }

        internal List<WButtonResultEntry> History { get; } = new();

        internal bool HasHistory => 0 < History.Count;

        internal WButtonMethodState(WButtonMethodMetadata metadata)
        {
            Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
            WButtonParameterMetadata[] parameterMetadata = metadata.Parameters;
            int parameterMetadataLength = parameterMetadata == null ? 0 : parameterMetadata.Length;
            if (parameterMetadataLength == 0)
            {
                Parameters = Array.Empty<WButtonParameterState>();
            }
            else
            {
                WButtonParameterState[] states = new WButtonParameterState[parameterMetadataLength];
                for (int index = 0; index < parameterMetadataLength; ++index)
                {
                    states[index] = new WButtonParameterState(parameterMetadata[index]);
                }

                Parameters = states;
            }
        }

        internal void AddResult(WButtonResultEntry entry, int historyCapacity)
        {
            if (entry == null)
            {
                return;
            }

            History.Add(entry);
            if (0 < historyCapacity)
            {
                int overflow = History.Count - historyCapacity;
                if (0 < overflow)
                {
                    History.RemoveRange(0, overflow);
                }
            }
        }

        internal void ClearHistory()
        {
            if (!HasHistory)
            {
                return;
            }

            History.Clear();
        }
    }

    internal sealed class WButtonParameterState
    {
        internal WButtonParameterMetadata Metadata { get; }

        internal object CurrentValue { get; set; }

        internal string JsonFallback { get; set; }

        // Text typed into the elements of an array without a control of their own. Null when nobody has typed any.
        internal string[] ElementDrafts { get; set; }

        // Text of the values that nobody has typed over. Text fields read it on every event.
        private object _textSource;
        private string _text;
        private string[] _elementTexts;

        internal WButtonParameterState(WButtonParameterMetadata metadata)
        {
            Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
            CurrentValue = CreateInitialValue(metadata);
        }

        private static object CreateInitialValue(WButtonParameterMetadata metadata)
        {
            if (metadata.IsCancellationToken)
            {
                return CancellationToken.None;
            }

            if (metadata.HasDefaultValue)
            {
                return CloneIfNeeded(metadata.DefaultValue);
            }

            Type parameterType = metadata.ParameterType;
            if (metadata.IsParamsArray)
            {
                Type elementType = parameterType.GetElementType() ?? typeof(object);
                return Array.CreateInstance(elementType, 0);
            }

            if (parameterType.IsValueType)
            {
                if (WButtonValueUtility.TryCreateInstance(parameterType, out object created))
                {
                    return created;
                }
                return null;
            }

            if (parameterType == typeof(string))
            {
                return string.Empty;
            }

            return null;
        }

        private static object CloneIfNeeded(object defaultValue)
        {
            if (defaultValue is Array array)
            {
                return array.Clone();
            }

            return defaultValue;
        }

        internal string GetText()
        {
            if (JsonFallback != null)
            {
                return JsonFallback;
            }

            RefreshTextSource();
            return _text ??= WButtonValueUtility.ToText(
                CurrentValue ?? WButtonValueUtility.CreateUntouchedValue(Metadata.ParameterType)
            );
        }

        internal string GetElementDraft(int elementIndex)
        {
            string[] drafts = ElementDrafts;
            return drafts != null && elementIndex < drafts.Length ? drafts[elementIndex] : null;
        }

        internal string GetElementText(int elementIndex)
        {
            string draft = GetElementDraft(elementIndex);
            if (draft != null)
            {
                return draft;
            }

            if (CurrentValue is not Array array || array.Length <= elementIndex)
            {
                return string.Empty;
            }

            // An object[] element holds the typed text itself.
            if (array is object[] elements)
            {
                return Convert.ToString(elements[elementIndex], CultureInfo.InvariantCulture);
            }

            RefreshTextSource();
            _elementTexts ??= new string[array.Length];
            return _elementTexts[elementIndex] ??= WButtonValueUtility.ToText(
                array.GetValue(elementIndex)
            );
        }

        private void RefreshTextSource()
        {
            if (!ReferenceEquals(_textSource, CurrentValue))
            {
                _textSource = CurrentValue;
                _text = null;
                _elementTexts = null;
            }
        }
    }

    internal readonly struct MethodKey : IEquatable<MethodKey>
    {
        private readonly MethodBase _method;

        internal MethodKey(MethodBase method)
        {
            _method = method ?? throw new ArgumentNullException(nameof(method));
        }

        public bool Equals(MethodKey other)
        {
            return Equals(_method, other._method);
        }

        public override bool Equals(object obj)
        {
            if (obj is MethodKey other)
            {
                return Equals(other);
            }

            return false;
        }

        public override int GetHashCode()
        {
            return _method.GetHashCode();
        }
    }
#endif
}
