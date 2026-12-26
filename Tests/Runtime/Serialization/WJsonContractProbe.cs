// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A contract whose accessors run code of the test.</summary>
    [WJsonContract]
    public sealed partial class WJsonContractProbe
    {
        internal static Action<string> Setter { get; set; }
        internal static Action Constructed { get; set; }

        /// <summary>Written before the probed member.</summary>
        public int Before { get; set; } = 1;

        /// <summary>The probed member.</summary>
        public string Value
        {
            get => Getter?.Invoke();
            set => Setter?.Invoke(value);
        }

        /// <summary>Written after the probed member.</summary>
        public double After { get; set; } = 2;

        internal Func<string> Getter { get; set; }

        /// <summary>Records construction before the first setter runs.</summary>
        public WJsonContractProbe()
        {
            Constructed?.Invoke();
        }
    }
}
