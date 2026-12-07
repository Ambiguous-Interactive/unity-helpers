// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Serialization
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Lists the types <see cref="WProtoBuiltInFormatters.Install"/> hands to the providers, so the
    /// inventory is checked against the installing code rather than a copy of it.
    /// </summary>
    internal sealed class OmittedValueRegistrationRecorder : IWProtoBuiltInRegistrar
    {
        internal List<Type> Formatters { get; } = new();

        internal List<Type> RootMarshals { get; } = new();

        public void RegisterFormatter<T>(IWProtoFormatter<T> formatter)
        {
            Formatters.Add(typeof(T));
        }

        public void RegisterRootMarshal<T>(IWProtoFormatter<T> formatter)
        {
            RootMarshals.Add(typeof(T));
        }
    }
}
