// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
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

        /* Unity 2021.3 and 2022.3 crashed when a base prefab lost its script while it and a variant were
           loaded. Deleting the assets unloads them, so the changed files import as new ones. Dependents are
           assets built on the changed one, such as its variants. */
        protected static void ReplaceInFile(
            string path,
            string oldText,
            string newText,
            params string[] dependents
        )
        {
            string saved = File.ReadAllText(path);
            StringAssert.Contains(oldText, saved);
            List<string> paths = new() { path };
            paths.AddRange(dependents);
            List<string> texts = paths.ConvertAll(File.ReadAllText);
            List<string> metas = paths.ConvertAll(static file => File.ReadAllText(file + ".meta"));
            List<UnityEngine.Object> loaded = paths.ConvertAll(AssetDatabase.LoadMainAssetAtPath);
            texts[0] = saved.Replace(oldText, newText);
            for (int index = paths.Count - 1; 0 <= index; --index)
            {
                Assert.IsTrue(AssetDatabase.DeleteAsset(paths[index]), paths[index]);
            }
            for (int index = 0; index < paths.Count; ++index)
            {
                Assert.IsTrue(loaded[index] == null, $"'{paths[index]}' is still loaded.");
                File.WriteAllText(paths[index] + ".meta", metas[index]);
                File.WriteAllText(paths[index], texts[index]);
            }
            foreach (string file in paths)
            {
                AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport);
            }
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
