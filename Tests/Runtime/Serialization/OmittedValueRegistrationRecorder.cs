// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Lists the types <see cref="WProtoBuiltInFormatters.Install"/> and
    /// <see cref="WProtoScalarFormatters.Install"/> hand to the providers, so the inventory is
    /// checked against the installing code rather than a copy of it.
    /// </summary>
    internal sealed class OmittedValueRegistrationRecorder : IWProtoBuiltInRegistrar
    {
        internal List<Type> Formatters { get; } = new();

        internal List<Type> RootMarshals { get; } = new();

        internal List<Type> Scalars { get; } = new();

        /// <summary>
        /// One probe per recorded registration: whether the live provider holds a formatter of the
        /// same type, so a registrar that stops forwarding is caught.
        /// </summary>
        internal List<KeyValuePair<string, Func<bool>>> LiveProbes { get; } = new();

        public void RegisterFormatter<T>(IWProtoFormatter<T> formatter)
        {
            Formatters.Add(typeof(T));
            LiveProbes.Add(
                new KeyValuePair<string, Func<bool>>($"formatter {typeof(T).FullName}", () =>
                    formatter != null
                    && WProtoFormatterProvider.TryGet(out IWProtoFormatter<T> live)
                    && live.GetType() == formatter.GetType()
                )
            );
        }

        public void RegisterRootMarshal<T>(IWProtoFormatter<T> formatter)
        {
            RootMarshals.Add(typeof(T));
            LiveProbes.Add(
                new KeyValuePair<string, Func<bool>>($"root marshal {typeof(T).FullName}", () =>
                    formatter != null
                    && WProtoRootMarshalProvider.TryGet(out IWProtoFormatter<T> live)
                    && live.GetType() == formatter.GetType()
                )
            );
        }

        public void RegisterScalar<T>(IWProtoScalarFormatter<T> formatter)
        {
            Scalars.Add(typeof(T));
            LiveProbes.Add(
                new KeyValuePair<string, Func<bool>>($"scalar {typeof(T).FullName}", () =>
                    formatter != null
                    && WProtoScalarFormatterProvider.TryGet(out IWProtoScalarFormatter<T> live)
                    && live.GetType() == formatter.GetType()
                )
            );
        }
    }
}
