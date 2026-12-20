// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace System.Runtime.CompilerServices
{
#if !NET5_0_OR_GREATER
    // .NET Standard lacks this compiler marker for RandomState's private init accessor.
    internal static class IsExternalInit { }
#endif
}
