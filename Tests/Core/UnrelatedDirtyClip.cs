// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_EDITOR
    using System;
    using System.IO;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using Object = UnityEngine.Object;

    /// <summary>Owns a saved clip with an unsaved edit that the code under test must not write.</summary>
    public sealed class UnrelatedDirtyClip : IDisposable
    {
        private const float SavedFrameRate = 24f;
        private const float EditedFrameRate = 48f;

        private readonly string _assetPath;
        private readonly AnimationClip _clip;
        private readonly byte[] _savedBytes;

        public UnrelatedDirtyClip(string folder)
        {
            // A new path and a finished import stop a late import from reloading the edited clip.
            _assetPath = $"{folder}/Unrelated-{Guid.NewGuid():N}.anim";
            AssetDatabase.CreateAsset(new AnimationClip { frameRate = SavedFrameRate }, _assetPath);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            _clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(_assetPath);
            _savedBytes = File.ReadAllBytes(_assetPath);
            _clip.frameRate = EditedFrameRate;
            EditorUtility.SetDirty(_clip);
            AssertUntouched();
        }

        public void Dispose()
        {
            AssetDatabase.DeleteAsset(_assetPath);
        }

        public void AssertUntouched()
        {
            Assert.That(_clip != null, Is.True, "The unrelated clip was unloaded.");
            Assert.That(_clip.frameRate, Is.EqualTo(EditedFrameRate), "In-memory edit was lost.");
            Assert.That(EditorUtility.IsDirty(_clip), Is.True, "Unrelated clip was marked clean.");
            Assert.That(
                File.ReadAllBytes(_assetPath),
                Is.EqualTo(_savedBytes),
                "Unrelated clip was written to disk."
            );
        }
    }
#endif
}
