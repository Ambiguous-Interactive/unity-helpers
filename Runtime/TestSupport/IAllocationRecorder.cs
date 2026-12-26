// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;

    internal interface IAllocationRecorder : IDisposable
    {
        int Frame { get; }
        long ThreadBytes { get; }
        long FrameBytes { get; }
        long Events { get; }
        long AllEvents { get; }
        bool TryStart();
        bool TryStop();
    }
#endif
}
