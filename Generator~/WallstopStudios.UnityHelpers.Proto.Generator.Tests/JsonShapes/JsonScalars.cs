// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Every scalar as a property.</summary>
    [WJsonContract]
    public sealed partial class JsonScalars
    {
        /// <summary>A scalar.</summary>
        public bool Flag { get; set; }

        /// <summary>A scalar.</summary>
        public byte Byte { get; set; }

        /// <summary>A scalar.</summary>
        public sbyte SByte { get; set; }

        /// <summary>A scalar.</summary>
        public short Short { get; set; }

        /// <summary>A scalar.</summary>
        public ushort UShort { get; set; }

        /// <summary>A scalar.</summary>
        public int Int { get; set; }

        /// <summary>A scalar.</summary>
        public uint UInt { get; set; }

        /// <summary>A scalar.</summary>
        public long Long { get; set; }

        /// <summary>A scalar.</summary>
        public ulong ULong { get; set; }

        /// <summary>A scalar.</summary>
        public float Float { get; set; }

        /// <summary>A scalar.</summary>
        public double Double { get; set; }

        /// <summary>A scalar.</summary>
        public decimal Decimal { get; set; }

        /// <summary>A scalar.</summary>
        public char Char { get; set; }

        /// <summary>A scalar.</summary>
        public string Text { get; set; } = "initial";

        /// <summary>A scalar.</summary>
        public byte[] Blob { get; set; }

        /// <summary>A scalar.</summary>
        public Guid Id { get; set; }

        /// <summary>A scalar.</summary>
        public DateTime When { get; set; }

        /// <summary>A scalar.</summary>
        public DateTimeOffset WhenThere { get; set; }

        /// <summary>A scalar.</summary>
        public TimeSpan Span { get; set; }

        /// <summary>An enum.</summary>
        public JsonMood Mood { get; set; }

        /// <summary>An enum.</summary>
        public JsonRights Rights { get; set; }

        /// <summary>An enum.</summary>
        public JsonRange Range { get; set; }

        /// <summary>An enum.</summary>
        public JsonEmpty Empty { get; set; }
    }
}
