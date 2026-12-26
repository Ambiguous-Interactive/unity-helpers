// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization;

    /// <summary>The save that the <c>[WJsonContract]</c> tests write and read.</summary>
    internal static class WJsonContractSamples
    {
        /// <summary>
        /// What the Normal options make of the save without its Unity classes.
        /// </summary>
        /// <remarks>
        /// A parity test holds it to System.Text.Json. A player on IL2CPP cannot do that itself, since
        /// System.Text.Json's reflection path needs code that IL2CPP does not compile.
        /// </remarks>
        internal const string NormalJson =
            "{\"Level\":-47,\"Health\":82.0999985,\"Seed\":18446744073709551615,"
            + "\"Finished\":true,"
            + "\"display name\":\"Wanderer \\u003C\\u00E9\\u003E \\u0022quoted\\u0022\","
            + "\"Kind\":\"Cursed\",\"Id\":\"0f8fad5b-d9cb-469f-a165-70867728950e\","
            + "\"Played\":\"3.04:05:06.0070000\",\"Thumbnail\":\"AAEC/w==\","
            + "\"Position\":{\"x\":128.25,\"y\":-14.5,\"z\":0.100000001},"
            + "\"Rotation\":{\"x\":0,\"y\":0.5,\"z\":0,\"w\":1},\"Tint\":{\"r\":0.100000001,"
            + "\"g\":0.200000003,\"b\":0.300000012,\"a\":0.400000006},"
            + "\"Layers\":{\"value\":5},\"Curve\":null,\"Sky\":null,"
            + "\"PackageId\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\",\"Cell\":{\"x\":1,"
            + "\"y\":-2,\"z\":3},\"Equipped\":{\"Kind\":\"Frost\",\"Expires\":null,"
            + "\"Count\":2},\"Bag\":[{\"Kind\":77,\"Expires\":\"2026-12-25T01:02:03Z\","
            + "\"Count\":9},{\"Kind\":\"None\",\"Expires\":null,\"Count\":0}],"
            + "\"Visited\":[{\"x\":1,\"y\":2},{\"x\":-3,\"y\":4}],\"Grid\":[[1,2],null,[]],"
            + "\"BagSize\":2,\"Note\":null,\"_version\":3}";

        /// <summary>What the Fast options make of the same save.</summary>
        internal const string FastJson =
            "{\"Level\":-47,\"Health\":82.0999985,\"Seed\":18446744073709551615,"
            + "\"Finished\":true,"
            + "\"display name\":\"Wanderer \\u003C\\u00E9\\u003E \\u0022quoted\\u0022\","
            + "\"Kind\":-2,\"Id\":\"0f8fad5b-d9cb-469f-a165-70867728950e\","
            + "\"Played\":\"3.04:05:06.0070000\",\"Thumbnail\":\"AAEC/w==\","
            + "\"Position\":{\"x\":128.25,\"y\":-14.5,\"z\":0.100000001},"
            + "\"Rotation\":{\"x\":0,\"y\":0.5,\"z\":0,\"w\":1},\"Tint\":{\"r\":0.100000001,"
            + "\"g\":0.200000003,\"b\":0.300000012,\"a\":0.400000006},"
            + "\"Layers\":{\"value\":5},\"Curve\":null,\"Sky\":null,"
            + "\"PackageId\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\",\"Cell\":{\"x\":1,"
            + "\"y\":-2,\"z\":3},\"Equipped\":{\"Kind\":1,\"Expires\":null},"
            + "\"Bag\":[{\"Kind\":77,\"Expires\":\"2026-12-25T01:02:03Z\"},{\"Kind\":0,"
            + "\"Expires\":null}],\"Visited\":[{\"x\":1,\"y\":2},{\"x\":-3,\"y\":4}],"
            + "\"Grid\":[[1,2],null,[]],\"_version\":3}";

        /// <param name="withUnityClasses">Whether to fill the members that only Unity can create.</param>
        internal static WJsonContractSave Create(bool withUnityClasses)
        {
            return new WJsonContractSave
            {
                Level = -47,
                Health = 82.1f,
                Seed = ulong.MaxValue,
                Finished = true,
                DisplayName = "Wanderer <é> \"quoted\"",
                Kind = WJsonContractKind.Cursed,
                Id = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"),
                Played = new TimeSpan(3, 4, 5, 6, 7),
                Thumbnail = new byte[] { 0, 1, 2, 255 },
                Position = new Vector3(128.25f, -14.5f, 0.1f),
                Rotation = new Quaternion(0, 0.5f, 0, 1),
                Tint = new Color(0.1f, 0.2f, 0.3f, 0.4f),
                Layers = 5,
                Curve = withUnityClasses ? AnimationCurve.Linear(0, 0, 1, 2) : null,
                Sky = withUnityClasses ? new Gradient() : null,
                PackageId = new WGuid(new Guid("7c9e6679-7425-40de-944b-e07fc1f90ae7")),
                Cell = new FastVector3Int(1, -2, 3),
                Equipped = new WJsonContractItem { Count = 2, Kind = WJsonContractKind.Frost },
                Bag = new List<WJsonContractItem>
                {
                    new WJsonContractItem
                    {
                        Count = 9,
                        Kind = (WJsonContractKind)77,
                        Expires = new DateTime(2026, 12, 25, 1, 2, 3, DateTimeKind.Utc),
                    },
                    default,
                },
                Visited = new[] { new Vector2Int(1, 2), new Vector2Int(-3, 4) },
                Grid = new List<List<int>>
                {
                    new List<int> { 1, 2 },
                    null,
                    new List<int>(),
                },
                Cache = new object(),
                Note = null,
            };
        }

        internal static JsonSerializerOptions Options(string preset)
        {
            return preset switch
            {
                "Pretty" => Serializer.CreatePrettyJsonOptions(),
                "Fast" => Serializer.CreateFastJsonOptions(),
                _ => Serializer.CreateNormalJsonOptions(),
            };
        }
    }
}
