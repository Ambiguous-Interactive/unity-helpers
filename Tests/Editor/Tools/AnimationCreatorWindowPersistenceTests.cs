// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tools
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Animation;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Tests for AnimationCreatorWindow save/load configuration functionality.
    /// </summary>
    [TestFixture]
    [Category("Slow")]
    [Category("Integration")]
    public sealed class AnimationCreatorWindowPersistenceTests : CommonTestBase
    {
        private DefaultAsset TempFolderAsset
        {
            get
            {
                if (_tempFolderAsset == null)
                {
                    AssetDatabase.ImportAsset(
                        _tempFolder,
                        ImportAssetOptions.ForceSynchronousImport
                    );
                    _tempFolderAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(_tempFolder);
                    Assert.That(_tempFolderAsset != null, Is.True);
                }
                return _tempFolderAsset;
            }
        }

        private AnimationCreatorWindow _window;
        private string _tempFolder;
        private string _tempFolderAbsolute;
        private DefaultAsset _tempFolderAsset;

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            _tempFolder = "Assets/TestAnimCreatorPersist_" + Guid.NewGuid().ToString("N")[..8];
            _tempFolderAbsolute = Path.GetFullPath(_tempFolder);
            Directory.CreateDirectory(_tempFolderAbsolute);
            _trackedFolders.Add(_tempFolder);
            _tempFolderAsset = null;

            _window = ScriptableObject.CreateInstance<AnimationCreatorWindow>();
            Track(_window);
        }

        [TearDown]
        public override void TearDown()
        {
            base.TearDown();
            if (AssetDatabase.IsValidFolder(_tempFolder))
            {
                Assert.That(AssetDatabase.DeleteAsset(_tempFolder), Is.True);
            }
            else
            {
                if (Directory.Exists(_tempFolderAbsolute))
                {
                    Directory.Delete(_tempFolderAbsolute, true);
                }
                string metaPath = _tempFolderAbsolute + ".meta";
                if (File.Exists(metaPath))
                {
                    File.Delete(metaPath);
                }
            }
            Assert.That(Directory.Exists(_tempFolderAbsolute), Is.False);
            Assert.That(File.Exists(_tempFolderAbsolute + ".meta"), Is.False);
            _trackedFolders.Remove(_tempFolder);
        }

        [Test]
        public void CreateConfigFromCurrentStateReturnsValidConfig()
        {
            _window.spriteNameRegex = "^Test_.*$";
            _window.autoRefresh = false;
            _window.groupingCaseInsensitive = false;
            _window.includeFolderNameInAnimName = true;
            _window.autoParseNamePrefix = "Prefix_";
            _window.autoParseNameSuffix = "_Suffix";

            AnimationCreatorConfig config = _window.CreateConfigFromCurrentState();

            Assert.IsTrue(config != null);
            Assert.AreEqual("^Test_.*$", config.spriteNameRegex);
            Assert.IsFalse(config.autoRefresh);
            Assert.IsFalse(config.groupingCaseInsensitive);
            Assert.IsTrue(config.includeFolderNameInAnimName);
            Assert.AreEqual("Prefix_", config.autoParseNamePrefix);
            Assert.AreEqual("_Suffix", config.autoParseNameSuffix);
        }

        [Test]
        public void CreateConfigFromCurrentStateIncludesAnimationData()
        {
            _window.animationData.Add(
                new AnimationData
                {
                    animationName = "TestAnim",
                    framesPerSecond = 24f,
                    loop = true,
                    framerateMode = FramerateMode.Curve,
                    cycleOffset = 0.5f,
                    framesPerSecondCurve = AnimationCurve.EaseInOut(0f, 6f, 1f, 18f),
                }
            );

            AnimationCreatorConfig config = _window.CreateConfigFromCurrentState();

            Assert.AreEqual(1, config.animationEntries.Count);
            Assert.AreEqual("TestAnim", config.animationEntries[0].animationName);
            Assert.AreEqual(24f, config.animationEntries[0].framesPerSecond, 0.0001f);
            Assert.IsTrue(config.animationEntries[0].loop);
            Assert.AreEqual(FramerateMode.Curve, config.animationEntries[0].framerateMode);
            Assert.AreEqual(0.5f, config.animationEntries[0].cycleOffset, 0.0001f);
        }

        [Test]
        public void ApplyConfigToCurrentStateUpdatesSettings()
        {
            AnimationCreatorConfig config = new()
            {
                spriteNameRegex = "^Applied_.*$",
                autoRefresh = false,
                groupingCaseInsensitive = false,
                includeFolderNameInAnimName = true,
                includeFullFolderPathInAnimName = true,
                autoParseNamePrefix = "Applied_",
                autoParseNameSuffix = "_Applied",
                useCustomGroupRegex = true,
                customGroupRegex = "test",
                customGroupRegexIgnoreCase = false,
                resolveDuplicateAnimationNames = false,
                strictNumericOrdering = true,
            };

            _window.ApplyConfigToCurrentState(config);

            Assert.AreEqual("^Applied_.*$", _window.spriteNameRegex);
            Assert.IsFalse(_window.autoRefresh);
            Assert.IsFalse(_window.groupingCaseInsensitive);
            Assert.IsTrue(_window.includeFolderNameInAnimName);
            Assert.IsTrue(_window.includeFullFolderPathInAnimName);
            Assert.AreEqual("Applied_", _window.autoParseNamePrefix);
            Assert.AreEqual("_Applied", _window.autoParseNameSuffix);
            Assert.IsTrue(_window.useCustomGroupRegex);
            Assert.AreEqual("test", _window.customGroupRegex);
            Assert.IsFalse(_window.customGroupRegexIgnoreCase);
            Assert.IsFalse(_window.resolveDuplicateAnimationNames);
            Assert.IsTrue(_window.strictNumericOrdering);
        }

        [Test]
        public void ApplyConfigToCurrentStateUpdatesAnimationData()
        {
            AnimationCreatorConfig config = new()
            {
                animationEntries = new List<AnimationCreatorConfig.AnimationDataEntry>
                {
                    new()
                    {
                        animationName = "Loaded",
                        framesPerSecond = 30f,
                        loop = true,
                        framerateMode = FramerateMode.Constant,
                    },
                },
            };

            _window.ApplyConfigToCurrentState(config);

            Assert.AreEqual(1, _window.animationData.Count);
            Assert.AreEqual("Loaded", _window.animationData[0].animationName);
            Assert.AreEqual(30f, _window.animationData[0].framesPerSecond, 0.0001f);
            Assert.IsTrue(_window.animationData[0].loop);
        }

        [Test]
        public void ApplyConfigWithNullDoesNotThrow()
        {
            Assert.DoesNotThrow(() => _window.ApplyConfigToCurrentState(null));
        }

        [Test]
        public void ApplyConfigClearsExistingAnimationData()
        {
            _window.animationData.Add(new AnimationData { animationName = "Existing" });

            AnimationCreatorConfig config = new()
            {
                animationEntries = new List<AnimationCreatorConfig.AnimationDataEntry>
                {
                    new() { animationName = "New" },
                },
            };

            _window.ApplyConfigToCurrentState(config);

            Assert.AreEqual(1, _window.animationData.Count);
            Assert.AreEqual("New", _window.animationData[0].animationName);
        }

        [Test]
        public void SaveConfigCreatesFile()
        {
            _window.spriteNameRegex = "^SaveTest_.*$";

            bool result = _window.SaveConfig(_tempFolder);

            Assert.IsTrue(result);
            string configPath = AnimationCreatorConfig.GetConfigPath(_tempFolder);
            string fullPath = Path.GetFullPath(configPath);
            Assert.IsTrue(File.Exists(fullPath));

            byte[] original = File.ReadAllBytes(fullPath);
            Directory.CreateDirectory(
                fullPath + DurableFile.TemporarySuffix + DurableFile.OwnershipSuffix
            );
            _window.spriteNameRegex = "^Replacement_.*$";
            LogAssert.Expect(LogType.Error, new Regex("Failed to save config"));
            Assert.IsFalse(_window.SaveConfig(_tempFolder));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(fullPath));
        }

        [TestCase(null, TestName = "SaveConfig.Path.Null.ReturnsFalse")]
        [TestCase("", TestName = "SaveConfig.Path.Empty.ReturnsFalse")]
        [TestCase(" ", TestName = "SaveConfig.Path.Space.ReturnsFalse")]
        [TestCase("\t\r\n", TestName = "SaveConfig.Path.ControlWhitespace.ReturnsFalse")]
        [TestCase("\u2003\u00a0", TestName = "SaveConfig.Path.UnicodeWhitespace.ReturnsFalse")]
        public void SaveConfigWithBlankPathReturnsFalse(string folderPath)
        {
            bool result = _window.SaveConfig(folderPath);
            Assert.IsFalse(result);
        }

        [TestCase("null", false, TestName = "ConfigLoad.NullRoot.PreservesDraft")]
        [TestCase("{", true, TestName = "ConfigLoad.Truncated.PreservesDraft")]
        [TestCase(
            "{\"animationEntries\":[{\"framerateMode\":\"unknown\"}]}",
            true,
            TestName = "ConfigLoad.InvalidEnum.PreservesDraft"
        )]
        [TestCase(
            "{\"spriteNameRegex\":\"bad\",\"autoRefresh\":false,\"animationEntries\":null}",
            true,
            TestName = "ConfigLoad.NullList.PreservesDraft"
        )]
        [TestCase(
            "{\"spriteNameRegex\":\"bad\",\"autoRefresh\":false,\"animationEntries\":[{},null]}",
            true,
            TestName = "ConfigLoad.NullEntryAfterClip.PreservesDraft"
        )]
        [TestCase(
            "{\"spriteNameRegex\":\"bad\",\"autoRefresh\":false,\"animationEntries\":[{},{\"curveKeyframes\":[{},null]}]}",
            true,
            TestName = "ConfigLoad.NullCurveKeyAfterClip.PreservesDraft"
        )]
        public void RejectedSettingsPreserveTheUnsavedClipAndTheFile(string text, bool logged)
        {
            _window.spriteNameRegex = "^draft";
            _window.autoRefresh = true;
            AnimationData draft = new() { animationName = "unsaved", framesPerSecond = 42f };
            _window.animationData.Add(draft);
            string path = AnimationCreatorConfig.GetConfigPath(_tempFolderAbsolute);
            File.WriteAllText(path, text);
            byte[] original = File.ReadAllBytes(path);
            if (logged)
            {
                LogAssert.Expect(LogType.Error, new Regex("Failed to load config"));
            }

            Assert.IsFalse(_window.LoadConfig(_tempFolder));
            Assert.AreEqual("^draft", _window.spriteNameRegex);
            Assert.IsTrue(_window.autoRefresh);
            Assert.AreEqual(1, _window.animationData.Count);
            Assert.AreSame(draft, _window.animationData[0]);
            Assert.AreEqual(42f, draft.framesPerSecond);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            File.WriteAllText(path, "{\"version\":0,\"spriteNameRegex\":\"^new\"}");
            Assert.IsTrue(_window.LoadConfig(_tempFolder));
            Assert.AreEqual("^new", _window.spriteNameRegex);
            Assert.IsEmpty(_window.animationData);
        }

        [Test]
        public void CallerEntryConverterCannotEraseTheUnsavedClip()
        {
            AnimationData draft = new() { animationName = "keep me" };
            _window.animationData.Add(draft);
            const string Text = "{\"spriteNameRegex\":\"bad\",\"animationEntries\":[{}]}";
            JsonSerializerOptions options = Serializer.CreateNormalJsonOptions();
            EntryConverter converter = new();
            options.Converters.Insert(0, converter);
            Assert.IsFalse(Serializer.IsJsonGenerated<AnimationCreatorConfig>(options));
            Assert.Throws<SerializationCorruptDataException>(() =>
                _window.ApplyConfigToCurrentState(
                    Serializer.JsonDeserialize<AnimationCreatorConfig>(Text, options: options)
                )
            );
            Assert.AreEqual(1, converter.Reads);
            Assert.AreSame(draft, _window.animationData[0]);
            converter.ReturnNull = true;
            AnimationCreatorConfig config = Serializer.JsonDeserialize<AnimationCreatorConfig>(
                Text,
                options: options
            );
            LogAssert.Expect(LogType.Error, new Regex("Animation entry 0 is null"));
            _window.ApplyConfigToCurrentState(config);
            Assert.AreEqual(2, converter.Reads);
            Assert.AreSame(draft, _window.animationData[0]);
            Assert.AreEqual(".*", _window.spriteNameRegex);
        }

        [Test]
        public void LoadConfigAppliesSettings()
        {
            AnimationCreatorConfig config = new()
            {
                spriteNameRegex = "^Loaded_.*$",
                autoParseNamePrefix = "Loaded_",
            };
            string configPath = AnimationCreatorConfig.GetConfigPath(_tempFolder);
            string fullPath = Path.GetFullPath(configPath);
            string json = WallstopStudios.UnityHelpers.Core.Serialization.Serializer.JsonStringify(
                config,
                pretty: true
            );
            File.WriteAllText(fullPath, json, System.Text.Encoding.UTF8);

            bool result = _window.LoadConfig(_tempFolder);

            Assert.IsTrue(result);
            Assert.AreEqual("^Loaded_.*$", _window.spriteNameRegex);
            Assert.AreEqual("Loaded_", _window.autoParseNamePrefix);
        }

        [TestCase(null, TestName = "LoadConfig.Path.Null.ReturnsFalse")]
        [TestCase("", TestName = "LoadConfig.Path.Empty.ReturnsFalse")]
        [TestCase(" ", TestName = "LoadConfig.Path.Space.ReturnsFalse")]
        [TestCase("\t\r\n", TestName = "LoadConfig.Path.ControlWhitespace.ReturnsFalse")]
        [TestCase("\u2003\u00a0", TestName = "LoadConfig.Path.UnicodeWhitespace.ReturnsFalse")]
        public void LoadConfigWithBlankPathReturnsFalse(string folderPath)
        {
            bool result = _window.LoadConfig(folderPath);
            Assert.IsFalse(result);
        }

        [Test]
        public void LoadConfigWithMissingFileReturnsFalse()
        {
            bool result = _window.LoadConfig(_tempFolder);
            Assert.IsFalse(result);
        }

        [Test]
        public void SaveAndLoadRoundTrip()
        {
            _window.spriteNameRegex = "^RoundTrip_.*$";
            _window.autoParseNamePrefix = "RT_";
            _window.strictNumericOrdering = true;
            _window.animationData.Add(
                new AnimationData
                {
                    animationName = "RoundTripAnim",
                    framesPerSecond = 18f,
                    loop = true,
                }
            );

            _window.SaveConfig(_tempFolder);

            AnimationCreatorWindow newWindow =
                ScriptableObject.CreateInstance<AnimationCreatorWindow>();
            Track(newWindow);

            bool result = newWindow.LoadConfig(_tempFolder);

            Assert.IsTrue(result);
            Assert.AreEqual("^RoundTrip_.*$", newWindow.spriteNameRegex);
            Assert.AreEqual("RT_", newWindow.autoParseNamePrefix);
            Assert.IsTrue(newWindow.strictNumericOrdering);
            Assert.AreEqual(1, newWindow.animationData.Count);
            Assert.AreEqual("RoundTripAnim", newWindow.animationData[0].animationName);
            Assert.AreEqual(18f, newWindow.animationData[0].framesPerSecond, 0.0001f);
            Assert.IsTrue(newWindow.animationData[0].loop);
        }

        [Test]
        public void HasAnyConfigReturnsFalseWithNoSources()
        {
            bool result = _window.HasAnyConfig();
            Assert.IsFalse(result);
        }

        [Test]
        public void HasAnyConfigReturnsTrueWhenConfigExists()
        {
            _window.animationSources.Add(TempFolderAsset);
            _window.SaveConfig(_tempFolder);

            bool result = _window.HasAnyConfig();

            Assert.IsTrue(result);
        }

        [Test]
        public void GetFoldersWithConfigsReturnsEmptyWithNoConfigs()
        {
            _window.animationSources.Add(TempFolderAsset);

            List<string> folders = _window.GetFoldersWithConfigs();

            Assert.IsTrue(folders != null);
            Assert.AreEqual(0, folders.Count);
        }

        [Test]
        public void GetFoldersWithConfigsReturnsFoldersWithConfigs()
        {
            _window.animationSources.Add(TempFolderAsset);
            _window.SaveConfig(_tempFolder);

            List<string> folders = _window.GetFoldersWithConfigs();

            Assert.AreEqual(1, folders.Count);
            Assert.AreEqual(_tempFolder, folders[0]);
        }

        [Test]
        public void ResetToDefaultResetsAllSettings()
        {
            _window.spriteNameRegex = "^Custom_.*$";
            _window.autoRefresh = false;
            _window.groupingCaseInsensitive = false;
            _window.includeFolderNameInAnimName = true;
            _window.autoParseNamePrefix = "Custom_";
            _window.animationData.Add(new AnimationData { animationName = "Custom" });

            _window.ResetToDefault();

            Assert.AreEqual(".*", _window.spriteNameRegex);
            Assert.IsTrue(_window.autoRefresh);
            Assert.IsTrue(_window.groupingCaseInsensitive);
            Assert.IsFalse(_window.includeFolderNameInAnimName);
            Assert.AreEqual(string.Empty, _window.autoParseNamePrefix);
            Assert.AreEqual(0, _window.animationData.Count);
        }

        [Test]
        public void DeleteConfigRemovesFile()
        {
            _window.SaveConfig(_tempFolder);
            string configPath = AnimationCreatorConfig.GetConfigPath(_tempFolder);
            string fullPath = Path.GetFullPath(configPath);
            Assert.IsTrue(File.Exists(fullPath));

            bool result = _window.DeleteConfig(_tempFolder);

            Assert.IsTrue(result);
            Assert.IsFalse(File.Exists(fullPath));
        }

        [TestCase(null, TestName = "DeleteConfig.Path.Null.ReturnsFalse")]
        [TestCase("", TestName = "DeleteConfig.Path.Empty.ReturnsFalse")]
        [TestCase(" ", TestName = "DeleteConfig.Path.Space.ReturnsFalse")]
        [TestCase("\t\r\n", TestName = "DeleteConfig.Path.ControlWhitespace.ReturnsFalse")]
        [TestCase("\u2003\u00a0", TestName = "DeleteConfig.Path.UnicodeWhitespace.ReturnsFalse")]
        public void DeleteConfigWithBlankPathReturnsFalse(string folderPath)
        {
            bool result = _window.DeleteConfig(folderPath);
            Assert.IsFalse(result);
        }

        [Test]
        public void DeleteConfigWithMissingFileReturnsFalse()
        {
            bool result = _window.DeleteConfig(_tempFolder);
            Assert.IsFalse(result);
        }

        [Test]
        public void TryAutoLoadConfigsReturnsFalseWithNoSources()
        {
            bool result = _window.TryAutoLoadConfigs();
            Assert.IsFalse(result);
        }

        [Test]
        public void TryAutoLoadConfigsReturnsFalseWhenNoConfigExists()
        {
            _window.animationSources.Add(TempFolderAsset);

            bool result = _window.TryAutoLoadConfigs();

            Assert.IsFalse(result);
        }

        [Test]
        public void TryAutoLoadConfigsLoadsExistingConfig()
        {
            AnimationCreatorConfig config = new() { spriteNameRegex = "^AutoLoaded_.*$" };
            string configPath = AnimationCreatorConfig.GetConfigPath(_tempFolder);
            string fullPath = Path.GetFullPath(configPath);
            string json = WallstopStudios.UnityHelpers.Core.Serialization.Serializer.JsonStringify(
                config,
                pretty: true
            );
            File.WriteAllText(fullPath, json, System.Text.Encoding.UTF8);

            _window.animationSources.Add(TempFolderAsset);

            bool result = _window.TryAutoLoadConfigs();

            Assert.IsTrue(result);
            Assert.AreEqual("^AutoLoaded_.*$", _window.spriteNameRegex);
        }

        [Test]
        public void SaveAllKeepsIndependentDestinationsAndRecapturesMovedSprites()
        {
            Sprite[] sprites = CreateSpriteSheet();
            AnimationData clip = new()
            {
                animationName = "run",
                frames = { sprites[1], sprites[0], sprites[1] },
            };
            _window.animationData.Add(clip);
            string[] folders =
            {
                _tempFolder + "/one",
                _tempFolder + "/two",
                _tempFolder + "/three",
            };
            string[] paths = new string[folders.Length];
            for (int i = 0; i < folders.Length; ++i)
            {
                string childName = Path.GetFileName(folders[i]);
                Assert.That(AssetDatabase.CreateFolder(_tempFolder, childName), Is.Not.Empty);
                DefaultAsset folder = AssetDatabase.LoadAssetAtPath<DefaultAsset>(folders[i]);
                Assert.IsTrue(folder != null);
                _window.animationSources.Add(folder);
                paths[i] = AnimationCreatorConfig.GetConfigPath(folders[i]);
            }

            Assert.AreEqual(3, _window.SaveAllConfigs());
            byte[] prior = File.ReadAllBytes(paths[0]);
            CollectionAssert.AreEqual(prior, File.ReadAllBytes(paths[1]));
            CollectionAssert.AreEqual(prior, File.ReadAllBytes(paths[2]));
            string moved = _tempFolder + "/moved.asset";
            Assert.IsEmpty(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(sprites[0]), moved));
            _window.spriteNameRegex = "^changed";
            string blocked = paths[1] + DurableFile.TemporarySuffix + DurableFile.OwnershipSuffix;
            Directory.CreateDirectory(blocked);
            LogAssert.Expect(LogType.Error, new Regex("Failed to save config"));
            Assert.AreEqual(2, _window.SaveAllConfigs());
            byte[] current = File.ReadAllBytes(paths[0]);
            CollectionAssert.AreEqual(prior, File.ReadAllBytes(paths[1]));
            CollectionAssert.AreEqual(current, File.ReadAllBytes(paths[2]));
            AnimationCreatorConfig config = Serializer.JsonDeserialize<AnimationCreatorConfig>(
                File.ReadAllText(paths[2])
            );
            Assert.AreEqual("^changed", config.spriteNameRegex);
            CollectionAssert.AreEqual(
                new[] { moved, moved, moved },
                config.animationEntries[0].framePaths
            );
            Directory.Delete(blocked);
            Assert.AreEqual(3, _window.SaveAllConfigs());
            CollectionAssert.AreEqual(current, File.ReadAllBytes(paths[1]));
            Assert.IsTrue(_window.LoadConfig(folders[1]));
            CollectionAssert.AreEqual(
                new[] { sprites[1], sprites[0], sprites[1] },
                _window.animationData[0].frames
            );
        }

        [Test]
        public void SaveAllConfigsSavesToAllSources()
        {
            string tempFolder2 =
                "Assets/TestAnimCreatorPersist2_" + Guid.NewGuid().ToString("N")[..8];
            string tempFolder2Absolute = Path.GetFullPath(tempFolder2);
            EnsureFolder(tempFolder2);

            try
            {
                DefaultAsset folder2Asset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(
                    tempFolder2
                );
                _window.animationSources.Add(TempFolderAsset);
                _window.animationSources.Add(folder2Asset);

                int savedCount = _window.SaveAllConfigs();

                Assert.AreEqual(2, savedCount);

                string config1Path = Path.GetFullPath(
                    AnimationCreatorConfig.GetConfigPath(_tempFolder)
                );
                string config2Path = Path.GetFullPath(
                    AnimationCreatorConfig.GetConfigPath(tempFolder2)
                );

                Assert.IsTrue(File.Exists(config1Path));
                Assert.IsTrue(File.Exists(config2Path));
            }
            finally
            {
                if (Directory.Exists(tempFolder2Absolute))
                {
                    Assert.That(AssetDatabase.DeleteAsset(tempFolder2), Is.True);
                    Assert.That(Directory.Exists(tempFolder2Absolute), Is.False);
                    Assert.That(File.Exists(tempFolder2Absolute + ".meta"), Is.False);
                    _trackedFolders.Remove(tempFolder2);
                }
            }
        }

        [TestCase(false, TestName = "ConfigWrite.Save.DoesNotRefreshUnrelatedAsset")]
        [TestCase(true, TestName = "ConfigWrite.Delete.DoesNotRefreshUnrelatedAsset")]
        public void ConfigWritesDoNotRefreshUnrelatedAssets(bool delete)
        {
            AssetDatabase.DisallowAutoRefresh();
            using DisposableScope refresh = DisposableScope.Create(AssetDatabase.AllowAutoRefresh);
            if (delete)
            {
                Assert.That(_window.SaveConfig(_tempFolder), Is.True);
            }
            string unrelatedPath = _tempFolder + "/unrelated.txt";
            string unrelatedFullPath = Path.GetFullPath(unrelatedPath);
            File.WriteAllText(unrelatedFullPath, "Unrelated pending import");
            Assert.That(AssetDatabase.AssetPathToGUID(unrelatedPath), Is.Empty);

            bool changed = delete
                ? _window.DeleteConfig(_tempFolder)
                : _window.SaveConfig(_tempFolder);

            Assert.That(changed, Is.True);
            Assert.That(AssetDatabase.AssetPathToGUID(unrelatedPath), Is.Empty);
        }

        [Test]
        public void StreamingAssetsConfigSavesAndDeletesOnDisk()
        {
            string folder =
                "Assets/StreamingAssets/AnimationConfig_" + Guid.NewGuid().ToString("N");
            bool preserveStreamingAssets = Directory.Exists(Application.streamingAssetsPath);
            List<string> createdFolders;
            using (DisposableScope cleanup = DisposableScope.Create(CleanupTrackedFoldersAndAssets))
            {
                createdFolders = EnsureFolder(folder);
                string configPath = AnimationCreatorConfig.GetConfigPath(folder);
                Assert.That(_window.SaveConfig(folder), Is.True);
                Assert.That(File.Exists(Path.GetFullPath(configPath)), Is.True);
                Assert.That(_window.LoadConfig(folder), Is.True);
                Assert.That(_window.DeleteConfig(folder), Is.True);
                Assert.That(File.Exists(Path.GetFullPath(configPath)), Is.False);
                Assert.That(_window.LoadConfig(folder), Is.False);
            }
            for (int index = createdFolders.Count - 1; 0 <= index; --index)
            {
                string created = Path.GetFullPath(createdFolders[index]);
                Assert.That(Directory.Exists(created), Is.False);
                Assert.That(File.Exists(created + ".meta"), Is.False);
            }
            if (preserveStreamingAssets)
            {
                Assert.That(Directory.Exists(Application.streamingAssetsPath), Is.True);
            }
        }

        [TestCase(false, TestName = "ConfigFrames.MultipleSprites.PreserveOrderAndDuplicates")]
        [TestCase(true, TestName = "ConfigFrames.MovedSheet.PreserveOrderAndDuplicates")]
        public void SpriteSheetFramesSurviveSaveLoad(bool moveSheet)
        {
            Sprite[] sprites = CreateSpriteSheet();
            Sprite[] expected = { sprites[1], sprites[0], sprites[1] };
            _window.animationData.Add(
                new AnimationData { animationName = "Sheet", frames = new List<Sprite>(expected) }
            );
            Assert.That(_window.SaveConfig(_tempFolder), Is.True);
            if (moveSheet)
            {
                string source = AssetDatabase.GetAssetPath(sprites[0]);
                Assert.That(
                    AssetDatabase.MoveAsset(source, _tempFolder + "/moved.asset"),
                    Is.Empty
                );
            }
            _window.animationData.Clear();
            Assert.That(_window.LoadConfig(_tempFolder), Is.True);
            Assert.That(_window.animationData, Has.Count.EqualTo(1));
            Assert.That(_window.animationData[0].frames, Is.EqualTo(expected));
        }

        [Test]
        public void CurveDataPreservedThroughSaveLoad()
        {
            AnimationCurve original = AnimationCurve.EaseInOut(0f, 6f, 1f, 24f);
            original.preWrapMode = WrapMode.Loop;
            original.postWrapMode = WrapMode.PingPong;

            _window.animationData.Add(
                new AnimationData
                {
                    animationName = "CurveTest",
                    framerateMode = FramerateMode.Curve,
                    framesPerSecondCurve = original,
                }
            );

            _window.SaveConfig(_tempFolder);

            AnimationCreatorWindow newWindow =
                ScriptableObject.CreateInstance<AnimationCreatorWindow>();
            Track(newWindow);
            newWindow.LoadConfig(_tempFolder);

            AnimationCurve loaded = newWindow.animationData[0].framesPerSecondCurve;
            Assert.IsTrue(loaded != null);
            Assert.AreEqual(original.length, loaded.length);
            Assert.AreEqual(original.preWrapMode, loaded.preWrapMode);
            Assert.AreEqual(original.postWrapMode, loaded.postWrapMode);

            for (float t = 0f; t <= 1f; t += 0.1f)
            {
                Assert.AreEqual(
                    original.Evaluate(t),
                    loaded.Evaluate(t),
                    0.01f,
                    $"Curve value at t={t}"
                );
            }
        }

        [TestCase(".*", 2, TestName = "SpriteFilter.Sheet.FindsEverySprite")]
        [TestCase("^Run_1$", 1, TestName = "SpriteFilter.Sheet.MatchesIndividualSpriteName")]
        [TestCase("^Missing$", 0, TestName = "SpriteFilter.Sheet.RejectsUnmatchedNames")]
        public void SpriteFilteringIncludesEverySubsprite(string pattern, int expectedCount)
        {
            Sprite[] sprites = CreateSpriteSheet();
            _window.animationSources.Add(TempFolderAsset);
            _window.ApplyConfigToCurrentState(
                new AnimationCreatorConfig { spriteNameRegex = pattern }
            );
            Assert.That(_window._filteredSprites, Has.Count.EqualTo(expectedCount));
            foreach (Sprite sprite in sprites)
            {
                Assert.That(
                    _window._filteredSprites.Contains(sprite),
                    Is.EqualTo(Regex.IsMatch(sprite.name, pattern))
                );
            }
        }

        [TestCase(
            "missing-local",
            TestName = "ConfigFrames.UnavailableLocalId.DoesNotSubstituteFirstSprite"
        )]
        [TestCase(
            "missing-guid",
            TestName = "ConfigFrames.UnavailableAsset.DoesNotSubstituteLegacyPath"
        )]
        [TestCase(
            "invalid-guid",
            TestName = "ConfigFrames.MalformedGuid.DoesNotSubstituteLegacyPath"
        )]
        [TestCase("blank-guid", TestName = "ConfigFrames.BlankGuid.DoesNotSubstituteLegacyPath")]
        [TestCase("null", TestName = "ConfigFrames.NullReference.DoesNotSubstituteLegacyPath")]
        public void UnavailableSpriteIdentityDoesNotFallBackToAnotherSprite(string failure)
        {
            Sprite[] sprites = CreateSpriteSheet();
            _window.animationData.Add(
                new AnimationData
                {
                    frames = new List<Sprite> { sprites[0], sprites[1], sprites[0] },
                }
            );
            AnimationCreatorConfig config = _window.CreateConfigFromCurrentState();
            AnimationCreatorConfig.AnimationDataEntry entry = config.animationEntries[0];
            Assert.That(entry.frameReferences, Has.Count.EqualTo(3));
            switch (failure)
            {
                case "missing-local":
                    entry.frameReferences[1].localFileId = long.MaxValue;
                    break;
                case "missing-guid":
                    entry.frameReferences[1].guid = "0123456789abcdef0123456789abcdef";
                    break;
                case "invalid-guid":
                    entry.frameReferences[1].guid = "invalid";
                    break;
                case "blank-guid":
                    entry.frameReferences[1].guid = " ";
                    break;
                case "null":
                    entry.frameReferences[1] = null;
                    break;
            }
            _window.ApplyConfigToCurrentState(config);
            Assert.That(
                _window.animationData[0].frames,
                Is.EqualTo(new[] { sprites[0], sprites[0] })
            );
        }

        [Test]
        public void LegacyJsonRetainsPathBasedFirstSpriteLookup()
        {
            Sprite[] sprites = CreateSpriteSheet();
            string path = AssetDatabase.GetAssetPath(sprites[0]);
            string json =
                "{\"version\":1,\"animationEntries\":[{\"framePaths\":[\""
                + path
                + "\",\""
                + path
                + "\"]}]}";
            AnimationCreatorConfig config = JsonUtility.FromJson<AnimationCreatorConfig>(json);
            _window.ApplyConfigToCurrentState(config);
            Sprite first = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.That(first != null, Is.True);
            Assert.That(_window.animationData[0].frames, Is.EqualTo(new[] { first, first }));
        }

        [Test]
        public void ReimportedAndUppercaseSpriteIdentityStillResolves()
        {
            Sprite[] sprites = CreateSpriteSheet();
            _window.animationData.Add(
                new AnimationData { frames = new List<Sprite> { sprites[1] } }
            );
            AnimationCreatorConfig config = _window.CreateConfigFromCurrentState();
            AnimationSpriteReference reference = config.animationEntries[0].frameReferences[0];
            reference.guid = reference.guid.ToUpperInvariant();
            AssetDatabase.ImportAsset(
                AssetDatabase.GetAssetPath(sprites[0]),
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport
            );
            _window.ApplyConfigToCurrentState(
                JsonUtility.FromJson<AnimationCreatorConfig>(JsonUtility.ToJson(config))
            );
            Assert.That(_window.animationData[0].frames, Has.Count.EqualTo(1));
            Assert.That(_window.animationData[0].frames[0].name, Is.EqualTo("Run_1"));
            Assert.That(
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    _window.animationData[0].frames[0],
                    out string guid,
                    out long localFileId
                ),
                Is.True
            );
            Assert.That(guid, Is.EqualTo(reference.guid).IgnoreCase);
            Assert.That(localFileId, Is.EqualTo(reference.localFileId));
        }

        [Test]
        public void ApplyingSpriteReferencesSupportsUndoAndRedo()
        {
            Sprite[] sprites = CreateSpriteSheet();
            _window.animationData.Add(
                new AnimationData { frames = new List<Sprite> { sprites[1] } }
            );
            AnimationCreatorConfig config = _window.CreateConfigFromCurrentState();
            _window.animationData[0].frames[0] = sprites[0];
            Undo.ClearUndo(_window);
            _window.ApplyConfigToCurrentState(config);
            Undo.FlushUndoRecordObjects();
            Assert.That(_window.animationData[0].frames, Is.EqualTo(new[] { sprites[1] }));
            Undo.PerformUndo();
            Assert.That(_window.animationData[0].frames, Is.EqualTo(new[] { sprites[0] }));
            Undo.PerformRedo();
            Assert.That(_window.animationData[0].frames, Is.EqualTo(new[] { sprites[1] }));
            Undo.ClearUndo(_window);
        }

        [TestCase(2, TestName = "ConfigFrames.SharedSheets.PreserveBothAnimations")]
        [TestCase(32, TestName = "ConfigFrames.ManySharedSlices.PreserveBothAnimations")]
        public void SharedSpriteSheetsResolveAcrossAnimationsAndRepeatedLoads(int count)
        {
            Sprite[] first = CreateSpriteSheet(count, "first");
            Sprite[] second = CreateSpriteSheet(count, "second");
            List<Sprite> forward = new();
            List<Sprite> reverse = new();
            for (int index = 0; index < count; ++index)
            {
                forward.Add(first[index]);
                forward.Add(second[index]);
                forward.Add(first[index]);
                reverse.Insert(0, second[index]);
                reverse.Insert(0, first[index]);
            }
            _window.animationData.Add(new AnimationData { frames = forward });
            _window.animationData.Add(new AnimationData { frames = reverse });
            AnimationCreatorConfig config = JsonUtility.FromJson<AnimationCreatorConfig>(
                JsonUtility.ToJson(_window.CreateConfigFromCurrentState())
            );
            for (int iteration = 0; iteration < 3; ++iteration)
            {
                _window.ApplyConfigToCurrentState(config);
                Assert.That(_window.animationData, Has.Count.EqualTo(2));
                Assert.That(_window.animationData[0].frames, Is.EqualTo(forward));
                Assert.That(_window.animationData[1].frames, Is.EqualTo(reverse));
            }
        }

        private Sprite[] CreateSpriteSheet(int count = 2, string fileName = "sheet")
        {
            _ = TempFolderAsset;
            string path = _tempFolder + "/" + fileName + ".asset";
            Texture2D texture = new(count * 8, 8);
            AssetDatabase.CreateAsset(texture, path);
            for (int index = 0; index < count; ++index)
            {
                Sprite sprite = Sprite.Create(texture, new Rect(index * 8, 0, 8, 8), Vector2.zero);
                sprite.name = "Run_" + index;
                AssetDatabase.AddObjectToAsset(sprite, path);
            }
            EditorUtility.SetDirty(texture);
            Assert.IsTrue(ScopedAssetSave.TrySave(texture, out string error), error);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            List<Sprite> sprites = new();
            foreach (UnityEngine.Object asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Sprite sprite)
                {
                    sprites.Add(sprite);
                }
            }
            Assert.That(sprites, Has.Count.EqualTo(count));
            sprites.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
            return sprites.ToArray();
        }

        private sealed class EntryConverter
            : JsonConverter<AnimationCreatorConfig.AnimationDataEntry>
        {
            internal int Reads;
            internal bool ReturnNull;

            public override AnimationCreatorConfig.AnimationDataEntry Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                ++Reads;
                if (ReturnNull)
                {
                    reader.Skip();
                    return null;
                }

                throw new JsonException();
            }

            public override void Write(
                Utf8JsonWriter writer,
                AnimationCreatorConfig.AnimationDataEntry value,
                JsonSerializerOptions options
            )
            {
                throw new NotSupportedException();
            }
        }
    }
#endif
}
