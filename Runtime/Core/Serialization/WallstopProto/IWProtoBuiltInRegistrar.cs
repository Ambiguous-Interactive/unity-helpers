// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto
{
    /// <summary>Receives each formatter, root marshal and scalar formatter this package installs at startup.</summary>
    internal interface IWProtoBuiltInRegistrar
    {
        void RegisterFormatter<T>(IWProtoFormatter<T> formatter);

        void RegisterRootMarshal<T>(IWProtoFormatter<T> formatter);

        void RegisterScalar<T>(IWProtoScalarFormatter<T> formatter);
    }
}
