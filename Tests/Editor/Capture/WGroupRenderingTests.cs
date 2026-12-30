// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Capture
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.UIElements;
    using WallstopStudios.UnityHelpers.Editor.Utils.WGroup;
    using WallstopStudios.UnityHelpers.Tests.Capture.Targets;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>Checks the colors of controls inside group boxes.</summary>
    [TestFixture]
    public sealed class WGroupRenderingTests : CommonTestBase
    {
        private static WGroupDefinition CreateGroup(int depth)
        {
            const string Path = nameof(AdvancedButtonLayout.property1);
            WGroupDefinition group = null;
            for (int level = 0; level < depth; ++level)
            {
                string name = $"Level {level}";
                WGroupDefinition parent = new(
                    name,
                    name,
                    collapsible: false,
                    startCollapsed: false,
                    hideHeader: false,
                    propertyPaths: new[] { Path },
                    anchorPropertyPath: Path,
                    anchorIndex: 0,
                    declarationOrder: 0
                );
                if (group != null)
                {
                    parent.AddChildGroup(group);
                }
                parent.BuildContent();
                group = parent;
            }
            return group;
        }

        private static void DrawMarker(Color color)
        {
            Rect rect = GUILayoutUtility.GetRect(24f, 16f);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, color);
            }
        }

        /// <summary>Checks that the background does not dim the property at the given depth.</summary>
        [TestCase(1)]
        [TestCase(3)]
        public void BackgroundLeavesPropertyColorsIntact(int depth)
        {
            if (!EditorSurfaceCapture.IsSupported)
            {
                Assert.Ignore(EditorSurfaceCapture.UnsupportedReason);
            }

            AdvancedButtonLayout target = CreateScriptableObject<AdvancedButtonLayout>();
            using SerializedObject selection = new(target);
            WGroupDefinition group = CreateGroup(depth);
            Dictionary<int, bool> choices = new();
            IMGUIContainer surface = new(() =>
            {
                DrawMarker(Color.green);
                WGroupGUI.DrawGroup(group, selection, choices, (_, _) =>
                {
                    DrawMarker(Color.magenta);
                    return true;
                });
            });
            surface.style.width = 320;
            surface.style.height = 240;
            string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            try
            {
                EditorSurfaceCapture.Capture(surface, 360, 280, path);
                Texture2D image = Track(new Texture2D(2, 2, TextureFormat.RGB24, false, true));
                Assert.IsTrue(image.LoadImage(File.ReadAllBytes(path)));
                Color32[] pixels = image.GetPixels32();
                Assert.IsTrue(
                    Array.Exists(pixels, pixel => pixel.Equals((Color32)Color.green)),
                    "The ungrouped control must render."
                );
                Assert.IsTrue(
                    Array.Exists(pixels, pixel => pixel.Equals((Color32)Color.magenta)),
                    "The group background must stay behind the property."
                );
                Assert.IsFalse(selection.hasModifiedProperties);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
#endif
}
