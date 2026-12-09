// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto
{
    /// <summary>Installs built-in registrations into the WallstopProto providers.</summary>
    internal sealed class WProtoProviderRegistrar : IWProtoBuiltInRegistrar
    {
        internal static readonly WProtoProviderRegistrar Instance = new WProtoProviderRegistrar();

        private WProtoProviderRegistrar() { }

        public void RegisterFormatter<T>(IWProtoFormatter<T> formatter)
        {
            WProtoFormatterProvider.Register(formatter);
        }

        public void RegisterRootMarshal<T>(IWProtoFormatter<T> formatter)
        {
            WProtoRootMarshalProvider.Register(formatter);
        }

        public void RegisterScalar<T>(IWProtoScalarFormatter<T> formatter)
        {
            WProtoScalarFormatterProvider.Register(formatter);
        }
    }
}
