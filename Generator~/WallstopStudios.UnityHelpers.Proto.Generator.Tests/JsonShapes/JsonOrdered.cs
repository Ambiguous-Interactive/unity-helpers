// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A constructor and setters that keep a running total, so that order matters.</summary>
    [WJsonContract]
    public partial class JsonOrdered
    {
        /// <summary>What the constructor and the setters did, in order.</summary>
        public string Log { get; private set; } = "new";

        /// <summary>A setter with a side effect.</summary>
        public int A
        {
            get => _a;
            set
            {
                _a = value;
                Log += " a" + value;
            }
        }

        /// <summary>A setter that rejects some values.</summary>
        public int B
        {
            get => _b;
            set
            {
                if (value == 13)
                {
                    throw new InvalidOperationException("13");
                }

                _b = value;
                Log += " b" + value;
            }
        }

        private int _a;
        private int _b;
    }
}
