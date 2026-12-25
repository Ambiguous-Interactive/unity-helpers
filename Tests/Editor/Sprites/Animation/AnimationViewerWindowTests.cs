// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Sprites
{
#if UNITY_EDITOR
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.UIElements;
    using WallstopStudios.UnityHelpers.Editor.Sprites;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Slow")]
    [NUnit.Framework.Category("Integration")]
    public sealed class AnimationViewerWindowTests : CommonTestBase
    {
        [Test]
        public void CoreAnimationViewerBehaviorsRemainValid()
        {
            AnimationClip clip = new();
            Texture2D tex = new(2, 2);
            Sprite s1 = Sprite.Create(tex, new Rect(0, 0, 1, 1), Vector2.zero);
            Sprite s2 = Sprite.Create(tex, new Rect(0, 0, 1, 1), Vector2.zero);
            Sprite s3 = Sprite.Create(tex, new Rect(0, 0, 1, 1), Vector2.zero);

            EditorCurveBinding binding = EditorCurveBinding.PPtrCurve(
                string.Empty,
                typeof(SpriteRenderer),
                "m_Sprite"
            );
            ObjectReferenceKeyframe[] keys = new ObjectReferenceKeyframe[3];
            keys[0] = new ObjectReferenceKeyframe { time = 0f, value = s1 };
            keys[1] = new ObjectReferenceKeyframe { time = 0.1f, value = s2 };
            keys[2] = new ObjectReferenceKeyframe { time = 0.2f, value = s3 };
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

            AnimationViewerWindow.EditorLayerData instance = new(clip);
            Assert.NotNull(instance);
            Assert.AreEqual(3, instance.Sprites.Count);

            VisualElement root = new();
            VisualElement existingContent = new();
            VisualElement fileSelector = new();
            root.Add(existingContent);
            root.Add(fileSelector);

            AnimationViewerWindow.PlaceFileSelectorFirst(root, fileSelector);

            Assert.AreSame(fileSelector, root[0]);
        }

        [Test]
        public void PreviewTexturesAreDestroyedWhenThePreviewIsReplacedOrTheWindowCloses()
        {
            Texture2D source = Track(new Texture2D(2, 2));
            source.SetPixels(new[] { Color.red, Color.red, Color.red, Color.red });
            source.Apply();
            Sprite sprite = Track(Sprite.Create(source, new Rect(0, 0, 2, 2), Vector2.zero));
            AnimationViewerWindow window = Track(
                ScriptableObject.CreateInstance<AnimationViewerWindow>()
            );
            VisualElement host = new();
            window._previewPanelHost = host;
            AnimationViewerWindow.EditorLayerData layer = new(null);
            layer.Sprites.Add(sprite);
            layer.Sprites.Add(sprite);
            window._loadedEditorLayers.Add(layer);

            window.RecreatePreviewImage();
            Texture2D[] first = window._animationPreview._computed;
            window.RecreatePreviewImage();
            Texture2D[] second = window._animationPreview._computed;

            Assert.AreEqual(2, first.Length);
            Assert.AreEqual(2, second.Length);
            foreach (Texture2D texture in first)
            {
                Assert.IsTrue(texture == null, "Replacing the preview must free its textures.");
            }
            foreach (Texture2D texture in second)
            {
                Assert.IsTrue(texture != null);
                Track(texture);
            }
            Assert.AreEqual(1, host.childCount);

            Object.DestroyImmediate(window); // UNH-SUPPRESS: window destruction is the subject

            foreach (Texture2D texture in second)
            {
                Assert.IsTrue(
                    texture == null,
                    "Closing the window must free the preview textures."
                );
            }
            Assert.AreEqual(0, host.childCount);
            Assert.IsTrue(sprite != null);
            Assert.IsTrue(source != null);
        }
    }
#endif
}
