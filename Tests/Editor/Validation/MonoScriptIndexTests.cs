// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Validation;
    using WallstopStudios.UnityHelpers.Tests.Editor.Validation.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    public sealed class MonoScriptIndexTests
    {
        private string _validationFolder;

        [SetUp]
        public void ResolveValidationFolder()
        {
            MonoScriptIndex.ClearCaches();
            Assert.That(
                MonoScriptIndex.TryGetScriptPath(typeof(MonoScriptIndex), out string path),
                Is.True
            );
            _validationFolder = Path.GetDirectoryName(path).SanitizePath();
            MonoScriptIndex.ClearCaches();
        }

        [TearDown]
        public void ForgetScripts()
        {
            MonoScriptIndex.ClearCaches();
        }

        [Test]
        public void ABatchAgreesWithTheSingleLookupForEveryKindOfType()
        {
            Type[] types =
            {
                typeof(MonoScriptIndex),
                typeof(MonoScriptBindingValidator),
                typeof(AuthoredRequirementTestAsset),
                typeof(SharedScriptName),
                typeof(TestTypes.SharedNames.SharedScriptName),
                typeof(CoroutineHandler),
                typeof(SerializableDictionary<,>),
                typeof(SerializableDictionary<int, string>),
                typeof(NotAScriptType),
                typeof(int),
            };
            Dictionary<Type, string> batch = new();

            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(types, new[] { _validationFolder }, batch),
                Is.False
            );

            MonoScriptIndex.ClearCaches();
            foreach (Type type in types)
            {
                bool expected = MonoScriptIndex.TryGetScriptGuid(type, out string guid);
                Assert.That(batch.TryGetValue(type, out string actual), Is.EqualTo(expected));
                Assert.That(actual, Is.EqualTo(guid), type.FullName);
            }
            Assert.That(batch.ContainsKey(typeof(MonoScriptIndex)), Is.True);
            Assert.That(batch.ContainsKey(typeof(CoroutineHandler)), Is.True);
            Assert.That(batch.ContainsKey(typeof(NotAScriptType)), Is.False);
            Assert.That(batch.ContainsKey(typeof(int)), Is.False);
        }

        [Test]
        public void TypesThatShareAShortNameKeepTheirOwnScripts()
        {
            Type[] types =
            {
                typeof(TestTypes.SharedNames.SharedScriptName),
                typeof(SharedScriptName),
            };
            Dictionary<Type, string> guids = new();

            Assert.That(MonoScriptIndex.TryGetScriptGuids(types, null, guids), Is.True);

            Assert.That(guids, Has.Count.EqualTo(2));
            foreach (Type type in types)
            {
                Assert.That(guids.TryGetValue(type, out string guid), Is.True);
                Assert.That(MonoScriptIndex.TryGetScriptType(guid, out Type bound), Is.True);
                Assert.That(bound, Is.SameAs(type));
                Assert.That(MonoScriptIndex.TryGetScriptPath(type, out string path), Is.True);
                Assert.That(
                    path.Contains("/SharedNames/"),
                    Is.EqualTo(type == typeof(TestTypes.SharedNames.SharedScriptName)),
                    path
                );
            }
        }

        [Test]
        public void NullAndRepeatedTypesDoNotHideTheOthers()
        {
            Dictionary<Type, string> guids = new() { [typeof(string)] = "stale" };

            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(
                    new[] { typeof(MonoScriptIndex), null, typeof(MonoScriptIndex) },
                    new[] { null, " ", _validationFolder + "/", "Assets/absent-folder" },
                    guids
                ),
                Is.False
            );

            CollectionAssert.AreEqual(new[] { typeof(MonoScriptIndex) }, guids.Keys);
        }

        [Test]
        public void InvalidArgumentsFailWithoutAStaleResult()
        {
            Dictionary<Type, string> guids = new() { [typeof(string)] = "stale" };

            Assert.That(MonoScriptIndex.TryGetScriptGuids(null, null, guids), Is.False);
            Assert.That(guids, Is.Empty);
            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(new[] { typeof(MonoScriptIndex) }, null, null),
                Is.False
            );
            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(Array.Empty<Type>(), null, guids),
                Is.True
            );
            Assert.That(guids, Is.Empty);
        }

        /// <remarks>
        /// Unity refuses asset database searches off the main thread, so a lookup that succeeds there
        /// made none. The cold lookup is the control that proves the refusal.
        /// </remarks>
        [Test]
        public void ARepeatedBatchDoesNotQueryTheAssetDatabase()
        {
            Type[] types = { typeof(MonoScriptIndex), typeof(NotAScriptType) };
            Dictionary<Type, string> warm = new();
            Exception cold = LookUpOffTheMainThread(types, warm);
            Assert.That(cold, Is.Not.Null);
            MonoScriptIndex.ClearCaches();
            Dictionary<Type, string> expected = new();
            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(types, new[] { _validationFolder }, expected),
                Is.False
            );
            Assert.That(expected, Has.Count.EqualTo(1));

            Assert.That(LookUpOffTheMainThread(types, warm), Is.Null);
            CollectionAssert.AreEquivalent(expected, warm);

            MonoScriptIndex.ClearCaches();
            Assert.That(LookUpOffTheMainThread(types, warm), Is.Not.Null);
        }

        private Exception LookUpOffTheMainThread(Type[] types, Dictionary<Type, string> guids)
        {
            string[] folders = { _validationFolder };
            bool previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                return Task.Run(() =>
                    {
                        try
                        {
                            MonoScriptIndex.TryGetScriptGuids(types, folders, guids);
                            return null;
                        }
                        catch (Exception exception)
                        {
                            return exception;
                        }
                    })
                    .GetAwaiter()
                    .GetResult();
            }
            finally
            {
                LogAssert.ignoreFailingMessages = previousIgnore;
            }
        }

        private sealed class NotAScriptType { }
    }
}
