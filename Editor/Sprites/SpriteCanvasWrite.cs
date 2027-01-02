// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using System.Threading;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.Experimental.Rendering;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Utils;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>Keeps a sprite PNG and its import settings together across a failed canvas change.</summary>
    internal sealed class SpriteCanvasWrite
    {
        private const string MetaExtension = ".meta";
        private readonly string _path;
        private readonly string _file;
        private readonly string _meta;
        private readonly string _guid;
        private readonly Vector2Int _size;
        private readonly byte[] _original;
        private readonly byte[] _metadata;

        internal SpriteCanvasWrite(string path, Vector2Int size, byte[] original, byte[] metadata)
        {
            _path = path;
            _file = SourceImageFile.ToPhysicalPath(path);
            _meta = _file + MetaExtension;
            _guid = AssetDatabase.AssetPathToGUID(path);
            _size = size;
            _original = original;
            _metadata = metadata;
        }

        private static void RequireContents(string path, byte[] expected)
        {
            if (
                !DurableFile.TryReadAllBytes(path, out PooledArray<byte> bytes, out Exception error)
            )
            {
                throw error;
            }
            using (bytes)
            {
                if (!Objects.BytesEqual(expected, bytes.array.AsSpan(0, bytes.length)))
                {
                    throw new IOException($"'{path}' changed during import.");
                }
            }
        }

        internal string Publish(
            TextureImporter importer,
            TextureImporterSettings settings,
            SingleSpriteShapes shapes,
            in SpriteCropper.CropComputation crop,
            byte[] png
        )
        {
            // Refuse stale settings before touching the PNG. Check again after the swap.
            RequireContents(_meta, _metadata);
            const string UndoLabel = "Grow Sprite Canvas Import Settings Only";
            using UndoGroupScope undo = shapes == null ? default : UndoGroupScope.Begin(UndoLabel);
            if (shapes != null && !undo.IsHeld)
            {
                return "Could not start an Undo group for the import settings.";
            }
            byte[] writtenMeta = _metadata;
            if (
                !DurableFile.TryCompareThenReplaceBytes(
                    _file,
                    _original,
                    png,
                    out Exception writeError
                )
            )
            {
                return writeError.Message;
            }
            try
            {
                RequireContents(_meta, _metadata);
                if (shapes != null)
                {
                    SpriteCropperAPI.SetCanvasSettings(settings, _size.x, _size.y, crop);
                    Undo.RecordObject(importer, UndoLabel);
                    importer.SetTextureSettings(settings);
                    shapes.Translate(
                        importer,
                        SpriteCropperAPI.ShapeOffset(_size.x, _size.y, crop)
                    );
                    EditorUtility.SetDirty(importer);
                    if (
                        !ImportSettingsSave.TrySave(
                            importer,
                            reimport: false,
                            settingsChanged: true,
                            out string saveError
                        )
                    )
                    {
                        throw new IOException(saveError);
                    }
                    // Take ownership of exactly the settings Unity wrote, before any import callbacks.
                    writtenMeta = File.ReadAllBytes(_meta);
                }
                ImportAndVerify(new Vector2Int(crop.CropWidth, crop.CropHeight), png, writtenMeta);
                if (shapes != null)
                {
                    Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(_path);
                    if (
                        sprite == null
                        || !Mathf.Approximately(sprite.pivot.x, crop.NewPivot.x * crop.CropWidth)
                        || !Mathf.Approximately(sprite.pivot.y, crop.NewPivot.y * crop.CropHeight)
                        || sprite.border != settings.spriteBorder
                    )
                    {
                        throw new IOException(
                            "The imported pivot or border did not match the canvas."
                        );
                    }
                }
                return null;
            }
            catch (Exception failure)
            {
                return Restore(png, writtenMeta, failure.Message, undo);
            }
            finally
            {
                if (shapes != null)
                {
                    // Diff the final importer. A restored change must not leave a grown pivot in Redo.
                    Undo.FlushUndoRecordObjects();
                }
            }
        }

        private void ImportAndVerify(Vector2Int size, byte[] png, byte[] metadata)
        {
            string nativeError = null;
            string meta = _path + MetaExtension;
            string absolute = _file.SanitizePath();
            string absoluteMeta = absolute + MetaExtension;
            Application.LogCallback capture = (message, _, type) =>
            {
                if (type is LogType.Error or LogType.Exception or LogType.Assert && message != null)
                {
                    string normalized = message.SanitizePath();
                    if (
                        Helpers.HasAssetPathToken(normalized, _path)
                        || Helpers.HasAssetPathToken(normalized, meta)
                        || Helpers.HasAssetPathToken(normalized, absolute)
                        || Helpers.HasAssetPathToken(normalized, absoluteMeta)
                    )
                    {
                        Interlocked.CompareExchange(ref nativeError, message, null);
                    }
                }
            };
            Application.logMessageReceivedThreaded += capture;
            try
            {
                AssetDatabase.ImportAsset(
                    _path,
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport
                );
            }
            finally
            {
                Application.logMessageReceivedThreaded -= capture;
            }

            string failure = Volatile.Read(ref nativeError);
            if (failure != null)
            {
                throw new IOException(failure);
            }
            RequireContents(_file, png);
            RequireContents(_meta, metadata);
            Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(_path);
            if (
                imported == null
                || imported.width != size.x
                || imported.height != size.y
                || !string.Equals(
                    _guid,
                    AssetDatabase.AssetPathToGUID(_path),
                    StringComparison.Ordinal
                )
            )
            {
                throw new IOException("The imported size or asset GUID did not match the PNG.");
            }
            if (
                size != _size
                && imported.graphicsFormat != GraphicsFormat.None
                && !GraphicsFormatUtility.HasAlphaChannel(imported.graphicsFormat)
            )
            {
                throw new IOException(
                    $"The imported format {imported.format} discarded the clear pixels."
                );
            }
        }

        private string Restore(byte[] png, byte[] metadata, string failure, in UndoGroupScope undo)
        {
            try
            {
                // If either file changed in a callback, leave both alone. Check again at each swap.
                RequireContents(_file, png);
                RequireContents(_meta, metadata);
                if (
                    !DurableFile.TryCompareThenReplaceBytes(
                        _file,
                        png,
                        _original,
                        out Exception restoreError
                    )
                    || (
                        !Objects.BytesEqual(metadata, _metadata)
                        && !DurableFile.TryCompareThenReplaceBytes(
                            _meta,
                            metadata,
                            _metadata,
                            out restoreError
                        )
                    )
                )
                {
                    throw restoreError;
                }
                ImportAndVerify(_size, _original, _metadata);
                // An import can turn the grown settings into an Undo step before they are restored.
                undo.Revert();
                return $"{failure} Restored the original PNG and import settings.";
            }
            catch (Exception restoreFailure)
            {
                string error = $"{failure} Could not verify restoration. {restoreFailure.Message}";
                try
                {
                    string directory = Path.Combine(
                        Path.GetDirectoryName(Application.dataPath),
                        "Library",
                        "SpriteCanvasRecovery",
                        Guid.NewGuid().ToString("N")
                    );
                    Directory.CreateDirectory(directory);
                    string backup = Path.Combine(directory, Path.GetFileName(_file));
                    if (
                        !DurableFile.TryWriteNewBytes(backup, _original, out Exception backupError)
                        || !DurableFile.TryWriteNewBytes(
                            backup + MetaExtension,
                            _metadata,
                            out backupError
                        )
                    )
                    {
                        throw backupError;
                    }
                    return $"{error} Inspect both files before retrying. Originals saved in '{directory}'.";
                }
                catch (Exception backupFailure)
                {
                    return $"{error} Could not save recovery copies. {backupFailure.Message} Restore both files from your backup.";
                }
            }
        }
    }
#endif
}
