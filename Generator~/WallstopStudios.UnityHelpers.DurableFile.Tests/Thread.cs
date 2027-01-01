// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Threading;
    using HostThread = System.Threading.Thread;

    internal sealed class Thread
    {
        // Runs on the caller before the real start. Throw to model a host without free threads.
        internal static Action BeforeStart { get; set; }

        internal bool IsBackground
        {
            set => _thread.IsBackground = value;
        }

        internal string Name
        {
            set => _thread.Name = value;
        }

        private readonly HostThread _thread;

        internal Thread(ParameterizedThreadStart start)
        {
            _thread = new HostThread(start);
        }

        internal void Start(object parameter)
        {
            BeforeStart?.Invoke();
            _thread.Start(parameter);
        }
    }
}
