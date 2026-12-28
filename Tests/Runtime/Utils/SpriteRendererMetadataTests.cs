// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System.Collections;
    using System.Linq;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SpriteRendererMetadataTests : CommonTestBase
    {
        [UnityTest]
        public IEnumerator Initialization()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.material, metadata.CurrentMaterial);
            Assert.AreEqual(metadata.OriginalColor, metadata.CurrentColor);
            Assert.AreEqual(metadata.OriginalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(1, metadata.Colors.Count());
            Assert.IsTrue(metadata.Colors.Contains(metadata.OriginalColor));
            Assert.AreEqual(1, metadata.Materials.Count());
            Assert.IsTrue(metadata.Materials.Contains(metadata.OriginalMaterial));
            yield break;
        }

        [UnityTest]
        public IEnumerator PushColor()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            Color originalColor = metadata.OriginalColor;
            Color newColor = originalColor;
            Material originalMaterial = metadata.OriginalMaterial;
            do
            {
                newColor.r = PRNG.Instance.NextFloat();
            } while (newColor == originalColor);

            SpriteRendererMetadata second = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            metadata.PushColor(second, newColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(newColor, metadata.CurrentColor);
            Assert.IsTrue(metadata.Colors.Contains(newColor));
            Assert.AreEqual(originalColor, metadata.OriginalColor);
            Assert.AreEqual(originalMaterial, metadata.CurrentMaterial);

            Color updatedColor = newColor;
            do
            {
                updatedColor.g = PRNG.Instance.NextFloat();
            } while (updatedColor == newColor);

            metadata.PushColor(spriteRenderer, updatedColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(updatedColor, metadata.CurrentColor);
            Assert.AreEqual(3, metadata.Colors.Count());
            Assert.IsTrue(metadata.Colors.Contains(originalColor));
            Assert.IsTrue(metadata.Colors.Contains(newColor));
            Assert.IsTrue(metadata.Colors.Contains(updatedColor));
            Assert.AreEqual(originalColor, metadata.OriginalColor);
            Assert.AreEqual(originalMaterial, metadata.CurrentMaterial);

            Color latestColor = updatedColor;
            do
            {
                latestColor.b = PRNG.Instance.NextFloat();
            } while (latestColor == updatedColor);

            metadata.PushColor(second, latestColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(latestColor, metadata.CurrentColor);
            Assert.AreEqual(3, metadata.Colors.Count());

            Assert.IsFalse(metadata.Colors.Contains(newColor));
            do
            {
                newColor.a = PRNG.Instance.NextFloat();
            } while (newColor == latestColor);

            metadata.PushColor(second, newColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(newColor, metadata.CurrentColor);
            Assert.AreEqual(3, metadata.Colors.Count());
            Assert.IsTrue(metadata.Colors.Contains(originalColor));
            Assert.IsTrue(metadata.Colors.Contains(newColor));
            Assert.IsTrue(metadata.Colors.Contains(updatedColor));

            metadata.PushColor(second, newColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(newColor, metadata.CurrentColor);
            Assert.AreEqual(3, metadata.Colors.Count());
            Assert.IsTrue(metadata.Colors.Contains(originalColor));
            Assert.IsTrue(metadata.Colors.Contains(newColor));
            Assert.IsTrue(metadata.Colors.Contains(updatedColor));
            yield break;
        }

        [UnityTest]
        public IEnumerator PushColorIdempotent()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Color color = CreateColor();

            for (int i = 0; i < 100; ++i)
            {
                Verify();
            }

            yield break;

            void Verify()
            {
                metadata.PushColor(spriteRenderer, color);
                Assert.AreEqual(spriteRenderer.color, color);
                Assert.AreEqual(color, metadata.CurrentColor);
                Assert.AreEqual(2, metadata.Colors.Count());
            }
        }

        [UnityTest]
        public IEnumerator PushMaterialIdempotent()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Material material = CreateMaterial();

            for (int i = 0; i < 100; ++i)
            {
                Verify();
            }

            yield break;

            void Verify()
            {
                metadata.PushMaterial(spriteRenderer, material);
                Assert.AreEqual(spriteRenderer.material, metadata.CurrentMaterial);
                Assert.AreEqual(2, metadata.Materials.Count());
                Assert.IsTrue(metadata.Materials.Contains(spriteRenderer.material));
                Assert.IsTrue(metadata.Materials.Contains(metadata.OriginalMaterial));
            }
        }

        [UnityTest]
        public IEnumerator PopColorIdempotent()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Color originalColor = spriteRenderer.color;
            Color color = CreateColor();
            metadata.PushColor(spriteRenderer, color);

            for (int i = 0; i < 100; ++i)
            {
                Verify();
            }

            yield break;

            void Verify()
            {
                metadata.PopColor(spriteRenderer);
                Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
                Assert.AreEqual(originalColor, metadata.CurrentColor);
                Assert.AreEqual(1, metadata.Colors.Count());
            }
        }

        [UnityTest]
        public IEnumerator PopMaterialIdempotent()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Material material = CreateMaterial();

            metadata.PushMaterial(spriteRenderer, material);

            for (int i = 0; i < 100; ++i)
            {
                Verify();
            }

            yield break;

            void Verify()
            {
                metadata.PopMaterial(spriteRenderer);
                Assert.AreEqual(spriteRenderer.material, metadata.CurrentMaterial);
                Assert.AreEqual(1, metadata.Materials.Count());
                Assert.IsTrue(metadata.Materials.Contains(spriteRenderer.material));
            }
        }

        [UnityTest]
        public IEnumerator ReplacedAndPoppedMaterialCopiesAreDestroyed()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            Material first = metadata.PushMaterial(renderer, source);
            Material second = metadata.PushMaterial(renderer, source);
            Assert.That(first, Is.Not.SameAs(second));

            yield return null;
            Assert.That(first == null, Is.True);
            Assert.That(second == null, Is.False);

            metadata.enabled = false;
            yield return null;
            Assert.That(second == null, Is.False);

            metadata.enabled = true;
            Assert.That(metadata.CurrentMaterial, Is.SameAs(second));
            metadata.PopMaterial(renderer);
            yield return null;
            Assert.That(second == null, Is.True);
            Assert.That(source == null, Is.False);
        }

        [UnityTest]
        public IEnumerator FailedToggleStillReleasesMaterialCopiesLater(
            [Values] bool failWhileEnabling
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            Component claim = metadata.transform;
            Material source = CreateMaterial();
            Material original = metadata.OriginalMaterial;
            Material first = metadata.PushMaterial(claim, source);
            if (failWhileEnabling)
            {
                metadata.enabled = false;
            }

            Object.DestroyImmediate(metadata.GetComponent<SpriteRenderer>()); // UNH-SUPPRESS: Losing the renderer makes the toggle fail.
            LogAssert.Expect(
                LogType.Exception,
                new Regex("(MissingReference|NullReference)Exception")
            );
            metadata.enabled = failWhileEnabling;

            metadata.gameObject.AddComponent<SpriteRenderer>();
            metadata.AssignSiblingComponents();
            Material second = metadata.PushMaterial(claim, source, force: true);
            Assert.That(second, Is.Not.SameAs(first));
            metadata.PopMaterial(claim);
            yield return null;

            Assert.That(first == null, Is.True);
            Assert.That(second == null, Is.True);
            Assert.That(original == null, Is.False);
            Assert.That(metadata.CurrentMaterial, Is.SameAs(original));
        }

        [UnityTest]
        public IEnumerator DestroyingMetadataDestroysItsOriginalMaterialCopy()
        {
            GameObject owner = Track(new GameObject("Material owner", typeof(SpriteRenderer)));
            SpriteRenderer renderer = owner.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            renderer.sharedMaterial = source;
            SpriteRendererMetadata metadata = owner.AddComponent<SpriteRendererMetadata>();
            Material original = metadata.OriginalMaterial;
            Assert.That(original == null, Is.False);

            Object.Destroy(metadata); // UNH-SUPPRESS: The destruction callback is the test subject.
            yield return null;

            Assert.That(original == null, Is.True);
            Assert.That(renderer.sharedMaterial, Is.SameAs(source));
        }

        [UnityTest]
        public IEnumerator PushedBackSourceIsReleasedOnlyAfterItsCopyIsPopped()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material foregroundSource = CreateMaterial();
            Material backgroundSource = CreateMaterial();
            Material foregroundCopy = metadata.PushMaterial(renderer, foregroundSource);
            Assert.That(
                metadata.PushBackMaterial(metadata.transform, backgroundSource),
                Is.SameAs(backgroundSource)
            );

            metadata.PopMaterial(renderer);
            Material backgroundCopy = metadata.CurrentMaterial;
            Assert.That(backgroundCopy, Is.Not.SameAs(backgroundSource));
            yield return null;
            Assert.That(foregroundCopy == null, Is.True);
            Assert.That(backgroundCopy == null, Is.False);

            metadata.PopMaterial(metadata.transform);
            yield return null;
            Assert.That(backgroundCopy == null, Is.True);
            Assert.That(backgroundSource == null, Is.False);
        }

        [UnityTest]
        public IEnumerator PushingTopClaimToBackRestoresPreviousTop()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material firstSource = CreateMaterial();
            Material secondSource = CreateMaterial();
            Material replacementSource = CreateMaterial();
            Material firstCopy = metadata.PushMaterial(renderer, firstSource);
            Material secondCopy = metadata.PushMaterial(metadata.transform, secondSource);

            Material queued = metadata.PushBackMaterial(metadata.transform, replacementSource);
            Assert.That(queued, Is.SameAs(replacementSource));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(firstCopy));
            Assert.That(renderer.sharedMaterial, Is.SameAs(firstCopy));
            yield return null;
            Assert.That(secondCopy == null, Is.True);
        }

        [UnityTest]
        public IEnumerator CannotSelfPushColor()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Color color = CreateColor();
            Color originalColor = metadata.OriginalColor;
            metadata.PushColor(metadata, color);
            Assert.AreEqual(originalColor, metadata.CurrentColor);
            Assert.AreEqual(originalColor, spriteRenderer.color);
            Assert.AreEqual(1, metadata.Colors.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator CannotSelfPopColor()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Color originalColor = metadata.OriginalColor;
            metadata.PopColor(metadata);
            Assert.AreEqual(originalColor, metadata.CurrentColor);
            Assert.AreEqual(originalColor, spriteRenderer.color);
            Assert.AreEqual(1, metadata.Colors.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator CannotSelfPopMaterial()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Material originalMaterial = metadata.OriginalMaterial;
            metadata.PopMaterial(metadata);
            Assert.AreEqual(originalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(originalMaterial, spriteRenderer.material);
            Assert.AreEqual(1, metadata.Materials.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator CannotSelfPushMaterial()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Material material = CreateMaterial();
            Material originalMaterial = metadata.OriginalMaterial;
            metadata.PushMaterial(metadata, material);
            Assert.AreEqual(originalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(originalMaterial, spriteRenderer.material);
            Assert.AreNotEqual(material, spriteRenderer.material);
            Assert.AreEqual(1, metadata.Materials.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator EnableDisableColor()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Color color = CreateColor();
            metadata.PushColor(spriteRenderer, color);
            Assert.AreEqual(color, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(2, metadata.Colors.Count());

            metadata.enabled = false;
            Assert.AreEqual(metadata.OriginalColor, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(1, metadata.Colors.Count());

            metadata.enabled = true;
            Assert.AreEqual(color, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(2, metadata.Colors.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator EnableDisableMaterial()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Material material = CreateMaterial();
            metadata.PushMaterial(spriteRenderer, material);
            Assert.AreEqual(spriteRenderer.material, metadata.CurrentMaterial);
            Assert.AreEqual(2, metadata.Materials.Count());

            metadata.enabled = false;
            Assert.AreEqual(metadata.OriginalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(1, metadata.Materials.Count());

            metadata.enabled = true;
            Assert.AreEqual(spriteRenderer.material, metadata.CurrentMaterial);
            Assert.AreEqual(2, metadata.Materials.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator EnableDisableWithRemoveColor()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Color color = CreateColor();
            metadata.PushColor(spriteRenderer, color);
            Assert.AreEqual(color, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(2, metadata.Colors.Count());

            metadata.enabled = false;
            Assert.AreEqual(metadata.OriginalColor, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(1, metadata.Colors.Count());

            metadata.PopColor(spriteRenderer);

            Assert.AreEqual(metadata.OriginalColor, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(1, metadata.Colors.Count());

            metadata.enabled = true;
            Assert.AreEqual(metadata.OriginalColor, metadata.CurrentColor);
            Assert.AreEqual(spriteRenderer.color, metadata.CurrentColor);
            Assert.AreEqual(1, metadata.Colors.Count());
            yield break;
        }

        [UnityTest]
        public IEnumerator EnableDisableWithRemoveMaterial()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer spriteRenderer = metadata.GetComponent<SpriteRenderer>();
            Material material = CreateMaterial();
            metadata.PushMaterial(spriteRenderer, material);
            Assert.AreEqual(spriteRenderer.material, metadata.CurrentMaterial);
            Assert.AreEqual(2, metadata.Materials.Count());

            metadata.enabled = false;
            Assert.AreEqual(metadata.OriginalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(1, metadata.Materials.Count());

            metadata.PopMaterial(spriteRenderer);

            Assert.AreEqual(metadata.OriginalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(1, metadata.Materials.Count());

            metadata.enabled = true;
            Assert.AreEqual(metadata.OriginalMaterial, metadata.CurrentMaterial);
            Assert.AreEqual(1, metadata.Materials.Count());
            yield break;
        }

        private SpriteRendererMetadata CreateMetadata()
        {
            GameObject go = Track(
                new GameObject(
                    "TestSpriteRendererMetadata",
                    typeof(SpriteRenderer),
                    typeof(SpriteRendererMetadata)
                )
            );
            return go.GetComponent<SpriteRendererMetadata>();
        }

        private Material CreateMaterial()
        {
            return Track(new Material(Shader.Find("Sprites/Default")));
        }

        private Color CreateColor()
        {
            IRandom random = PRNG.Instance;
            Color color = new(
                random.NextFloat(),
                random.NextFloat(),
                random.NextFloat(),
                random.NextFloat()
            );
            return color;
        }
    }
}
