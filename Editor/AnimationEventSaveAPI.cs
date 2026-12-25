// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor
{
#if UNITY_EDITOR
    using System;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.Utils;

    /// <summary>
    /// Saves animation events and an optional frame rate from editor code.
    /// </summary>
    public static class AnimationEventSaveAPI
    {
        /// <summary>
        /// Tries to save events and an optional frame rate to a clip.
        /// </summary>
        /// <remarks>
        /// When the clip's file cannot be written, the clip keeps the new events in memory and stays unsaved,
        /// so a later save can still write them. A clip that is not an asset is only changed in memory.
        /// </remarks>
        public static bool TrySave(
            AnimationClip clip,
            AnimationEvent[] events,
            float? frameRate,
            out string error
        )
        {
            if (clip == null)
            {
                error = "Animation clip is missing.";
                return false;
            }

            if (events == null)
            {
                error = "Animation events are missing.";
                return false;
            }

            foreach (AnimationEvent animationEvent in events)
            {
                if (animationEvent == null)
                {
                    error = "Animation events cannot contain null entries.";
                    return false;
                }
            }

            if (
                frameRate.HasValue
                && (
                    float.IsNaN(frameRate.Value)
                    || float.IsInfinity(frameRate.Value)
                    || frameRate.Value <= 0f
                )
            )
            {
                error = "Frame rate must be finite and positive.";
                return false;
            }

            try
            {
                Undo.RecordObject(clip, "Save Animation Events");
                AnimationUtility.SetAnimationEvents(clip, events);
                if (frameRate.HasValue)
                {
                    clip.frameRate = frameRate.Value;
                }

                EditorUtility.SetDirty(clip);
                if (!string.IsNullOrWhiteSpace(AssetDatabase.GetAssetPath(clip)))
                {
                    // Unity reports a failed write only through the log and the dirty flag.
                    return ScopedAssetSave.TrySave(clip, out error);
                }

                AssetDatabase.SaveAssetIfDirty(clip);
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }
    }
#endif
}
