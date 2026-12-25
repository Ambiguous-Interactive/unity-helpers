// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEditor.U2D;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.U2D;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class ScriptableSpriteAtlasSaveScopeTests : CommonTestBase
    {
        private const string FolderName = "ScriptableSpriteAtlasSaveScopeTests";
        private const string Root = "Assets/Temp/" + FolderName;
        private const string SpritePath = Root + "/Icon.png";

        private Sprite _sprite;
        private UnrelatedDirtyClip _unrelated;

        private static string ConfigPath(string name)
        {
            return $"{Root}/{name}Config.asset";
        }

        private static string AtlasPath(string name)
        {
            return $"{Root}/{name}.spriteatlas";
        }

        private static void ExpectSaveError(string path)
        {
            LogAssert.Expect(
                LogType.Error,
                new Regex("Failed to save.*" + Regex.Escape(path) + ".*read-only")
            );
        }

        private static void ExpectSharedOutputErrors(int count)
        {
            // Every refused configuration logs the same sorted list of owners.
            for (int index = 0; index < count; ++index)
            {
                LogAssert.Expect(
                    LogType.Error,
                    new Regex(
                        "Output path .* is shared by 'SharedConfig' "
                            + Regex.Escape($"({ConfigPath("Shared")}), 'TwinConfig' ")
                            + Regex.Escape($"({ConfigPath("Twin")})")
                    )
                );
            }
        }

        private static void AssertOwnsEveryRecipe(int expected)
        {
            string[] guids = AssetDatabase.FindAssets("t:ScriptableSpriteAtlas");
            foreach (string guid in guids)
            {
                StringAssert.StartsWith(
                    Root,
                    AssetDatabase.GUIDToAssetPath(guid),
                    "This test regenerates every atlas, so the project must hold only its own recipes."
                );
            }
            Assert.AreEqual(expected, guids.Length);
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            EnsureFolder(Root);
            Texture2D texture = Track(new Texture2D(8, 8));
            File.WriteAllBytes(SpritePath, texture.EncodeToPNG());
            TrackAssetPath(SpritePath);
            AssetDatabase.ImportAsset(SpritePath, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(SpritePath) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.SaveAndReimport();
            _sprite = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
            Assert.IsTrue(_sprite != null);
            _unrelated = new UnrelatedDirtyClip(Root);
        }

        [TearDown]
        public override void TearDown()
        {
            foreach (string path in _trackedAssetPaths)
            {
                if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                }
            }
            _unrelated?.Dispose();
            _unrelated = null;
            base.TearDown();
            CleanupTrackedFoldersAndAssets();
        }

        [Test]
        public void DirtyConfigWithCurrentOutputSavesOnlyTheConfig()
        {
            ScriptableSpriteAtlas config = CreateConfig("Dirty");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            byte[] atlasBytes = File.ReadAllBytes(AtlasPath("Dirty"));
            config.sourceFolderEntries.Add(new SourceFolderEntry { folderPath = Root });
            EditorUtility.SetDirty(config);

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));

            _unrelated.AssertUntouched();
            Assert.IsFalse(EditorUtility.IsDirty(config));
            StringAssert.Contains($"folderPath: {Root}", File.ReadAllText(ConfigPath("Dirty")));
            CollectionAssert.AreEqual(atlasBytes, File.ReadAllBytes(AtlasPath("Dirty")));
        }

        [Test]
        public void CleanConfigWithStaleOutputUpdatesTheAtlasAndKeepsItsGuid()
        {
            ScriptableSpriteAtlas config = CreateConfig("Stale");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            _unrelated.AssertUntouched();
            string guid = AssetDatabase.AssetPathToGUID(AtlasPath("Stale"));
            config.padding = 8;
            Assert.IsFalse(EditorUtility.IsDirty(config));

            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));

            _unrelated.AssertUntouched();
            AssertSavedAtlas("Stale", 8);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(AtlasPath("Stale")));
            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void UndoRecordingLeavesNothingToSaveAfterAnUpdate()
        {
            ScriptableSpriteAtlas config = CreateConfig("Undo");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            config.padding = 8;
            config.spritesToPack.Add(null);
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));

            Undo.FlushUndoRecordObjects();

            Assert.IsFalse(EditorUtility.IsDirty(config));
            Assert.IsFalse(
                EditorUtility.IsDirty(AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasPath("Undo")))
            );
            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingSpriteCleanupIsSavedWithTheConfig(bool outputIsCurrent)
        {
            ScriptableSpriteAtlas config = CreateConfig("Cleanup");
            if (outputIsCurrent)
            {
                Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            }
            config.spritesToPack.Add(null);

            Assert.AreEqual(!outputIsCurrent, ScriptableSpriteAtlasGenerator.Generate(config));

            _unrelated.AssertUntouched();
            Assert.IsFalse(EditorUtility.IsDirty(config));
            AssetDatabase.ImportAsset(
                ConfigPath("Cleanup"),
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate
            );
            CollectionAssert.AreEqual(
                new[] { _sprite },
                AssetDatabase
                    .LoadAssetAtPath<ScriptableSpriteAtlas>(ConfigPath("Cleanup"))
                    .spritesToPack
            );
            AssertSavedAtlas("Cleanup", config.padding);
            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));
        }

        [Test]
        public void CurrentAtlasReportsNoChange()
        {
            ScriptableSpriteAtlas config = CreateConfig("Current");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            byte[] configBytes = File.ReadAllBytes(ConfigPath("Current"));
            byte[] atlasBytes = File.ReadAllBytes(AtlasPath("Current"));

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));

            _unrelated.AssertUntouched();
            CollectionAssert.AreEqual(configBytes, File.ReadAllBytes(ConfigPath("Current")));
            CollectionAssert.AreEqual(atlasBytes, File.ReadAllBytes(AtlasPath("Current")));
        }

        [Test]
        public void ReadOnlyAtlasFailsThenSavesOnTheNextCall()
        {
            ScriptableSpriteAtlas config = CreateConfig("Locked");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            string path = AtlasPath("Locked");
            byte[] atlasBytes = File.ReadAllBytes(path);
            config.padding = 8;
            File.SetAttributes(path, FileAttributes.ReadOnly);
            ExpectSaveError(path);

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));

            _unrelated.AssertUntouched();
            CollectionAssert.AreEqual(atlasBytes, File.ReadAllBytes(path));
            Assert.IsTrue(
                EditorUtility.IsDirty(AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path)),
                "An atlas that was not written must stay dirty."
            );

            File.SetAttributes(path, FileAttributes.Normal);
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            AssertSavedAtlas("Locked", 8);
            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void RecipeBuiltInCodeGeneratesItsAtlas()
        {
            ScriptableSpriteAtlas config = Track(
                ScriptableObject.CreateInstance<ScriptableSpriteAtlas>()
            );
            config.name = "InMemory";
            config.outputSpriteAtlasDirectory = Root;
            config.outputSpriteAtlasName = "InMemory";
            config.spritesToPack.Add(_sprite);
            TrackAssetPath(AtlasPath("InMemory"));

            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));

            Assert.IsTrue(File.Exists(AtlasPath("InMemory")));
            Assert.IsFalse(EditorUtility.IsPersistent(config));
            _unrelated.AssertUntouched();
        }

        [Test]
        public void ReadOnlyConfigFailsBeforeCreatingTheAtlas()
        {
            ScriptableSpriteAtlas config = CreateConfig("LockedConfig");
            string path = ConfigPath("LockedConfig");
            byte[] configBytes = File.ReadAllBytes(path);
            config.padding = 8;
            EditorUtility.SetDirty(config);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            ExpectSaveError(path);

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));

            _unrelated.AssertUntouched();
            Assert.IsTrue(EditorUtility.IsDirty(config));
            CollectionAssert.AreEqual(configBytes, File.ReadAllBytes(path));
            Assert.IsFalse(File.Exists(AtlasPath("LockedConfig")));

            File.SetAttributes(path, FileAttributes.Normal);
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(config));
            AssertSavedAtlas("LockedConfig", 8);
        }

        [Test]
        public void GenerateAllSavesOnlyProcessedConfigsAndAtlases()
        {
            ScriptableSpriteAtlas first = CreateConfig("First");
            ScriptableSpriteAtlas second = CreateConfig("Second");
            second.padding = 8;
            EditorUtility.SetDirty(second);
            AssertOwnsEveryRecipe(2);

            Assert.IsTrue(ScriptableSpriteAtlasGenerator.TryGenerateAll(out int changed));

            Assert.AreEqual(2, changed);
            _unrelated.AssertUntouched();
            Assert.IsFalse(EditorUtility.IsDirty(second));
            AssertSavedAtlas("First", first.padding);
            AssertSavedAtlas("Second", 8);

            first.padding = 16;
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.TryGenerateAll(out changed));
            Assert.AreEqual(1, changed);
            _unrelated.AssertUntouched();
            AssertSavedAtlas("First", 16);
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.TryGenerateAll(out changed));
            Assert.AreEqual(0, changed);
        }

        [Test]
        public void GenerateAllReportsFailureAndStillSavesOtherAtlases()
        {
            ScriptableSpriteAtlas locked = CreateConfig("First");
            CreateConfig("Second");
            EditorUtility.SetDirty(locked);
            File.SetAttributes(ConfigPath("First"), FileAttributes.ReadOnly);
            AssertOwnsEveryRecipe(2);
            ExpectSaveError(ConfigPath("First"));

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.TryGenerateAll(out int changed));

            Assert.AreEqual(1, changed);
            _unrelated.AssertUntouched();
            Assert.IsTrue(EditorUtility.IsDirty(locked));
            Assert.IsFalse(File.Exists(AtlasPath("First")));
            AssertSavedAtlas("Second", 4);
        }

        [TestCase(Root, "Shared", TestName = "SharedOutput.SamePath")]
        [TestCase(Root, "SHARED", TestName = "SharedOutput.OtherCase")]
        [TestCase(Root + "//", "Shared", TestName = "SharedOutput.RepeatedSeparator")]
        [TestCase(
            "Assets\\Temp\\" + FolderName,
            "Shared",
            TestName = "SharedOutput.BackslashSeparator"
        )]
        public void GenerateAllRefusesEveryConfigOfASharedOutput(string directory, string name)
        {
            ScriptableSpriteAtlas shared = CreateConfig("Shared");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(shared));
            ScriptableSpriteAtlas twin = CreateConfig("Twin");
            CreateConfig("Alone");
            AssertOwnsEveryRecipe(3);
            byte[] atlasBytes = File.ReadAllBytes(AtlasPath("Shared"));
            byte[] sharedBytes = File.ReadAllBytes(ConfigPath("Shared"));
            byte[] twinBytes = File.ReadAllBytes(ConfigPath("Twin"));
            shared.padding = 16;
            shared.spritesToPack.Add(null);
            EditorUtility.SetDirty(shared);
            twin.outputSpriteAtlasDirectory = directory;
            twin.outputSpriteAtlasName = name;
            twin.padding = 8;
            twin.spritesToPack.Add(null);
            EditorUtility.SetDirty(twin);
            ExpectSharedOutputErrors(2);

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.TryGenerateAll(out int changed));

            Assert.AreEqual(1, changed);
            AssertSavedAtlas("Alone", 4);
            CollectionAssert.AreEqual(atlasBytes, File.ReadAllBytes(AtlasPath("Shared")));
            CollectionAssert.AreEqual(sharedBytes, File.ReadAllBytes(ConfigPath("Shared")));
            CollectionAssert.AreEqual(twinBytes, File.ReadAllBytes(ConfigPath("Twin")));
            Assert.AreEqual(2, shared.spritesToPack.Count);
            Assert.AreEqual(2, twin.spritesToPack.Count);
            Assert.IsFalse(File.Exists(AtlasPath("Twin")));
            _unrelated.AssertUntouched();
        }

        [TestCase(
            Root + "/../" + FolderName,
            "Shared",
            TestName = "RejectedOutput.ParentSegmentInDirectory"
        )]
        [TestCase(
            "Assets/Temp",
            "./" + FolderName + "/Shared",
            TestName = "RejectedOutput.RelativeSegmentInName"
        )]
        public void ConfigWithARejectedPathDoesNotBlockAValidConfig(string directory, string name)
        {
            CreateConfig("Shared");
            ScriptableSpriteAtlas twin = CreateConfig("Twin");
            twin.outputSpriteAtlasDirectory = directory;
            twin.outputSpriteAtlasName = name;
            AssertOwnsEveryRecipe(2);
            LogAssert.Expect(LogType.Error, new Regex("'TwinConfig': Output atlas path"));

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.TryGenerateAll(out int changed));

            Assert.AreEqual(1, changed);
            AssertSavedAtlas("Shared", 4);
        }

        [Test]
        public void ConfigThatCannotBeWrittenIsNamedOnceAndDoesNotStopOtherConfigs()
        {
            ScriptableSpriteAtlas broken = CreateConfig("Broken");
            broken.outputSpriteAtlasDirectory = SpritePath;
            CreateConfig("Usable");
            AssertOwnsEveryRecipe(2);
            // A file cannot be a folder. Unity logs its own errors, and their text depends on its version.
            using EditorLogScope logs = new();
            bool previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Assert.IsFalse(ScriptableSpriteAtlasGenerator.TryGenerateAll(out int changed));
                Assert.AreEqual(1, changed);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = previousIgnore;
            }

            int namedErrors = 0;
            foreach (EditorLogScope.LogRecord error in logs.Errors)
            {
                if (
                    error.Condition.StartsWith(
                        "'BrokenConfig': Failed",
                        System.StringComparison.Ordinal
                    )
                )
                {
                    ++namedErrors;
                }
            }
            Assert.AreEqual(1, namedErrors);
            AssertSavedAtlas("Usable", 4);
        }

        [Test]
        public void WindowGenerateAllRefusesASharedOutput()
        {
            ScriptableSpriteAtlas shared = CreateConfig("Shared");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(shared));
            byte[] atlasBytes = File.ReadAllBytes(AtlasPath("Shared"));
            ScriptableSpriteAtlas twin = CreateConfig("Twin");
            twin.outputSpriteAtlasName = "Shared";
            twin.padding = 8;
            CreateConfig("Alone");
            AssertOwnsEveryRecipe(3);
            ScriptableSpriteAtlasEditor window = Track(
                ScriptableObject.CreateInstance<ScriptableSpriteAtlasEditor>()
            );
            window.LoadAtlasConfigs();
            ExpectSharedOutputErrors(2);

            window.GenerateAllAtlases();

            CollectionAssert.AreEqual(atlasBytes, File.ReadAllBytes(AtlasPath("Shared")));
            AssertSavedAtlas("Alone", 4);
            _unrelated.AssertUntouched();
        }

        [Test]
        public void GenerateRefusesASharedOutputUntilOneConfigMoves()
        {
            ScriptableSpriteAtlas shared = CreateConfig("Shared");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(shared));
            byte[] atlasBytes = File.ReadAllBytes(AtlasPath("Shared"));
            ScriptableSpriteAtlas twin = CreateConfig("Twin");
            twin.outputSpriteAtlasName = "Shared";
            twin.padding = 8;
            ExpectSharedOutputErrors(2);

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(twin));
            Assert.IsFalse(ScriptableSpriteAtlasGenerator.GenerateWithoutRefresh(twin));

            CollectionAssert.AreEqual(atlasBytes, File.ReadAllBytes(AtlasPath("Shared")));
            List<string> differences = new();
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.TryFindDrift(shared, differences));
            Assert.AreEqual(1, differences.Count, string.Join("; ", differences));
            StringAssert.Contains(ConfigPath("Shared"), differences[0]);
            StringAssert.Contains(ConfigPath("Twin"), differences[0]);

            twin.outputSpriteAtlasName = "Twin";
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(twin));
            AssertSavedAtlas("Twin", 8);
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.TryFindDrift(shared, differences));
            Assert.IsEmpty(differences);
        }

        [Test]
        public void CopyOfAConfigAssetStillUpdatesTheAtlas()
        {
            ScriptableSpriteAtlas owned = CreateConfig("Owned");
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(owned));
            byte[] configBytes = File.ReadAllBytes(ConfigPath("Owned"));
            ScriptableSpriteAtlas copy = Track(Object.Instantiate(owned));
            copy.padding = 8;

            Assert.IsTrue(ScriptableSpriteAtlasGenerator.Generate(copy));

            AssertSavedAtlas("Owned", 8);
            CollectionAssert.AreEqual(configBytes, File.ReadAllBytes(ConfigPath("Owned")));
            List<string> differences = new();
            Assert.IsTrue(ScriptableSpriteAtlasGenerator.TryFindDrift(copy, differences));
            Assert.IsEmpty(differences);
        }

        [Test]
        public void OutputNameThatNoPathCanContainFailsWithoutStoppingOtherConfigs()
        {
            ScriptableSpriteAtlas unusable = CreateConfig("Unusable");
            unusable.outputSpriteAtlasName = "Un\0usable";
            ScriptableSpriteAtlas usable = CreateConfig("Usable");
            AssertOwnsEveryRecipe(2);
            LogAssert.Expect(
                LogType.Error,
                new Regex("'UnusableConfig': Output directory or file name has a character")
            );

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.TryGenerateAll(out int changed));

            Assert.IsTrue(unusable.FullOutputPath == null);
            Assert.AreEqual(1, changed);
            AssertSavedAtlas("Usable", 4);
            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(usable));
        }

        [Test]
        public void CreatedConfigsNeverStartWithAnOutputThatIsInUse()
        {
            ScriptableSpriteAtlas first = CreateDefaultConfig("DefaultFirst");
            ScriptableSpriteAtlas second = CreateDefaultConfig("DefaultSecond");
            Assert.AreNotEqual(first.FullOutputPath, second.FullOutputPath);
            StringAssert.Contains(
                $"outputSpriteAtlasName: {second.outputSpriteAtlasName}",
                File.ReadAllText(ConfigPath("DefaultSecond"))
            );

            string occupied = second.FullOutputPath;
            EnsureFolder(second.outputSpriteAtlasDirectory);
            Assert.IsTrue(AssetDatabase.DeleteAsset(ConfigPath("DefaultSecond")));
            AssetDatabase.CreateAsset(new SpriteAtlas(), occupied);
            TrackAssetPath(occupied);
            ScriptableSpriteAtlas third = CreateDefaultConfig("DefaultThird");
            Assert.AreNotEqual(first.FullOutputPath, third.FullOutputPath);
            Assert.AreNotEqual(occupied, third.FullOutputPath);
        }

        [Test]
        public void WindowGenerateAllSavesOnlyItsAtlases()
        {
            CreateConfig("First");
            CreateConfig("Second");
            AssertOwnsEveryRecipe(2);
            ScriptableSpriteAtlasEditor window = Track(
                ScriptableObject.CreateInstance<ScriptableSpriteAtlasEditor>()
            );
            window.LoadAtlasConfigs();

            window.GenerateAllAtlases();

            _unrelated.AssertUntouched();
            AssertSavedAtlas("First", 4);
            AssertSavedAtlas("Second", 4);
        }

        [Test]
        public void OutputThatIsAFolderIsReportedAndKept()
        {
            ScriptableSpriteAtlas config = CreateConfig("Folder");
            string folder = AtlasPath("Folder");
            Assert.IsNotEmpty(AssetDatabase.CreateFolder(Root, Path.GetFileName(folder)));
            LogAssert.Expect(
                LogType.Error,
                new Regex($"{Regex.Escape(folder)}' is occupied by another asset")
            );

            Assert.IsFalse(ScriptableSpriteAtlasGenerator.Generate(config));

            Assert.IsTrue(AssetDatabase.IsValidFolder(folder));
        }

        [Test]
        public void CreatingConfigLeavesUnrelatedAssetUnsaved()
        {
            string path = ConfigPath("Created");
            TrackAssetPath(path);

            Assert.IsTrue(
                ScriptableSpriteAtlasGenerator.TryCreateConfig(
                    path,
                    out ScriptableSpriteAtlas config,
                    out string error
                ),
                error
            );

            _unrelated.AssertUntouched();
            Assert.IsTrue(File.Exists(path));
            Assert.IsFalse(EditorUtility.IsDirty(config));
        }

        [Test]
        public void UncompressingSourcesWritesOnlyTheirImportSettings()
        {
            ScriptableSpriteAtlas config = CreateConfig("Uncompressed");

            Assert.IsTrue(
                ScriptableSpriteAtlasGenerator.TrySetSourceTexturesUncompressed(
                    config,
                    true,
                    out int changed,
                    out string error
                ),
                error
            );

            Assert.AreEqual(1, changed);
            _unrelated.AssertUntouched();
            StringAssert.Contains("textureCompression: 0", File.ReadAllText(SpritePath + ".meta"));
        }

        private ScriptableSpriteAtlas CreateDefaultConfig(string name)
        {
            string path = ConfigPath(name);
            TrackAssetPath(path);
            Assert.IsTrue(
                ScriptableSpriteAtlasGenerator.TryCreateConfig(
                    path,
                    out ScriptableSpriteAtlas config,
                    out string error
                ),
                error
            );
            return config;
        }

        private ScriptableSpriteAtlas CreateConfig(string name)
        {
            ScriptableSpriteAtlas config = ScriptableObject.CreateInstance<ScriptableSpriteAtlas>(); // UNH-SUPPRESS: Asset becomes persistent via CreateAsset below
            config.outputSpriteAtlasDirectory = Root;
            config.outputSpriteAtlasName = name;
            config.padding = 4;
            config.spritesToPack.Add(_sprite);
            AssetDatabase.CreateAsset(config, ConfigPath(name));
            TrackAssetPath(ConfigPath(name));
            TrackAssetPath(AtlasPath(name));
            Assert.IsFalse(EditorUtility.IsDirty(config));
            return config;
        }

        private void AssertSavedAtlas(string name, int padding)
        {
            string path = AtlasPath(name);
            StringAssert.Contains(
                $"padding: {padding}\n",
                File.ReadAllText(path).Replace("\r", "")
            );
            AssetDatabase.ImportAsset(
                path,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate
            );
            SpriteAtlas atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(path);
            Assert.IsTrue(atlas != null, path);
            Assert.IsFalse(EditorUtility.IsDirty(atlas), path);
            Assert.AreEqual(padding, atlas.GetPackingSettings().padding);
            CollectionAssert.AreEqual(new Object[] { _sprite }, atlas.GetPackables());
        }
    }
#endif
}
