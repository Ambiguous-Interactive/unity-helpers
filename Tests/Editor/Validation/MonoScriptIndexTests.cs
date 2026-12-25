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

        private static Exception RunOffTheMainThread(Action action)
        {
            bool previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                return Task.Run(() =>
                    {
                        try
                        {
                            action();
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
        public void TheKeysOfTheResultCanBeResolvedAgain()
        {
            Dictionary<Type, string> guids = new() { [typeof(MonoScriptIndex)] = "stale" };

            Assert.That(MonoScriptIndex.TryGetScriptGuids(guids.Keys, null, guids), Is.True);

            Assert.That(
                MonoScriptIndex.TryGetScriptGuid(typeof(MonoScriptIndex), out string expected),
                Is.True
            );
            CollectionAssert.AreEqual(
                new Dictionary<Type, string> { [typeof(MonoScriptIndex)] = expected },
                guids
            );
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
        /// Unity refuses asset database searches off the main thread, so a lookup that finds a script
        /// there made none. The public lookup hides the refusal, so the search step and the remembered
        /// "not found" are also checked directly. The cold lookup is the control that proves the refusal.
        /// </remarks>
        [Test]
        public void ARepeatedBatchDoesNotQueryTheAssetDatabase()
        {
            Type[] types = { typeof(MonoScriptIndex), typeof(NotAScriptType) };
            Dictionary<Type, string> warm = new() { [typeof(string)] = "stale" };
            Assert.That(LookUpOffTheMainThread(types, warm), Is.False);
            Assert.That(warm, Is.Empty);
            Dictionary<Type, string> expected = new();
            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(types, new[] { _validationFolder }, expected),
                Is.False
            );
            Assert.That(expected, Has.Count.EqualTo(1));

            Assert.That(LookUpOffTheMainThread(types, warm), Is.False);
            CollectionAssert.AreEquivalent(expected, warm);
            Assert.That(SearchOffTheMainThread(types), Is.Null);
            Assert.That(
                MonoScriptIndex.TypeToGuid.TryGetValue(typeof(NotAScriptType), out string missing),
                Is.True
            );
            Assert.That(missing, Is.Null);

            MonoScriptIndex.ClearCaches();
            Assert.That(LookUpOffTheMainThread(types, warm), Is.False);
            Assert.That(warm, Is.Empty);
            Assert.That(SearchOffTheMainThread(types), Is.Not.Null);
        }

        [Test]
        public void ALookupThatCannotRunReturnsFalseAndIsNotRemembered()
        {
            Type type = typeof(MonoScriptIndex);
            Assert.That(MonoScriptIndex.TryGetScriptGuid(type, out string expectedGuid), Is.True);
            MonoScriptIndex.ClearCaches();
            string guid = "stale";
            string path = "stale";
            Type bound = typeof(string);
            Dictionary<Type, string> guids = new();
            List<bool> results = new();

            Assert.That(
                RunOffTheMainThread(() =>
                {
                    results.Add(MonoScriptIndex.TryGetScriptGuid(type, out guid));
                    results.Add(MonoScriptIndex.TryGetScriptPath(type, out path));
                    results.Add(MonoScriptIndex.TryGetScriptType(expectedGuid, out bound));
                    results.Add(MonoScriptIndex.TryGetScriptGuids(new[] { type }, null, guids));
                }),
                Is.Null
            );

            Assert.That(results, Is.EqualTo(new[] { false, false, false, false }));
            Assert.That(guid, Is.Null);
            Assert.That(path, Is.Null);
            Assert.That(bound, Is.Null);
            Assert.That(guids, Is.Empty);
            Assert.That(MonoScriptIndex.TryGetScriptType(expectedGuid, out bound), Is.True);
            Assert.That(bound, Is.SameAs(type));
            Assert.That(MonoScriptIndex.TryGetScriptGuids(new[] { type }, null, guids), Is.True);
            CollectionAssert.AreEqual(
                new Dictionary<Type, string> { [type] = expectedGuid },
                guids
            );
        }

        /// <remarks>
        /// Off the main thread, only a cached script has a known class. A single lookup caches no
        /// class and the full index caches every one, so this fails if the batch uses either.
        /// </remarks>
        [Test]
        public void ABatchLoadsTheRequestedScriptsWithoutTheFullIndex()
        {
            Type requested = typeof(MonoScriptIndex);
            Type bound = null;
            bool found = false;
            Assert.That(MonoScriptIndex.TryGetScriptGuid(requested, out string guid), Is.True);
            void FindClass()
            {
                found = MonoScriptIndex.TryGetScriptType(guid, out bound);
            }
            Assert.That(RunOffTheMainThread(FindClass), Is.Null);
            Assert.That(found, Is.False);

            MonoScriptIndex.ClearCaches();
            Assert.That(
                MonoScriptIndex.TryGetScriptGuids(
                    new[] { requested },
                    new[] { _validationFolder },
                    new Dictionary<Type, string>()
                ),
                Is.True
            );

            Assert.That(RunOffTheMainThread(FindClass), Is.Null);
            Assert.That(found, Is.True, "The batch loaded no script.");
            Assert.That(bound, Is.SameAs(requested));
            Assert.That(
                LookUpOffTheMainThread(
                    new[] { typeof(AuthoredAssetHierarchy) },
                    new Dictionary<Type, string>()
                ),
                Is.False,
                "The batch built the full index."
            );
        }

        [Test]
        public void AFailedFullIndexIsBuiltByTheNextCall()
        {
            Assert.That(RunOffTheMainThread(MonoScriptIndex.BuildFullIndex), Is.Not.Null);

            MonoScriptIndex.BuildFullIndex();

            Dictionary<Type, string> guids = new();
            Assert.That(
                LookUpOffTheMainThread(new[] { typeof(MonoScriptIndex) }, guids),
                Is.True,
                "The failed attempt marked the index as built."
            );
            Assert.That(guids, Has.Count.EqualTo(1));
        }

        private bool LookUpOffTheMainThread(Type[] types, Dictionary<Type, string> guids)
        {
            string[] folders = { _validationFolder };
            bool complete = false;
            Exception exception = RunOffTheMainThread(() =>
                complete = MonoScriptIndex.TryGetScriptGuids(types, folders, guids)
            );
            Assert.That(exception, Is.Null);
            return complete;
        }

        private Exception SearchOffTheMainThread(Type[] types)
        {
            string[] folders = { _validationFolder };
            return RunOffTheMainThread(() =>
                MonoScriptIndex.CacheScriptsNamedAfter(types, folders)
            );
        }

        private sealed class NotAScriptType { }
    }
}
