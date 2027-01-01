// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.SceneManagement;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class MatchColliderToSpriteAdditionalTests : CommonTestBase
    {
        private Sprite _spriteWithNoShapes;

        private static int StepsToRestoreIgnoredPair(
            PhysicsScene2D world,
            PolygonCollider2D polygon,
            BoxCollider2D box,
            bool moveToIsland,
            Action restorePaths,
            Action assertNoContact
        )
        {
            const int maxSteps = 2;
            Rigidbody2D body = box.attachedRigidbody;
            body.position = new Vector2(100, 100);
            Assert.IsFalse(Touches());
            assertNoContact();
            Physics2D.IgnoreCollision(polygon, box);
            Assert.IsTrue(Physics2D.GetIgnoreCollision(polygon, box));
            restorePaths();
            Assert.IsTrue(Physics2D.GetIgnoreCollision(polygon, box));
            body.position = Vector2.one;
            Assert.IsTrue(polygon.OverlapPoint(body.position));
            Assert.IsFalse(Touches());
            assertNoContact();
            Physics2D.IgnoreCollision(polygon, box, false);
            Assert.IsFalse(Physics2D.GetIgnoreCollision(polygon, box));
            if (moveToIsland)
            {
                body.position = new Vector2(9, 1);
            }

            int steps = 1;
            while (!Touches())
            {
                assertNoContact();
                ++steps;
                Assert.LessOrEqual(steps, maxSteps, "The restored pair never touched.");
            }
            return steps;

            bool Touches()
            {
                Assert.IsTrue(world.Simulate(1f / 60f));
                return polygon.IsTouching(box);
            }
        }

        private static void SetPaths(PolygonCollider2D polygon, Sprite sprite)
        {
            List<Vector2> path = new();
            int count = sprite.GetPhysicsShapeCount();
            polygon.pathCount = count;
            for (int i = 0; i < count; ++i)
            {
                path.Clear();
                _ = sprite.GetPhysicsShape(i, path);
                polygon.SetPath(i, path);
            }
        }

        [TestCase("1001")]
        [TestCase("0110")]
        public void ExactArtDiagonalOpaquePixelsMatchNativeCollider(string input)
        {
            Texture2D texture = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            Color32[] pixels = new Color32[4];
            for (int index = 0; index < input.Length; ++index)
            {
                pixels[index] = new Color32(
                    255,
                    255,
                    255,
                    input[index] == '1' ? (byte)255 : (byte)0
                );
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero, 1));
            GameObject gameObject = Track(
                new GameObject("Diagonal sprite", typeof(PolygonCollider2D), typeof(SpriteRenderer))
            );
            gameObject.GetComponent<SpriteRenderer>().sprite = sprite;
            MatchColliderToSprite matcher = gameObject.AddComponent<MatchColliderToSprite>();
            matcher.traceExactly = true;
            matcher.RebuildCollider();
            Physics2D.SyncTransforms();
            Assert.AreEqual(1, matcher.polygonCollider.pathCount);
            for (int index = 0; index < input.Length; ++index)
            {
                Assert.AreEqual(
                    input[index] == '1',
                    matcher.polygonCollider.OverlapPoint(
                        new Vector2(index % 2 + 0.5f, index / 2 + 0.5f)
                    ),
                    $"Pixel {index}"
                );
            }
        }

        [UnityTest]
        public IEnumerator DisabledMatcherPreservesBakedColliderOnStartup()
        {
            GameObject gameObject = Track(
                new GameObject("Baked sprite", typeof(PolygonCollider2D), typeof(SpriteRenderer))
            );
            gameObject.SetActive(false);
            MatchColliderToSprite matcher = gameObject.AddComponent<MatchColliderToSprite>();
            matcher.enabled = false;
            matcher.traceExactly = true;
            PolygonCollider2D collider = gameObject.GetComponent<PolygonCollider2D>();
            Vector2[] baked = { Vector2.zero, Vector2.right, Vector2.up };
            collider.pathCount = 1;
            collider.SetPath(0, baked);
            gameObject.SetActive(true);
            yield return null;
            CollectionAssert.AreEqual(baked, collider.GetPath(0));
        }

        [Test]
        public void ExactArtIsOptInAndDoesNotExpandOneOpaquePixel()
        {
            Texture2D texture = Track(new Texture2D(4, 4, TextureFormat.RGBA32, false));
            Color32[] pixels = new Color32[16];
            pixels[5] = new Color32(255, 255, 255, 128);
            texture.SetPixels32(pixels);
            texture.Apply();
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.zero, 1));
            Vector2[] generated = { Vector2.zero, new(4, 0), new(4, 4), new(0, 4) };
            sprite.OverridePhysicsShape(new[] { generated });
            GameObject gameObject = Track(
                new GameObject("Exact sprite", typeof(PolygonCollider2D), typeof(SpriteRenderer))
            );
            gameObject.GetComponent<SpriteRenderer>().sprite = sprite;
            MatchColliderToSprite matcher = gameObject.AddComponent<MatchColliderToSprite>();
            Assert.IsFalse(matcher.traceExactly);
            matcher.RebuildCollider();
            CollectionAssert.AreEqual(generated, matcher.polygonCollider.GetPath(0));
            matcher.traceExactly = true;
            matcher.SendMessage("Update");
            CollectionAssert.AreEquivalent(
                new[]
                {
                    new Vector2(1, 1),
                    new Vector2(2, 1),
                    new Vector2(2, 2),
                    new Vector2(1, 2),
                },
                matcher.polygonCollider.GetPath(0)
            );
            matcher.alphaThreshold = 129;
            matcher.SendMessage("Update");
            Assert.AreEqual(0, matcher.polygonCollider.pathCount);
            matcher.alphaThreshold = 128;
            matcher.SendMessage("Update");
            Assert.AreEqual(1, matcher.polygonCollider.pathCount);
            matcher.minimumTracedArea = 2;
            matcher.SendMessage("Update");
            Assert.AreEqual(0, matcher.polygonCollider.pathCount);
            matcher.traceExactly = false;
            matcher.SendMessage("Update");
            CollectionAssert.AreEqual(generated, matcher.polygonCollider.GetPath(0));
        }

        [Test]
        public void ExactArtUnreadableFailurePreservesColliderAndLogsOnce()
        {
            GameObject gameObject = Track(
                new GameObject(
                    "Unreadable sprite",
                    typeof(PolygonCollider2D),
                    typeof(SpriteRenderer)
                )
            );
            Texture2D texture = Track(new Texture2D(2, 2));
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero));
            texture.Apply(false, true);
            gameObject.GetComponent<SpriteRenderer>().sprite = sprite;
            MatchColliderToSprite matcher = gameObject.AddComponent<MatchColliderToSprite>();
            Vector2[] previous = { Vector2.zero, Vector2.right, Vector2.up };
            matcher.polygonCollider.pathCount = 1;
            matcher.polygonCollider.SetPath(0, previous);
            matcher.traceExactly = true;
            LogAssert.Expect(
                LogType.Warning,
                new System.Text.RegularExpressions.Regex(
                    "Exact sprite art needs.*existing collider was preserved"
                )
            );
            matcher.RebuildCollider();
            CollectionAssert.AreEqual(previous, matcher.polygonCollider.GetPath(0));
            matcher.SendMessage("Update");
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExactArtKeepsHoleCentersOutsideNativeCollider(bool diagonalOpening)
        {
            Texture2D texture = Track(new Texture2D(3, 3, TextureFormat.RGBA32, false));
            Color32[] pixels = new Color32[9];
            System.Array.Fill(pixels, new Color32(255, 255, 255, 255));
            pixels[4] = default;
            if (diagonalOpening)
            {
                pixels[8] = default;
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            Sprite sprite = Track(Sprite.Create(texture, new Rect(0, 0, 3, 3), Vector2.zero, 1));
            GameObject gameObject = Track(
                new GameObject("Sprite hole", typeof(PolygonCollider2D), typeof(SpriteRenderer))
            );
            gameObject.GetComponent<SpriteRenderer>().sprite = sprite;
            MatchColliderToSprite matcher = gameObject.AddComponent<MatchColliderToSprite>();
            matcher.traceExactly = true;
            matcher.RebuildCollider();
            Physics2D.SyncTransforms();
            Assert.AreEqual(2, matcher.polygonCollider.pathCount);
            Assert.IsTrue(matcher.polygonCollider.OverlapPoint(new Vector2(0.5f, 0.5f)));
            Assert.IsFalse(matcher.polygonCollider.OverlapPoint(new Vector2(1.5f, 1.5f)));
            Assert.AreEqual(
                !diagonalOpening,
                matcher.polygonCollider.OverlapPoint(new Vector2(2.5f, 2.5f))
            );
        }

        [SetUp]
        public override void BaseSetUp()
        {
            base.BaseSetUp();
            Texture2D tex = Track(new Texture2D(8, 8));
            _spriteWithNoShapes = Track(
                Sprite.Create(tex, new Rect(0, 0, 8, 8), new Vector2(0.5f, 0.5f), 100f)
            );
        }

        [UnityTest]
        public IEnumerator OverrideProducerNullWinsOverComponents()
        {
            GameObject go = Track(
                new GameObject(
                    "Test",
                    typeof(PolygonCollider2D),
                    typeof(SpriteRenderer),
                    typeof(RectTransform),
                    typeof(CanvasRenderer),
                    typeof(Image),
                    typeof(MatchColliderToSprite)
                )
            );
            SpriteRenderer renderer = go.GetComponent<SpriteRenderer>();
            Image image = go.GetComponent<Image>();
            renderer.sprite = _spriteWithNoShapes;
            image.sprite = _spriteWithNoShapes;

            MatchColliderToSprite matcher = go.GetComponent<MatchColliderToSprite>();
            matcher.spriteOverrideProducer = () => null;

            matcher.RebuildCollider();
            yield return null;

            Assert.IsTrue(matcher._lastHandled == null);
            Assert.AreEqual(0, go.GetComponent<PolygonCollider2D>().pathCount);
        }

        [UnityTest]
        public IEnumerator SpriteWithNoPhysicsShapesClearsCollider()
        {
            GameObject go = Track(
                new GameObject(
                    "Test",
                    typeof(PolygonCollider2D),
                    typeof(SpriteRenderer),
                    typeof(MatchColliderToSprite)
                )
            );
            go.GetComponent<SpriteRenderer>().sprite = _spriteWithNoShapes;
            MatchColliderToSprite matcher = go.GetComponent<MatchColliderToSprite>();

            matcher.RebuildCollider();
            yield return null;

            Assert.AreEqual(0, go.GetComponent<PolygonCollider2D>().pathCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PhysicsPathsRetainOrderAndOffsetUntilCleared(bool enabled)
        {
            Sprite sprite = MakePhysicsSprite(8, new Vector2(0.25f, 0.75f), 12);
            GameObject host = NewGameObject();
            host.transform.localScale = new Vector3(-2, 3, 1);
            host.transform.rotation = Quaternion.Euler(0, 0, 30);
            PolygonCollider2D polygon = host.AddComponent<PolygonCollider2D>();
            Vector2 offset = new(0.75f, -0.25f);
            polygon.offset = offset;
            polygon.enabled = enabled;
            SpriteRenderer renderer = host.AddComponent<SpriteRenderer>();
            renderer.sprite = _spriteWithNoShapes;
            MatchColliderToSprite matcher = host.AddComponent<MatchColliderToSprite>();
            matcher.spriteOverrideProducer = () => sprite;
            int updates = 0;
            matcher.colliderUpdated += () =>
            {
                ++updates;
                Assert.AreEqual(enabled, polygon.enabled);
                Assert.AreEqual(sprite.GetPhysicsShapeCount(), polygon.pathCount);
            };

            matcher.RebuildCollider();
            Assert.AreEqual(1, updates);
            AssertPaths();
            renderer.UpdateShapeToSprite();
            Assert.AreEqual(0, polygon.pathCount);
            Helpers.UpdateShapeToSprite(sprite, polygon);
            AssertPaths();
            Helpers.UpdateShapeToSprite(null, polygon);
            AssertPaths();
            sprite = _spriteWithNoShapes;
            matcher.RebuildCollider();
            Assert.AreEqual(2, updates);
            Assert.AreEqual(0, polygon.pathCount);
            Assert.AreEqual(enabled, polygon.enabled);
            Assert.AreEqual(offset, polygon.offset);

            void AssertPaths()
            {
                Assert.AreEqual(enabled, polygon.enabled);
                Assert.AreEqual(offset, polygon.offset);
                int pathCount = sprite.GetPhysicsShapeCount();
                Assert.AreEqual(3, pathCount);
                Assert.AreEqual(pathCount, polygon.pathCount);
                List<Vector2> expected = new();
                for (int path = 0; path < pathCount; ++path)
                {
                    expected.Clear();
                    _ = sprite.GetPhysicsShape(path, expected);
                    CollectionAssert.AreEqual(expected, polygon.GetPath(path));
                }
            }
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void LivePathChangesKeepContactsAndIgnoredPairs(bool trigger, bool moveToIsland)
        {
            CreateSceneParameters parameters = new(LocalPhysicsMode.Physics2D);
            Scene scene = SceneManager.CreateScene(
                nameof(LivePathChangesKeepContactsAndIgnoredPairs),
                parameters
            );
            TrackAsyncDisposal(() => SceneManager.UnloadSceneAsync(scene).AsValueTask());
            PhysicsScene2D world = scene.GetPhysicsScene2D();
            GameObject host = NewGameObject();
            GameObject visitor = NewGameObject();
            SceneManager.MoveGameObjectToScene(host, scene);
            SceneManager.MoveGameObjectToScene(visitor, scene);
            PolygonCollider2D polygon = host.AddComponent<PolygonCollider2D>();
            polygon.isTrigger = trigger;
            SpriteRenderer renderer = host.AddComponent<SpriteRenderer>();
            Sprite first = MakePhysicsSprite(8, Vector2.zero, 1);
            Sprite second = MakePhysicsSprite(12, Vector2.zero, 1);
            renderer.sprite = first;
            MatchColliderToSprite matcher = host.AddComponent<MatchColliderToSprite>();
            matcher.enabled = false;
            matcher.RebuildCollider();

            CollisionProxy proxy = host.AddComponent<CollisionProxy>();
            int entries = 0;
            int stays = 0;
            int exits = 0;
            if (trigger)
            {
                proxy.OnTriggerEnter += _ => ++entries;
                proxy.OnTriggerStay += _ => ++stays;
                proxy.OnTriggerExit += _ => ++exits;
            }
            else
            {
                proxy.OnCollisionEnter += _ => ++entries;
                proxy.OnCollisionStay += _ => ++stays;
                proxy.OnCollisionExit += _ => ++exits;
            }
            Rigidbody2D body = visitor.AddComponent<Rigidbody2D>();
            body.constraints = RigidbodyConstraints2D.FreezeAll;
            body.sleepMode = RigidbodySleepMode2D.NeverSleep;
            body.position = Vector2.one;
            BoxCollider2D box = visitor.AddComponent<BoxCollider2D>();
            Step(true, 1, 0);
            Assert.IsFalse(polygon.OverlapPoint(new Vector2(4, 4)));

            renderer.sprite = second;
            matcher.RebuildCollider();
            Assert.IsTrue(polygon.IsTouching(box));
            Step(true, 1, 0);
            Assert.Less(0, stays);

            body.position = new Vector2(9, 1);
            Step(false, 1, 1);
            Helpers.UpdateShapeToSprite(first, polygon);
            Assert.IsFalse(polygon.IsTouching(box));
            Step(true, 2, 1);
            renderer.UpdateShapeToSprite();
            Assert.IsTrue(polygon.IsTouching(box));
            Step(false, 2, 2);

            int steps = StepsToRestoreIgnoredPair(
                world,
                polygon,
                box,
                moveToIsland,
                () =>
                {
                    renderer.sprite = first;
                    matcher.RebuildCollider();
                },
                () =>
                {
                    Assert.AreEqual(2, entries);
                    Assert.AreEqual(2, exits);
                }
            );
            Assert.AreEqual(3, entries);
            Assert.AreEqual(2, exits);

            /*
              Unity decides which step reports the contact. Set the same paths directly to compare.
              Another position can change the step, so repeat the moves in a separate physics scene.
            */
            Scene controlScene = SceneManager.CreateScene(
                nameof(LivePathChangesKeepContactsAndIgnoredPairs) + nameof(SetPaths),
                parameters
            );
            TrackAsyncDisposal(() => SceneManager.UnloadSceneAsync(controlScene).AsValueTask());
            GameObject controlHost = NewGameObject();
            GameObject controlVisitor = NewGameObject();
            SceneManager.MoveGameObjectToScene(controlHost, controlScene);
            SceneManager.MoveGameObjectToScene(controlVisitor, controlScene);
            controlVisitor.transform.position = new Vector3(9, 1, 0);
            PolygonCollider2D control = controlHost.AddComponent<PolygonCollider2D>();
            control.isTrigger = trigger;
            SetPaths(control, second);
            Rigidbody2D controlBody = controlVisitor.AddComponent<Rigidbody2D>();
            controlBody.constraints = body.constraints;
            controlBody.sleepMode = body.sleepMode;
            BoxCollider2D controlBox = controlVisitor.AddComponent<BoxCollider2D>();
            int controlSteps = StepsToRestoreIgnoredPair(
                controlScene.GetPhysicsScene2D(),
                control,
                controlBox,
                moveToIsland,
                () => SetPaths(control, first),
                () => Assert.IsFalse(control.IsTouching(controlBox))
            );
            Assert.AreEqual(controlSteps, steps);
#if UNITY_2022_3_OR_NEWER
            Assert.AreEqual(1, steps);
#endif

            void Step(bool touching, int entered, int exited)
            {
                Assert.IsTrue(world.Simulate(1f / 60f));
                Assert.AreEqual(touching, polygon.IsTouching(box));
                Assert.AreEqual(entered, entries);
                Assert.AreEqual(exited, exits);
            }
        }

        private Sprite MakePhysicsSprite(float left, Vector2 pivot, float pixelsPerUnit)
        {
            Texture2D texture = Track(new Texture2D(16, 8));
            Sprite sprite = Track(
                Sprite.Create(texture, new Rect(0, 0, 16, 8), pivot, pixelsPerUnit)
            );
            Vector2[] outline = { new(0, 0), new(6, 0), new(6, 6), new(0, 6) };
            Vector2[] hole = { new(3, 3), new(3, 5), new(5, 5), new(5, 3) };
            Vector2[] island = { new(left, 0), new(left + 2, 0), new(left + 2, 3), new(left, 3) };
            sprite.OverridePhysicsShape(new[] { outline, hole, island });
            return sprite;
        }
    }
}
