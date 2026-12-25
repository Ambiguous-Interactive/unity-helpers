// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tests.Core;

    public abstract class SpriteAssetTestBase : CommonTestBase
    {
        protected const string RemovedTypeName = "RemovedTestNode";

        // Unity may log the removed type as a warning or an error. Any other error still fails.
        protected static void RunWithRemovedType(Action action)
        {
            string unexpectedError = null;
            Application.LogCallback recordError = (message, _, type) =>
            {
                if (
                    type is LogType.Error or LogType.Exception or LogType.Assert
                    && !Regex.IsMatch(
                        message,
                        RemovedTypeName
                            + "|SerializeReference|managed (type|reference)|missing type",
                        RegexOptions.IgnoreCase
                    )
                )
                {
                    unexpectedError ??= message;
                }
            };
            bool previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += recordError;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= recordError;
                LogAssert.ignoreFailingMessages = previousIgnore;
            }

            Assert.IsTrue(unexpectedError == null, unexpectedError);
        }

        protected static void ReplaceInFile(string path, string oldText, string newText)
        {
            string saved = File.ReadAllText(path);
            StringAssert.Contains(oldText, saved);
            File.WriteAllText(path, saved.Replace(oldText, newText));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }

        protected Sprite CreateSprite(string path)
        {
            Texture2D texture = Track(new Texture2D(8, 8));
            File.WriteAllBytes(path, texture.EncodeToPNG());
            TrackAssetPath(path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Assert.IsTrue(importer != null);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.SaveAndReimport();
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            Assert.IsTrue(sprite != null);
            return sprite;
        }
    }
#endif
}
