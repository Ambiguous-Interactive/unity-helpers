// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using System.Text;
    using System.Text.Json;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>
    /// Shows that <c>[WJsonContract]</c> types use generated code on this backend.
    /// </summary>
    /// <remarks>
    /// Deliberately <b>not</b> marked <c>[SkipUnderIL2CPP]</c>. Nothing here falls back to
    /// System.Text.Json's reflection path, which IL2CPP cannot run for these types.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class WJsonContractTests
    {
        private static string Text(byte[] utf8)
        {
            return Encoding.UTF8.GetString(utf8);
        }

        [TearDown]
        public void ForgetTheSetter()
        {
            WJsonContractProbe.Setter = null;
            WJsonContractProbe.Constructed = null;
        }

        [Test]
        public void GeneratedCodeServesThePackageOptions(
            [Values("Normal", "Pretty", "Fast")] string preset
        )
        {
            JsonSerializerOptions options = WJsonContractSamples.Options(preset);

            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractSave>(options));
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractItem>(options));
            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractProbe>(options));
            Assert.IsFalse(Serializer.IsJsonGenerated<Vector3>(options));
        }

        [Test]
        public void GeneratedCodeWritesTheStoredText()
        {
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: false);
            byte[] buffer = null;

            Assert.IsTrue(Serializer.IsJsonGenerated<WJsonContractSave>());
            Assert.AreEqual(WJsonContractSamples.NormalJson, Serializer.JsonStringify(save));
            Assert.AreEqual(WJsonContractSamples.NormalJson, Text(Serializer.JsonSerialize(save)));
            int length = Serializer.JsonSerialize(save, ref buffer);
            Assert.AreEqual(
                WJsonContractSamples.NormalJson,
                Encoding.UTF8.GetString(buffer, 0, length)
            );
            Assert.AreEqual(
                WJsonContractSamples.FastJson,
                Text(Serializer.JsonSerializeFast(save))
            );
        }

        [Test]
        public void GeneratedCodeReadsTheStoredText()
        {
            JsonSerializerOptions options = SerializerEncoding.NormalJsonOptions;
            Assert.IsTrue(
                WJsonCodecs.TryReadText(
                    WJsonContractSamples.NormalJson,
                    typeof(WJsonContractSave),
                    options,
                    out WJsonContractSave generated
                ),
                "Generated code left the text to System.Text.Json."
            );
            byte[] utf8 = Encoding.UTF8.GetBytes(WJsonContractSamples.NormalJson);
            WJsonContractSave[] saves =
            {
                generated,
                Serializer.JsonDeserialize<WJsonContractSave>(WJsonContractSamples.NormalJson),
                Serializer.JsonDeserialize<WJsonContractSave>(utf8),
            };
            foreach (WJsonContractSave save in saves)
            {
                Assert.AreEqual(ulong.MaxValue, save.Seed);
                Assert.AreEqual(new Vector3(128.25f, -14.5f, 0.1f), save.Position);
                Assert.AreEqual(WJsonContractKind.Cursed, save.Kind);
                Assert.AreEqual(2, save.Bag.Count);
                Assert.AreEqual(9, save.Bag[0].Count);
                Assert.AreEqual(3, save.ReadVersion());
                Assert.AreEqual(WJsonContractSamples.NormalJson, Serializer.JsonStringify(save));
            }

            WJsonContractSave fast = Serializer.JsonDeserializeFast<WJsonContractSave>(
                Encoding.UTF8.GetBytes(WJsonContractSamples.FastJson)
            );
            Assert.AreEqual(
                WJsonContractSamples.FastJson,
                Text(Serializer.JsonSerializeFast(fast))
            );
        }

        [Test]
        public void NullRootsUseTheDeclaredContract()
        {
            Assert.AreEqual("null", Serializer.JsonStringify<WJsonContractSave>(null));
            Assert.AreEqual("null", Text(Serializer.JsonSerialize<WJsonContractSave>(null)));
            Assert.IsTrue(Serializer.JsonDeserialize<WJsonContractSave>("null") == null);
            Assert.AreEqual("{}", Serializer.JsonStringify<object>(null));
        }

        [Test]
        public void UnityClassesRoundTripWithGeneratedMembers([Values] bool fast)
        {
            WJsonContractSave save = WJsonContractSamples.Create(withUnityClasses: true);
            save.Curve.preWrapMode = WrapMode.PingPong;
            save.Curve.postWrapMode = WrapMode.Loop;
            save.Sky.mode = GradientMode.Fixed;

            byte[] data = fast
                ? Serializer.JsonSerializeFast(save)
                : Serializer.JsonSerialize(save);
            WJsonContractSave read = fast
                ? Serializer.JsonDeserializeFast<WJsonContractSave>(data)
                : Serializer.JsonDeserialize<WJsonContractSave>(data);
            Assert.AreEqual(WrapMode.PingPong, read.Curve.preWrapMode);
            Assert.AreEqual(WrapMode.Loop, read.Curve.postWrapMode);
            Assert.AreEqual(save.Curve.length, read.Curve.length);
            Assert.AreEqual(save.Curve.Evaluate(0.5f), read.Curve.Evaluate(0.5f));
            Assert.AreEqual(GradientMode.Fixed, read.Sky.mode);
            Assert.AreEqual(save.Sky.Evaluate(0.5f), read.Sky.Evaluate(0.5f));
        }

        [Test]
        public void AStructCanBeTheRoot()
        {
            WJsonContractItem item = new WJsonContractItem
            {
                Kind = WJsonContractKind.Frost,
                Count = 4,
            };

            string json = Serializer.JsonStringify(item);
            WJsonContractItem read = Serializer.JsonDeserialize<WJsonContractItem>(json);

            Assert.AreEqual("{\"Kind\":\"Frost\",\"Expires\":null,\"Count\":4}", json);
            Assert.AreEqual(WJsonContractKind.Frost, read.Kind);
            Assert.AreEqual(4, read.Count);
            Assert.IsFalse(read.Expires.HasValue);
        }

        [TestCase("{\"Value\":\"v\",\"After\":[]}")]
        [TestCase("{\"Value\":\"v\",")]
        [TestCase("{\"Value\":\"v\"}{}")]
        public void MalformedInputDoesNotReplayCompletedAccessors(string json)
        {
            int created = 0;
            int assigned = 0;
            WJsonContractProbe.Constructed = () => ++created;
            WJsonContractProbe.Setter = _ => ++assigned;

            Assert.IsFalse(Serializer.TryJsonDeserialize(json, out WJsonContractProbe _));
            Assert.AreEqual(1, created);
            Assert.AreEqual(1, assigned);
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(
                    Encoding.UTF8.GetBytes(json),
                    out WJsonContractProbe _
                )
            );
            Assert.AreEqual(2, created);
            Assert.AreEqual(2, assigned);
        }

        [Test]
        public void QuotedNumbersUseTheGeneratedContractsNumberHandling()
        {
            const string Json = "{\"Level\":\"12\",\"Health\":\"-Infinity\"}";
            WJsonContractSave save = Serializer.JsonDeserialize<WJsonContractSave>(Json);

            Assert.AreEqual(12, save.Level);
            Assert.IsTrue(float.IsNegativeInfinity(save.Health));
            StringAssert.Contains("\"Health\":\"-Infinity\"", Serializer.JsonStringify(save));
            Assert.IsFalse(
                Serializer.TryJsonDeserialize(
                    Json,
                    out WJsonContractSave _,
                    null,
                    SerializerEncoding.FastJsonOptions
                )
            );
        }

        [Test]
        public void InvalidNumberDoesNotRepeatAnEarlierGetter()
        {
            int gets = 0;
            WJsonContractProbe probe = new WJsonContractProbe
            {
                Getter = () =>
                {
                    ++gets;
                    return "v";
                },
                After = double.NaN,
            };

            Assert.Catch<ArgumentException>(() => Serializer.JsonSerializeFast(probe));
            Assert.AreEqual(1, gets);
        }

        [Test]
        public void EachAccessorRunsOnce()
        {
            int gets = 0;
            int sets = 0;
            WJsonContractProbe probe = new WJsonContractProbe
            {
                Getter = () =>
                {
                    ++gets;
                    return "v";
                },
            };
            WJsonContractProbe.Setter = _ => ++sets;

            string json = Serializer.JsonStringify(probe);
            Serializer.JsonDeserialize<WJsonContractProbe>(json);

            Assert.AreEqual("{\"Before\":1,\"Value\":\"v\",\"After\":2}", json);
            Assert.AreEqual(1, gets);
            Assert.AreEqual(1, sets);
        }
    }
}
