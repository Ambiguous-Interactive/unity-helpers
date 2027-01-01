// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class SpriteRendererMetadataTests : CommonTestBase
    {
        private static int PendingChecksFor(SpriteRendererMetadata metadata)
        {
            LinkedListNode<System.Action> marker = new(static () => { });
            PendingEffectCleanup.Watch(marker);
            try
            {
                int count = 0;
                foreach (System.Action check in marker.List)
                {
                    if (ReferenceEquals(check.Target, metadata))
                    {
                        ++count;
                    }
                }
                return count;
            }
            finally
            {
                PendingEffectCleanup.Cancel(marker);
            }
        }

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

        [Test]
        public void AddingMetadataToASpriteSkipsRelationalFieldDiscovery()
        {
            SiblingComponentExtensions.ClearCachedFieldMetadata();
            try
            {
                GameObject target = NewGameObject();
                SpriteRenderer renderer = target.AddComponent<SpriteRenderer>();
                renderer.color = Color.green;

                SpriteRendererMetadata metadata =
                    target.GetOrAddComponent<SpriteRendererMetadata>();

                Assert.That(metadata.OriginalColor, Is.EqualTo(Color.green));
                Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
                Assert.That(
                    target.GetOrAddComponent<SpriteRendererMetadata>(),
                    Is.SameAs(metadata)
                );
                Assert.That(
                    SiblingComponentExtensions.HasCachedFieldMetadata(
                        typeof(SpriteRendererMetadata)
                    ),
                    Is.False
                );
            }
            finally
            {
                SiblingComponentExtensions.ClearCachedFieldMetadata();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TogglingSpriteKeepsItsClaimsWithoutRentingScratchLists(bool claimed)
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Color expectedColor = metadata.OriginalColor;
            Material expectedMaterial = metadata.OriginalMaterial;
            if (claimed)
            {
                Material source = CreateMaterial();
                expectedColor = Color.red;
                metadata.PushColor(renderer, expectedColor);
                expectedMaterial = metadata.PushMaterial(renderer, source);
            }

            long colorRents = Buffers<(Component, Color)>.List.GetStatistics().RentCount;
            long materialRents = Buffers<(Component, Material)>.List.GetStatistics().RentCount;
            metadata.gameObject.SetActive(false);
            Assert.That(renderer.color, Is.EqualTo(metadata.OriginalColor));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            metadata.gameObject.SetActive(true);
            Assert.That(renderer.color, Is.EqualTo(expectedColor));
            Assert.That(renderer.sharedMaterial, Is.SameAs(expectedMaterial));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(expectedMaterial));
            Assert.That(
                Buffers<(Component, Color)>.List.GetStatistics().RentCount,
                Is.EqualTo(colorRents)
            );
            Assert.That(
                Buffers<(Component, Material)>.List.GetStatistics().RentCount,
                Is.EqualTo(materialRents)
            );
        }

        [UnityTest]
        public IEnumerator RestoringSpriteSkipsDestroyedOwners(
            [Values] bool destroyBeforeHiding,
            [Values] bool keepAnotherOwner
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            Material expectedMaterial = metadata.OriginalMaterial;
            Color expectedColor = metadata.OriginalColor;
            if (keepAnotherOwner)
            {
                expectedMaterial = metadata.PushMaterial(renderer, source);
                expectedColor = Color.green;
                metadata.PushColor(renderer, expectedColor);
            }

            GameObject other = NewGameObject();
            Material expired = metadata.PushMaterial(other.transform, source);
            metadata.PushColor(other.transform, Color.red);
            Assert.That(renderer.sharedMaterial, Is.SameAs(expired));
            Assert.That(renderer.color, Is.EqualTo(Color.red));

            if (!destroyBeforeHiding)
            {
                metadata.enabled = false;
            }
            Object.Destroy(other); // UNH-SUPPRESS: The last owner must disappear before restoration.
            yield return null;
            Assert.That(other == null, Is.True);
            if (destroyBeforeHiding)
            {
                metadata.enabled = false;
            }
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            Assert.That(renderer.color, Is.EqualTo(metadata.OriginalColor));

            metadata.enabled = true;
            Assert.That(renderer.sharedMaterial, Is.SameAs(expectedMaterial));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(expectedMaterial));
            Assert.That(renderer.color, Is.EqualTo(expectedColor));
            Assert.That(metadata.CurrentColor, Is.EqualTo(expectedColor));
            yield return null;
            Assert.That(expired == null, Is.True);
            Assert.That(source != null, Is.True);
            Assert.That(expectedMaterial != null, Is.True);
        }

        [UnityTest]
        public IEnumerator ReleasingOneHiddenClaimPreservesOtherClaimsOnReuse()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            Material background = metadata.PushMaterial(renderer, source);
            metadata.PushColor(renderer, Color.blue);

            for (int i = 0; i < 3; ++i)
            {
                Material foreground = metadata.PushMaterial(metadata.transform, source);
                metadata.PushColor(metadata.transform, Color.red);
                Assert.That(renderer.sharedMaterial, Is.SameAs(foreground));
                Assert.That(renderer.color, Is.EqualTo(Color.red));
                metadata.gameObject.SetActive(false);
                Assert.That(metadata.TryGetMaterial(renderer, out _), Is.False);
                metadata.PopMaterial(metadata.transform);
                metadata.PopColor(metadata.transform);
                metadata.gameObject.SetActive(true);
                Assert.That(renderer.sharedMaterial, Is.SameAs(background));
                Assert.That(renderer.color, Is.EqualTo(Color.blue));
                Assert.That(metadata.TryGetMaterial(metadata.transform, out _), Is.False);
                Assert.That(metadata.TryGetColor(metadata.transform, out _), Is.False);
                yield return null;
                Assert.That(foreground == null, Is.True);
                Assert.That(background != null, Is.True);
            }
        }

        [UnityTest]
        public IEnumerator EarlierEnableCanAcquireAClaimOnAPooledSprite(
            [Values] bool priorOwner,
            [Values] bool pushBack,
            [Values] bool materialFirst,
            [Values] bool force
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early =
                metadata.gameObject.AddComponent<SpriteMetadataEarlyOwner>();
            Material source = CreateMaterial();
            Material prior = metadata.OriginalMaterial;
            if (priorOwner)
            {
                prior = metadata.PushMaterial(renderer, source);
                metadata.PushColor(renderer, Color.green);
            }

            metadata.gameObject.SetActive(false);
            bool ranBeforeRestore = false;
            Material acquired = null;
            early.onNextEnable = () =>
            {
                ranBeforeRestore =
                    metadata.enabled
                    && metadata.gameObject.activeInHierarchy
                    && !metadata.TryGetMaterial(renderer, out _)
                    && !metadata.TryGetColor(renderer, out _);
                if (materialFirst)
                {
                    AcquireMaterial();
                    AcquireColor();
                }
                else
                {
                    AcquireColor();
                    AcquireMaterial();
                }
            };
            metadata.gameObject.SetActive(true);
            Assert.That(ranBeforeRestore, Is.True);
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(metadata.TryGetMaterial(early, out Material claim), Is.True);
            Assert.That(claim, Is.SameAs(acquired));
            Assert.That(metadata.TryGetColor(early, out Color color), Is.True);
            Assert.That(color, Is.EqualTo(Color.red));
            if (priorOwner && pushBack)
            {
                Assert.That(acquired, Is.SameAs(source));
                Assert.That(renderer.sharedMaterial, Is.SameAs(prior));
                Assert.That(renderer.color, Is.EqualTo(Color.green));
                metadata.PopMaterial(renderer);
                metadata.PopColor(renderer);
                acquired = metadata.CurrentMaterial;
            }

            Assert.That(acquired, Is.Not.SameAs(source));
            Assert.That(renderer.sharedMaterial, Is.SameAs(acquired));
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            yield return null;
            Assert.That(acquired != null, Is.True);
            Assert.That(metadata.CurrentMaterial, Is.SameAs(acquired));

            metadata.PopMaterial(early);
            metadata.PopColor(early);
            bool priorRemains = priorOwner && !pushBack;
            Assert.That(
                renderer.sharedMaterial,
                Is.SameAs(priorRemains ? prior : metadata.OriginalMaterial)
            );
            Assert.That(
                renderer.color,
                Is.EqualTo(priorRemains ? Color.green : metadata.OriginalColor)
            );
            yield return null;
            Assert.That(acquired == null && source != null, Is.True);

            void AcquireMaterial()
            {
                acquired = pushBack
                    ? metadata.PushBackMaterial(early, source, force)
                    : metadata.PushMaterial(early, source, force);
            }

            void AcquireColor()
            {
                if (pushBack)
                {
                    metadata.PushBackColor(early, Color.red, force);
                }
                else
                {
                    metadata.PushColor(early, Color.red, force);
                }
            }
        }

        [UnityTest]
        public IEnumerator EarlierEnableCanPopASuspendedClaim([Values] bool materialFirst)
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early =
                metadata.gameObject.AddComponent<SpriteMetadataEarlyOwner>();
            Material source = CreateMaterial();
            Material previous = metadata.PushMaterial(renderer, source);
            metadata.PushColor(renderer, Color.green);
            Material released = metadata.PushMaterial(early, source);
            metadata.PushColor(early, Color.red);
            metadata.gameObject.SetActive(false);

            bool ranBeforeRestore = false;
            Material exposed = null;
            Color visible = default;
            early.onNextEnable = () =>
            {
                ranBeforeRestore =
                    !metadata.TryGetMaterial(renderer, out _)
                    && !metadata.TryGetColor(renderer, out _);
                if (materialFirst)
                {
                    metadata.PopMaterial(early);
                    exposed = renderer.sharedMaterial;
                    metadata.PopColor(early);
                    visible = renderer.color;
                }
                else
                {
                    metadata.PopColor(early);
                    visible = renderer.color;
                    metadata.PopMaterial(early);
                    exposed = renderer.sharedMaterial;
                }
            };
            metadata.gameObject.SetActive(true);
            Assert.That(ranBeforeRestore, Is.True);
            Assert.That(exposed, Is.SameAs(previous));
            Assert.That(visible, Is.EqualTo(Color.green));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(previous));
            Assert.That(metadata.CurrentColor, Is.EqualTo(Color.green));
            yield return null;
            Assert.That(released == null && previous != null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator ForcedClaimsDuringDisableAreTemporary(
            [Values] bool ownerFirst,
            [Values] bool pushBack,
            [Values] bool materialFirst
        )
        {
            GameObject go = NewGameObject();
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early = ownerFirst
                ? go.AddComponent<SpriteMetadataEarlyOwner>()
                : null;
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            if (!ownerFirst)
            {
                early = go.AddComponent<SpriteMetadataEarlyOwner>();
            }
            Material source = CreateMaterial();
            Material prior = metadata.PushMaterial(renderer, source);
            metadata.PushColor(renderer, Color.green);

            // Component insertion order can vary which callback runs first.
            bool wasHidden = false;
            bool sawMaterial = false;
            bool sawColor = false;
            Material materialAtDisable = null;
            Color colorAtDisable = default;
            Material temporary = null;
            early.onNextDisable = OverrideWhileHidden;
            go.SetActive(false);
            Assert.That(wasHidden, Is.True);
            Assert.That(sawMaterial, Is.EqualTo(sawColor));
            Assert.That(
                materialAtDisable,
                Is.SameAs(sawMaterial ? prior : metadata.OriginalMaterial)
            );
            Assert.That(
                colorAtDisable,
                Is.EqualTo(sawColor ? Color.green : metadata.OriginalColor)
            );
            Assert.That(metadata.TryGetMaterial(renderer, out _), Is.False);
            Assert.That(metadata.TryGetColor(renderer, out _), Is.False);
            Assert.That(temporary != null && temporary != source, Is.True);
            Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));
            Assert.That(renderer.color, Is.EqualTo(Color.red));

            metadata.gameObject.SetActive(true);
            Assert.That(renderer.sharedMaterial, Is.SameAs(prior));
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(metadata.TryGetMaterial(early, out _), Is.False);
            Assert.That(metadata.TryGetColor(early, out _), Is.False);
            yield return null;
            Assert.That(temporary == null && prior != null && source != null, Is.True);

            void OverrideWhileHidden()
            {
                wasHidden = !go.activeInHierarchy;
                sawMaterial = metadata.TryGetMaterial(renderer, out _);
                sawColor = metadata.TryGetColor(renderer, out _);
                materialAtDisable = renderer.sharedMaterial;
                colorAtDisable = renderer.color;
                if (materialFirst)
                {
                    OverrideMaterial();
                    OverrideColor();
                }
                else
                {
                    OverrideColor();
                    OverrideMaterial();
                }
            }

            void OverrideMaterial()
            {
                temporary = pushBack
                    ? metadata.PushBackMaterial(early, source, force: true)
                    : metadata.PushMaterial(early, source, force: true);
            }

            void OverrideColor()
            {
                if (pushBack)
                {
                    metadata.PushBackColor(early, Color.red, force: true);
                }
                else
                {
                    metadata.PushColor(early, Color.red, force: true);
                }
            }
        }

        [UnityTest]
        public IEnumerator EarlierEnableCanKeepTheTemporaryMaterial(
            [Values] bool pushBack,
            [Values] bool share
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early =
                metadata.gameObject.AddComponent<SpriteMetadataEarlyOwner>();
            Material source = CreateMaterial();
            Material prior = metadata.PushMaterial(renderer, source);
            metadata.gameObject.SetActive(false);
            Material temporary = metadata.PushMaterial(metadata.transform, source, force: true);

            bool ranBeforeRestore = false;
            Material acquired = null;
            early.onNextEnable = () =>
            {
                ranBeforeRestore =
                    metadata.CurrentMaterial == temporary
                    && !metadata.TryGetMaterial(renderer, out _);
                acquired = pushBack
                    ? metadata.PushBackMaterial(early, metadata.CurrentMaterial)
                    : metadata.PushMaterial(early, metadata.CurrentMaterial);
            };
            metadata.gameObject.SetActive(true);
            Assert.That(ranBeforeRestore, Is.True);
            Assert.That(acquired, Is.SameAs(temporary));
            Assert.That(renderer.sharedMaterial, Is.SameAs(pushBack ? prior : temporary));
            if (share)
            {
                Material shared = metadata.PushBackMaterial(metadata.transform, acquired);
                Assert.That(shared, Is.SameAs(temporary));
            }

            yield return null;
            Assert.That(temporary != null, Is.True);
            Assert.That(metadata.TryGetMaterial(early, out Material retained), Is.True);
            Assert.That(retained, Is.SameAs(temporary));
            metadata.PopMaterial(renderer);
            Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));
            metadata.PopMaterial(early);
            yield return null;
            Assert.That(temporary != null, Is.EqualTo(share));
            if (share)
            {
                Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));
                metadata.PopMaterial(metadata.transform);
                yield return null;
            }
            Assert.That(temporary == null && prior == null && source != null, Is.True);
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
        }

        [UnityTest]
        public IEnumerator FirstPushFromAnEarlierAwakeIsWatchedOnlyUntilInitialization()
        {
            GameObject go = NewGameObject();
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            Material source = CreateMaterial();
            Material acquired = null;
            int pending = 0;
            bool beforeAwake = false;
            early.onNextAwake = () =>
            {
                beforeAwake = go.activeInHierarchy && !metadata.Materials.Any();
                acquired = metadata.PushMaterial(early, source);
                pending = PendingChecksFor(metadata);
            };
            go.SetActive(true);
            Assert.That(beforeAwake, Is.True);
            Assert.That(pending, Is.EqualTo(1));
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.sharedMaterial, Is.SameAs(acquired));
            yield return null;
            Assert.That(acquired != null, Is.True);
            metadata.PopMaterial(early);
            yield return null;
            Assert.That(acquired == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator RepairAfterAwakeDoesNotWatchAnInactiveSprite()
        {
            GameObject go = NewGameObject();
            MissingRendererSink sink = new() { target = go, repair = static _ => { } };
            SpriteRendererMetadata metadata;
            using (WallstopStudiosLogger.PushSink(sink))
            {
                metadata = go.AddComponent<SpriteRendererMetadata>();
            }
            Assert.That(metadata.Materials, Is.Empty);
            Assert.That(metadata.CurrentMaterial, Is.Null);
            Assert.That(metadata.OriginalMaterial, Is.Null);
            Assert.That(metadata.CurrentColor, Is.EqualTo(default(Color)));
            Assert.That(metadata.OriginalColor, Is.EqualTo(default(Color)));
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            metadata.AssignSiblingComponents();
            Material source = CreateMaterial();
            Material temporary = metadata.PushMaterial(renderer, source, force: true);
            Assert.That(temporary != null, Is.True);
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            go.SetActive(true);
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            yield return null;
            Assert.That(temporary == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator RepairingAMissingRendererCanPushDuringInitialization(
            [Values] bool active,
            [Values] bool retryWhileMissing
        )
        {
            GameObject go = NewGameObject();
            go.SetActive(active);
            Material source = CreateMaterial();
            SpriteRenderer renderer = null;
            Material nested = null;
            int reports = 0;
            MissingRendererSink sink = new()
            {
                target = go,
                repair = component =>
                {
                    ++reports;
                    if (retryWhileMissing)
                    {
                        component.PushColor(go.transform, Color.blue, force: true);
                    }

                    renderer = go.AddComponent<SpriteRenderer>();
                    renderer.color = Color.green;
                    renderer.sharedMaterial = source;
                    component.AssignSiblingComponents();
                    component.PushColor(renderer, Color.red, force: true);
                    nested = component.PushMaterial(renderer, source, force: true);
                },
            };
            bool logging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            SpriteRendererMetadata metadata;
            try
            {
                WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
                using LogSinkScope _ = WallstopStudiosLogger.PushSink(sink);
                metadata = go.AddComponent<SpriteRendererMetadata>();
                if (!active)
                {
                    metadata.PushBackColor(go.transform, Color.black, force: true);
                }
            }
            finally
            {
                WallstopStudiosLogger.SetGlobalLoggingEnabled(logging);
            }

            LogAssert.NoUnexpectedReceived();
            if (!IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.That(reports, Is.Zero);
                Assert.That(metadata.Colors, Is.Empty);
                yield break;
            }
            Assert.That(reports, Is.EqualTo(1));
            Assert.That(PendingChecksFor(metadata), Is.EqualTo(active ? 0 : 1));
            Assert.That(renderer != null && nested != null, Is.True);
            Assert.That(metadata.Colors.Count(), Is.EqualTo(active ? 2 : 3));
            Assert.That(metadata.Materials.Count(), Is.EqualTo(2));
            Assert.That(metadata.OriginalColor, Is.EqualTo(Color.green));
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            Assert.That(renderer.sharedMaterial, Is.SameAs(nested));
            if (active)
            {
                metadata.PopColor(renderer);
                metadata.PopMaterial(renderer);
            }
            else
            {
                go.SetActive(true);
            }

            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(metadata.Colors.Count(), Is.EqualTo(1));
            Assert.That(metadata.Materials.Count(), Is.EqualTo(1));
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            yield return null;
            Assert.That(nested == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator FirstForcedClaimsKeepTheOriginalSlot(
            [Values] bool assignFirst,
            [Values] bool pushBack,
            [Values] bool awakeWhileDisabled
        )
        {
            GameObject go = NewGameObject();
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.green;
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            if (assignFirst)
            {
                metadata.AssignSiblingComponents();
            }
            if (awakeWhileDisabled)
            {
                metadata.enabled = false;
                go.SetActive(true);
            }

            Material source = CreateMaterial();
            Material temporary;
            if (pushBack)
            {
                metadata.PushBackColor(renderer, Color.red, force: true);
                temporary = metadata.PushBackMaterial(renderer, source, force: true);
            }
            else
            {
                metadata.PushColor(renderer, Color.red, force: true);
                temporary = metadata.PushMaterial(renderer, source, force: true);
            }
            Assert.That(temporary != null && temporary != source, Is.True);
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));

            go.SetActive(true);
            metadata.enabled = true;
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            metadata.PopColor(renderer);
            metadata.PopMaterial(renderer);
            Assert.That(metadata.TryGetColor(renderer, out _), Is.False);
            Assert.That(metadata.TryGetMaterial(renderer, out _), Is.False);
            Assert.That(metadata.CurrentColor, Is.EqualTo(Color.green));
            Assert.That(metadata.CurrentMaterial, Is.Not.SameAs(temporary));
            yield return null;
            Assert.That(temporary == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator UnownedLookupsDoNotReturnClaimsFromDestroyedOwners()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            Material source = CreateMaterial();
            GameObject go = NewGameObject();
            Component lost = go.transform;
            Material copy = metadata.PushMaterial(lost, source);
            metadata.PushColor(lost, Color.red);
            Object.Destroy(go); // UNH-SUPPRESS: Keep the wrapper after its owner is gone.
            yield return null;

            Assert.That(lost == null, Is.True);
            Assert.That(metadata.TryGetColor(null, out _), Is.False);
            Assert.That(metadata.TryGetMaterial(null, out _), Is.False);
            Assert.That(metadata.TryGetColor(lost, out Color color), Is.True);
            Assert.That(color, Is.EqualTo(Color.red));
            Assert.That(metadata.TryGetMaterial(lost, out Material old), Is.True);
            Assert.That(old, Is.SameAs(copy));

            metadata.PushColor(null, Color.green);
            Material current = metadata.PushMaterial(null, source);
            Assert.That(metadata.TryGetColor(lost, out _), Is.False);
            Assert.That(metadata.TryGetMaterial(lost, out _), Is.False);
            Assert.That(metadata.TryGetColor(null, out color), Is.True);
            Assert.That(color, Is.EqualTo(Color.green));
            Assert.That(metadata.TryGetMaterial(null, out Material found), Is.True);
            Assert.That(found, Is.SameAs(current));
            yield return null;
            Assert.That(copy == null && current != null && source != null, Is.True);
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator ScriptReloadReleasesCopiesAndRecapturesTheOriginalSlots(
            [Values] bool disableFirst
        )
        {
            GameObject go = NewGameObject();
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.green;
            Material source = CreateMaterial();
            renderer.sharedMaterial = source;
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            Material original = metadata.OriginalMaterial;
            metadata.PushColor(go.transform, Color.red);
            metadata.PushColor(renderer, Color.blue);
            Material first = metadata.PushMaterial(go.transform, source);
            Material second = metadata.PushMaterial(renderer, source);
            if (disableFirst)
            {
                metadata.enabled = false;
            }

            metadata.ReleaseForEditorReload();
            Assert.That(metadata.OriginalColor, Is.EqualTo(Color.green));
            Assert.That(metadata.CurrentColor, Is.EqualTo(Color.green));
            Assert.That(metadata.OriginalMaterial, Is.SameAs(source));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(source));
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(renderer.sharedMaterial, Is.SameAs(source));
            metadata.enabled = false;
            metadata.enabled = true;
            Assert.That(metadata.OriginalColor, Is.EqualTo(Color.green));
            Assert.That(metadata.OriginalMaterial != null, Is.True);
            metadata.PushColor(renderer, Color.yellow);
            metadata.PushMaterial(renderer, source);
            metadata.PopColor(renderer);
            metadata.PopMaterial(renderer);
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            yield return null;
            Assert.That(original == null && first == null && second == null, Is.True);
            Assert.That(metadata.OriginalMaterial != null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator EarlyEnableCanReadAndPushTheCurrentMaterialAfterScriptReload()
        {
            GameObject go = NewGameObject();
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            renderer.sharedMaterial = source;
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            go.SetActive(false);
            metadata.ReleaseForEditorReload();

            Material observed = null;
            Material acquired = null;
            early.onNextEnable = () =>
            {
                observed = metadata.CurrentMaterial;
                acquired = metadata.PushMaterial(early, observed);
            };
            go.SetActive(true);
            Assert.That(observed, Is.SameAs(source));
            Assert.That(acquired != null && acquired != source, Is.True);
            Assert.That(renderer.sharedMaterial, Is.SameAs(acquired));
            metadata.PopMaterial(early);
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            yield return null;
            Assert.That(acquired == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator EditorResetReleasesPendingCopiesAndAllowsRecapture()
        {
            GameObject go = NewGameObject();
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.green;
            Material source = CreateMaterial();
            renderer.sharedMaterial = source;
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            metadata.PushColor(renderer, Color.red, force: true);
            Material original = metadata.OriginalMaterial;
            Material temporary = metadata.PushMaterial(renderer, source, force: true);
            Assert.That(
                SpriteRendererMetadata.TryGetPendingOwner(go, out SpriteRendererMetadata pending),
                Is.True
            );
            Assert.That(pending, Is.SameAs(metadata));

            SpriteRendererMetadata.ReleasePendingHosts();
            SpriteRendererMetadata.ReleasePendingHosts();
            Assert.That(SpriteRendererMetadata.TryGetPendingOwner(go, out _), Is.False);
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(renderer.sharedMaterial, Is.SameAs(source));

            renderer.color = Color.blue;
            metadata.PushColor(renderer, Color.red, force: true);
            Assert.That(SpriteRendererMetadata.TryGetPendingOwner(go, out _), Is.True);
            go.SetActive(true);
            Assert.That(SpriteRendererMetadata.TryGetPendingOwner(go, out _), Is.False);
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.color, Is.EqualTo(Color.blue));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            yield return null;
            Assert.That(original == null && temporary == null && source != null, Is.True);
            Assert.That(metadata.OriginalMaterial != null, Is.True);
        }
#endif

        [UnityTest]
        public IEnumerator DiscardingAnInactiveSpriteBeforeAwakeReleasesOwnedCopies()
        {
            GameObject go = NewGameObject();
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            renderer.sharedMaterial = source;
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            metadata.AssignSiblingComponents();
            Material temporary = Track(metadata.PushMaterial(renderer, source, force: true));
            Material original = Track(metadata.OriginalMaterial);
            Assert.That(temporary != null && original != null, Is.True);
            Assert.That(temporary, Is.Not.SameAs(source));
            Assert.That(original, Is.Not.SameAs(source));

            Object.Destroy(go); // UNH-SUPPRESS: Unity can omit OnDestroy before the first activation.
            yield return null;
            yield return null;
            yield return null;
            Assert.That(metadata == null, Is.True);
            Assert.That(SpriteRendererMetadata.TryGetPendingOwner(go, out _), Is.False);
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(original == null && temporary == null, Is.True);
            Assert.That(source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator ReplacingInactiveMetadataBeforeCleanupUsesTheOriginalRenderer(
            [Values] bool pushBeforeActivation,
            [Values] bool replaceRenderer
        )
        {
            GameObject go = NewGameObject();
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.green;
            Material source = CreateMaterial();
            Material other = CreateMaterial();
            renderer.sharedMaterial = source;
            Material temporary = null;
            for (int i = 0; i < 2; ++i)
            {
                SpriteRendererMetadata discarded = go.AddComponent<SpriteRendererMetadata>();
                discarded.AssignSiblingComponents();
                discarded.PushColor(renderer, Color.red, force: true);
                temporary = Track(discarded.PushMaterial(renderer, source, force: true));
                if (replaceRenderer)
                {
                    Object.DestroyImmediate(renderer); // UNH-SUPPRESS: Rebind before activation.
                    renderer = go.AddComponent<SpriteRenderer>();
                    renderer.color = Color.blue;
                    renderer.sharedMaterial = other;
                    discarded.AssignSiblingComponents();
                    discarded.PushColor(renderer, Color.red, force: true);
                    temporary = Track(discarded.PushMaterial(renderer, source, force: true));
                }
                Assert.That(temporary != null, Is.True);
                Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));
                Assert.That(discarded.OriginalColor, Is.EqualTo(Color.green));
                Assert.That(
                    SpriteRendererMetadata.TryGetPendingOwner(go, out SpriteRendererMetadata owner),
                    Is.True
                );
                Assert.That(owner, Is.SameAs(discarded));
                Object.DestroyImmediate(discarded); // UNH-SUPPRESS: Replace before the next cleanup poll.
                Assert.That(discarded == null, Is.True);
            }

            SpriteRendererMetadata replacement = go.AddComponent<SpriteRendererMetadata>();
            if (pushBeforeActivation)
            {
                replacement.PushBackColor(renderer, Color.blue, force: true);
            }
            go.SetActive(true);
            Assert.That(SpriteRendererMetadata.TryGetPendingOwner(go, out _), Is.False);
            Assert.That(replacement.OriginalColor, Is.EqualTo(Color.green));
            Assert.That(replacement.OriginalMaterial, Is.Not.SameAs(temporary));
            Material acquired = replacement.PushMaterial(renderer, other);
            yield return null;
            yield return null;
            Assert.That(temporary == null && source != null && other != null, Is.True);
            Assert.That(acquired != null && renderer.sharedMaterial == acquired, Is.True);
            replacement.PopMaterial(renderer);
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(replacement.OriginalMaterial != null, Is.True);
            Assert.That(renderer.sharedMaterial, Is.SameAs(replacement.OriginalMaterial));

            Object.Destroy(replacement); // UNH-SUPPRESS: Verify the shared source is restored.
            yield return null;
            Assert.That(renderer.sharedMaterial, Is.SameAs(source));
        }

        [UnityTest]
        public IEnumerator ForcedClaimsAreTemporaryAndCanReplaceASuspendedOwner(
            [Values] bool keepPrevious,
            [Values] bool replaceSuspended
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            Material expectedMaterial = metadata.OriginalMaterial;
            Color expectedColor = metadata.OriginalColor;
            if (keepPrevious)
            {
                expectedMaterial = metadata.PushMaterial(renderer, source);
                expectedColor = Color.green;
                metadata.PushColor(renderer, expectedColor);
            }

            Component owner = metadata.transform;
            Material replaced = null;
            if (replaceSuspended)
            {
                replaced = metadata.PushMaterial(owner, source);
                metadata.PushColor(owner, Color.black);
            }

            metadata.enabled = false;
            Material temporary = metadata.PushMaterial(owner, source, force: true);
            metadata.PushColor(owner, Color.red, force: true);
            Component other = NewGameObject().transform;
            Material queued = metadata.PushBackMaterial(other, source, force: true);
            metadata.PushBackColor(other, Color.blue, force: true);
            Assert.That(queued, Is.SameAs(source));
            Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            Assert.That(metadata.TryGetMaterial(renderer, out _), Is.False);
            Assert.That(metadata.TryGetColor(renderer, out _), Is.False);
            Assert.That(
                metadata.Materials,
                Is.EqualTo(new[] { temporary, source, metadata.OriginalMaterial })
            );
            Assert.That(
                metadata.Colors,
                Is.EqualTo(new[] { Color.red, Color.blue, metadata.OriginalColor })
            );

            metadata.PopMaterial(owner);
            metadata.PopColor(owner);
            Material exposed = metadata.CurrentMaterial;
            Assert.That(exposed, Is.Not.SameAs(source));
            Assert.That(renderer.sharedMaterial, Is.SameAs(exposed));
            Assert.That(renderer.color, Is.EqualTo(Color.blue));
            metadata.enabled = true;
            Assert.That(metadata.CurrentMaterial, Is.SameAs(expectedMaterial));
            Assert.That(metadata.CurrentColor, Is.EqualTo(expectedColor));
            Assert.That(renderer.sharedMaterial, Is.SameAs(expectedMaterial));
            Assert.That(renderer.color, Is.EqualTo(expectedColor));
            yield return null;
            Assert.That(temporary == null && exposed == null && replaced == null, Is.True);
            Assert.That(source != null && expectedMaterial != null, Is.True);
        }

        [UnityTest]
        public IEnumerator UnownedClaimsExpireWhenTheSpriteIsRestored()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            Material temporary = metadata.PushMaterial(null, source);
            metadata.PushColor(null, Color.red);
            Assert.That(renderer.sharedMaterial, Is.SameAs(temporary));
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            metadata.enabled = false;
            metadata.enabled = true;
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            Assert.That(renderer.color, Is.EqualTo(metadata.OriginalColor));
            yield return null;
            Assert.That(temporary == null, Is.True);
            Assert.That(source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator RestoringAPendingMaterialWaitsUntilItIsVisibleToMakeACopy()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            SpriteRenderer renderer = metadata.GetComponent<SpriteRenderer>();
            Material source = CreateMaterial();
            Material foreground = metadata.PushMaterial(renderer, source);
            Material queued = metadata.PushBackMaterial(metadata.transform, source);
            Assert.That(queued, Is.SameAs(source));

            metadata.enabled = false;
            metadata.enabled = true;
            Assert.That(renderer.sharedMaterial, Is.SameAs(foreground));
            Assert.That(metadata.TryGetMaterial(metadata.transform, out Material pending), Is.True);
            Assert.That(pending, Is.SameAs(source));

            metadata.PopMaterial(renderer);
            Material exposed = metadata.CurrentMaterial;
            Assert.That(exposed, Is.Not.SameAs(source));
            Assert.That(renderer.sharedMaterial, Is.SameAs(exposed));
            metadata.PopMaterial(metadata.transform);
            yield return null;
            Assert.That(foreground == null && exposed == null, Is.True);
            Assert.That(source != null, Is.True);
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
            metadata.enabled = failWhileEnabling;
            LogAssert.NoUnexpectedReceived();
            Assert.That(metadata.TryGetMaterial(claim, out _), Is.EqualTo(failWhileEnabling));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(failWhileEnabling ? first : original));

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
        public IEnumerator RestoringWithoutARendererKeepsLiveClaimsAndReleasesExpiredCopies()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            Material source = CreateMaterial();
            Material original = metadata.OriginalMaterial;
            Component owner = metadata.transform;
            Material retained = metadata.PushMaterial(owner, source);
            metadata.PushColor(owner, Color.blue);
            GameObject other = NewGameObject();
            Material expired = metadata.PushMaterial(other.transform, source);
            metadata.PushColor(other.transform, Color.red);

            metadata.enabled = false;
            Object.Destroy(metadata.GetComponent<SpriteRenderer>()); // UNH-SUPPRESS: The renderer must disappear while disabled.
            Object.Destroy(other); // UNH-SUPPRESS: Only the blue claim should survive.
            yield return null;
            Assert.That(metadata.TryGetComponent(out SpriteRenderer _), Is.False);
            Assert.That(other == null, Is.True);

            metadata.enabled = true;
            LogAssert.NoUnexpectedReceived();
            Assert.That(metadata.CurrentColor, Is.EqualTo(Color.blue));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(retained));
            Assert.That(metadata.TryGetMaterial(owner, out Material active), Is.True);
            Assert.That(active, Is.SameAs(retained));
            yield return null;
            Assert.That(expired == null, Is.True);
            Assert.That(retained != null, Is.True);

            metadata.PopColor(owner);
            metadata.PopMaterial(owner);
            Assert.That(metadata.CurrentColor, Is.EqualTo(metadata.OriginalColor));
            Assert.That(metadata.CurrentMaterial, Is.SameAs(original));
            yield return null;
            Assert.That(retained == null, Is.True);
            Assert.That(source != null && original != null, Is.True);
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

        [UnityTest]
        public IEnumerator DisablingBeforeFirstEnableSuspendsEarlyClaims(
            [Values] bool fromAwake,
            [Values] bool forceAfterDisable,
            [Values] bool ownerExpires
        )
        {
            return DisableDuringActivation(
                fromAwake,
                reused: false,
                forceAfterDisable,
                ownerExpires
            );
        }

        [UnityTest]
        public IEnumerator DisablingBeforePooledEnableSuspendsEarlyClaims(
            [Values] bool forceAfterDisable,
            [Values] bool ownerExpires
        )
        {
            return DisableDuringActivation(
                fromAwake: false,
                reused: true,
                forceAfterDisable,
                ownerExpires
            );
        }

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator DisablingBeforeEnableAfterScriptReloadSuspendsEarlyClaims(
            [Values] bool forceAfterDisable,
            [Values] bool ownerExpires
        )
        {
            return DisableDuringActivation(
                fromAwake: false,
                reused: true,
                forceAfterDisable,
                ownerExpires,
                afterReload: true
            );
        }
#endif

        [UnityTest]
        public IEnumerator ResumingBeforeMaintenanceDiscardsExpiredClaims(
            [Values] bool queued,
            [Values] bool underlying
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            GameObject go = metadata.gameObject;
            SpriteRenderer renderer = go.GetComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            GameObject owner = NewGameObject();
            Material source = CreateMaterial();
            if (underlying)
            {
                metadata.PushColor(renderer, Color.green);
                metadata.PushMaterial(renderer, source);
            }
            Color expectedColor = metadata.CurrentColor;
            Material expectedMaterial = metadata.CurrentMaterial;
            Material acquired = null;
            go.SetActive(false);
            early.onNextEnable = () =>
            {
                if (queued)
                {
                    metadata.PushBackColor(owner.transform, Color.red);
                    acquired = metadata.PushBackMaterial(owner.transform, source);
                }
                else
                {
                    metadata.PushColor(owner.transform, Color.red);
                    acquired = metadata.PushMaterial(owner.transform, source);
                }
                metadata.enabled = false;
            };
            go.SetActive(true);
            Assert.That(acquired != null, Is.True);
            Assert.That(PendingChecksFor(metadata), Is.EqualTo(1));
            Object.DestroyImmediate(owner); // UNH-SUPPRESS: Expire the owner before the next update.
            metadata.enabled = true;
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.color, Is.EqualTo(expectedColor));
            Assert.That(renderer.sharedMaterial, Is.SameAs(expectedMaterial));
            Assert.That(metadata.Colors.Count(), Is.EqualTo(underlying ? 2 : 1));
            Assert.That(metadata.Materials.Count(), Is.EqualTo(underlying ? 2 : 1));
            yield return null;
            Assert.That(acquired == null, Is.EqualTo(!queued || !underlying));
            Assert.That(expectedMaterial != null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator ResumingBeforeMaintenanceReappliesClaimsToAReplacement(
            [Values] bool underlying,
            [Values] bool moveToBack,
            [Values] bool replaceBeforeEnable
        )
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            GameObject go = metadata.gameObject;
            SpriteRenderer renderer = go.GetComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            Material source = CreateMaterial();
            Material retained = null;
            Material acquired = null;
            if (underlying)
            {
                metadata.PushColor(go.transform, Color.green);
                retained = metadata.PushMaterial(go.transform, source);
            }
            go.SetActive(false);
            early.onNextEnable = () =>
            {
                metadata.PushColor(early, Color.red);
                acquired = metadata.PushMaterial(early, source);
                if (moveToBack)
                {
                    metadata.PushBackColor(early, Color.red);
                    metadata.PushBackMaterial(early, acquired);
                }
                metadata.enabled = false;
            };
            go.SetActive(true);
            Assert.That(acquired != null, Is.True);
            Assert.That(PendingChecksFor(metadata), Is.EqualTo(1));
            Object.DestroyImmediate(renderer); // UNH-SUPPRESS: Replace the renderer before cleanup.
            if (!replaceBeforeEnable)
            {
                metadata.enabled = true;
                Assert.That(PendingChecksFor(metadata), Is.Zero);
                Assert.That(metadata.TryGetMaterial(early, out Material claim), Is.True);
                Assert.That(claim, Is.SameAs(acquired));
                metadata.enabled = false;
            }
            renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.blue;
            renderer.sharedMaterial = source;
            metadata.AssignSiblingComponents();
            metadata.enabled = true;

            bool behind = underlying && moveToBack;
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.color, Is.EqualTo(behind ? Color.green : Color.red));
            Assert.That(renderer.sharedMaterial, Is.SameAs(behind ? retained : acquired));
            Assert.That(renderer.color, Is.EqualTo(metadata.CurrentColor));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.CurrentMaterial));
            yield return null;
            Assert.That(acquired != null, Is.True);
            if (underlying)
            {
                metadata.PopMaterial(go.transform);
                metadata.PopColor(go.transform);
                Assert.That(renderer.color, Is.EqualTo(Color.red));
                Assert.That(renderer.sharedMaterial, Is.SameAs(acquired));
            }
            metadata.PopMaterial(early);
            metadata.PopColor(early);
            Assert.That(renderer.color, Is.EqualTo(metadata.OriginalColor));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            yield return null;
            Assert.That(acquired == null && retained == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator InterruptedEnableSuspendsARepairedRenderer([Values] bool disabledAtAwake)
        {
            GameObject go = NewGameObject();
            go.SetActive(!disabledAtAwake);
            MissingRendererSink sink = new() { target = go, repair = static _ => { } };
            SpriteRendererMetadata metadata;
            using (WallstopStudiosLogger.PushSink(sink))
            {
                metadata = go.AddComponent<SpriteRendererMetadata>();
                if (disabledAtAwake)
                {
                    metadata.enabled = false;
                    go.SetActive(true);
                }
            }
            Assert.That(metadata.Materials, Is.Empty);
            go.SetActive(false);
            metadata.enabled = true;
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.white;
            metadata.AssignSiblingComponents();
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            Material source = CreateMaterial();
            Material acquired = null;
            early.onNextEnable = () =>
            {
                metadata.PushColor(early, Color.red);
                acquired = metadata.PushMaterial(early, source);
                metadata.enabled = false;
            };
            go.SetActive(true);
            Assert.That(acquired != null, Is.True);
            Assert.That(metadata.enabled, Is.False);
            yield return null;
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.color, Is.EqualTo(Color.white));
            Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
            Assert.That(metadata.TryGetColor(early, out _), Is.False);
            Assert.That(metadata.TryGetMaterial(early, out _), Is.False);
            metadata.enabled = true;
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            Assert.That(renderer.sharedMaterial, Is.SameAs(acquired));
            metadata.PopMaterial(early);
            metadata.PopColor(early);
            yield return null;
            Assert.That(acquired == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator DestroyingMetadataCancelsAnInterruptedEnable()
        {
            SpriteRendererMetadata metadata = CreateMetadata();
            GameObject go = metadata.gameObject;
            SpriteRenderer renderer = go.GetComponent<SpriteRenderer>();
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            Material source = CreateMaterial();
            Material acquired = null;
            Color original = metadata.OriginalColor;

            go.SetActive(false);
            early.onNextEnable = () =>
            {
                metadata.PushColor(early, Color.red);
                acquired = metadata.PushMaterial(early, source);
                metadata.enabled = false;
            };
            go.SetActive(true);
            Assert.That(acquired != null, Is.True);
            Assert.That(PendingChecksFor(metadata), Is.EqualTo(1));
            Object.DestroyImmediate(metadata); // UNH-SUPPRESS: Destroy before the next maintenance pass.
            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(renderer.color, Is.EqualTo(original));
            yield return null;
            Assert.That(acquired == null && source != null, Is.True);
        }

        [UnityTest]
        public IEnumerator ARendererRepairCanDisableMetadataBeforeFirstEnable()
        {
            GameObject go = NewGameObject();
            SpriteRenderer renderer = null;
            MissingRendererSink sink = new()
            {
                target = go,
                repair = component =>
                {
                    renderer = go.AddComponent<SpriteRenderer>();
                    renderer.color = Color.green;
                    component.AssignSiblingComponents();
                    component.PushColor(renderer, Color.red);
                    component.enabled = false;
                },
            };
            bool logging = WallstopStudiosLogger.IsGlobalLoggingEnabled();
            SpriteRendererMetadata metadata;
            try
            {
                WallstopStudiosLogger.SetGlobalLoggingEnabled(true);
                using LogSinkScope _ = WallstopStudiosLogger.PushSink(sink);
                metadata = go.AddComponent<SpriteRendererMetadata>();
            }
            finally
            {
                WallstopStudiosLogger.SetGlobalLoggingEnabled(logging);
            }

            LogAssert.NoUnexpectedReceived();
            if (!IsWallstopLogCompiledIn(LogType.Error))
            {
                Assert.That(renderer == null, Is.True);
                yield break;
            }
            Assert.That(metadata.enabled, Is.False);
            Assert.That(renderer.color, Is.EqualTo(Color.green));
            Assert.That(metadata.TryGetColor(renderer, out _), Is.False);
            metadata.enabled = true;
            Assert.That(renderer.color, Is.EqualTo(Color.red));
            metadata.PopColor(renderer);
            Assert.That(renderer.color, Is.EqualTo(Color.green));
        }

        private IEnumerator DisableDuringActivation(
            bool fromAwake,
            bool reused,
            bool forceAfterDisable,
            bool ownerExpires,
            bool afterReload = false
        )
        {
            GameObject go = NewGameObject();
            go.SetActive(false);
            SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
            renderer.color = Color.white;
            SpriteMetadataEarlyOwner early = go.AddComponent<SpriteMetadataEarlyOwner>();
            SpriteRendererMetadata metadata = go.AddComponent<SpriteRendererMetadata>();
            if (reused)
            {
                go.SetActive(true);
                metadata.PushColor(renderer, Color.green);
                go.SetActive(false);
#if UNITY_EDITOR
                if (afterReload)
                {
                    metadata.ReleaseForEditorReload();
                }
#endif
            }

            Material source = CreateMaterial();
            Material acquired = null;
            Material temporary = null;
            bool beforeEnable = false;
            bool applied = false;
            if (fromAwake)
            {
                early.onNextAwake = ClaimAndDisable;
            }
            else
            {
                early.onNextEnable = ClaimAndDisable;
            }
            go.SetActive(true);
            Assert.That(beforeEnable && applied, Is.True);
            Assert.That(metadata.enabled, Is.False);
            yield return null;

            Assert.That(PendingChecksFor(metadata), Is.Zero);
            Assert.That(metadata.TryGetColor(early, out _), Is.False);
            Assert.That(metadata.TryGetMaterial(early, out _), Is.False);
            Assert.That(renderer.color, Is.EqualTo(forceAfterDisable ? Color.blue : Color.white));
            Assert.That(
                renderer.sharedMaterial,
                Is.SameAs(forceAfterDisable ? temporary : metadata.OriginalMaterial)
            );
            Assert.That(acquired != null, Is.True);
            Assert.That(temporary != null, Is.EqualTo(forceAfterDisable));
            if (ownerExpires)
            {
                Object.Destroy(early); // UNH-SUPPRESS: Expire the owner before restoring the sprite.
                yield return null;
            }

            metadata.enabled = true;
            Color underneath = reused && !afterReload ? Color.green : Color.white;
            Assert.That(renderer.color, Is.EqualTo(ownerExpires ? underneath : Color.red));
            Assert.That(
                renderer.sharedMaterial,
                Is.SameAs(ownerExpires ? metadata.OriginalMaterial : acquired)
            );
            yield return null;
            Assert.That(temporary == null, Is.True);
            Assert.That(acquired == null, Is.EqualTo(ownerExpires));
            if (!ownerExpires)
            {
                metadata.PopColor(early);
                metadata.PopMaterial(early);
                Assert.That(renderer.color, Is.EqualTo(underneath));
                Assert.That(renderer.sharedMaterial, Is.SameAs(metadata.OriginalMaterial));
                yield return null;
            }

            Assert.That(acquired == null && source != null, Is.True);

            void ClaimAndDisable()
            {
                beforeEnable =
                    metadata.enabled
                    && go.activeInHierarchy
                    && (
                        reused ? !metadata.TryGetColor(renderer, out _) : !metadata.Materials.Any()
                    );
                metadata.PushColor(early, Color.red);
                acquired = metadata.PushMaterial(early, source);
                applied =
                    acquired != null
                    && renderer.color == Color.red
                    && renderer.sharedMaterial == acquired;
                metadata.enabled = false;
                if (forceAfterDisable)
                {
                    metadata.PushColor(go.transform, Color.blue, force: true);
                    temporary = metadata.PushMaterial(go.transform, source, force: true);
                }
            }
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

        private sealed class MissingRendererSink : IWallstopLogSink
        {
            internal GameObject target;
            internal System.Action<SpriteRendererMetadata> repair;

            bool IWallstopLogSink.TryHandle(in WallstopLogRecord record)
            {
                if (
                    record.Level != LogType.Error
                    || record.Context is not SpriteRendererMetadata metadata
                    || !ReferenceEquals(target, metadata.gameObject)
                )
                {
                    return false;
                }
                repair(metadata);
                return true;
            }
        }
    }
}
