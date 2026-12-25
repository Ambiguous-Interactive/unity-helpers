// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Visuals
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Visuals;
    using Object = UnityEngine.Object;

    /// <summary>Checks native resource ownership where Unity does not send OnDestroy to a line.</summary>
    [TestFixture]
    [Category("Fast")]
    public sealed class BendableLineReleaseTests : CommonTestBase
    {
        private const int HostCount = 3;

        private static int CountLineMeshes()
        {
            int count = 0;
            foreach (Mesh mesh in Resources.FindObjectsOfTypeAll<Mesh>())
            {
                if (string.Equals(mesh.name, nameof(BendableLine), StringComparison.Ordinal))
                {
                    ++count;
                }
            }
            return count;
        }

        private static Mesh MeshOf(BendableLine line)
        {
            return line.GetComponent<MeshFilter>().sharedMesh;
        }

        private static Material MaterialOf(BendableLine line)
        {
            return line.GetComponent<MeshRenderer>().sharedMaterial;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReleaseBeforeHostDestructionLeavesNoOwnedResources(bool active)
        {
            int meshesBefore = CountLineMeshes();
            List<Mesh> meshes = new();
            List<Material> materials = new();
            for (int index = 0; index < HostCount; ++index)
            {
                BendableLine line = CreateLine(active);
                Assert.IsTrue(line.TryRefresh());
                meshes.Add(MeshOf(line));
                materials.Add(MaterialOf(line));
                Sprite sprite = line.Sprite;
                Texture2D texture = sprite.texture;
                Assert.AreEqual(meshesBefore + 1, CountLineMeshes());

                line.ReleaseResources();
                Assert.IsTrue(MeshOf(line) == null);
                Assert.IsTrue(MaterialOf(line) == null);
                Object.DestroyImmediate(line.gameObject); // UNH-SUPPRESS: Edit-mode teardown is the subject.

                Assert.IsTrue(sprite != null);
                Assert.IsTrue(texture != null);
            }
            Assert.AreEqual(HostCount, meshes.Count);
            foreach (Mesh mesh in meshes)
            {
                Assert.IsTrue(mesh == null);
            }
            foreach (Material material in materials)
            {
                Assert.IsTrue(material == null);
            }
            Assert.AreEqual(meshesBefore, CountLineMeshes());
        }

        [UnityTest]
        public IEnumerator ReleaseOffTheMainThreadReleasesOnTheMainThread()
        {
            BendableLine line = CreateLine(active: false);
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = Track(MeshOf(line));
            Material material = Track(MaterialOf(line));

            Exception failure = Task.Run(() =>
                {
                    try
                    {
                        line.ReleaseResources();
                        return null;
                    }
                    catch (Exception exception)
                    {
                        return exception;
                    }
                })
                .GetAwaiter()
                .GetResult();

            Assert.IsTrue(failure == null, $"Unexpected {failure}");
            Assert.IsTrue(mesh != null, "The main thread has not run yet.");
            yield return WaitUntilDestroyed(mesh);
            Assert.IsTrue(mesh == null);
            Assert.IsTrue(material == null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReleaseAfterHostDestructionFreesWhatTeardownLeaves(bool active)
        {
            int meshesBefore = CountLineMeshes();
            BendableLine line = CreateLine(active);
            Assert.IsTrue(line.TryRefresh());
            Mesh mesh = Track(MeshOf(line));
            Material material = Track(MaterialOf(line));

            Object.DestroyImmediate(line.gameObject); // UNH-SUPPRESS: Edit-mode teardown is the subject.
            Assert.IsTrue(line == null);
            Assert.IsTrue(mesh != null, "Control: edit-mode teardown alone keeps the mesh.");
            Assert.IsTrue(
                material != null,
                "Control: edit-mode teardown alone keeps the material."
            );
            Assert.AreEqual(meshesBefore + 1, CountLineMeshes());

            line.ReleaseResources();
            Assert.IsTrue(mesh == null);
            Assert.IsTrue(material == null);
            line.ReleaseResources();
            Assert.AreEqual(meshesBefore, CountLineMeshes());
        }

        [Test]
        public void ReleaseIsSafeBeforeDrawingAndWhenRepeated()
        {
            int meshesBefore = CountLineMeshes();
            BendableLine line = CreateLine(active: true);
            line.ReleaseResources();
            Assert.IsTrue(MeshOf(line) == null);
            Assert.IsTrue(line.TryRefresh());
            line.ReleaseResources();
            line.ReleaseResources();
            Assert.AreEqual(meshesBefore, CountLineMeshes());
        }

        [Test]
        public void ReleaseFreesResourcesOfALineThatCouldNotDraw()
        {
            int meshesBefore = CountLineMeshes();
            BendableLine line = CreateLine(active: true);
            line.End = null;
            Assert.IsFalse(line.TryRefresh());
            Assert.AreEqual(meshesBefore + 1, CountLineMeshes());
            line.ReleaseResources();
            Assert.AreEqual(meshesBefore, CountLineMeshes());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RefreshAfterReleaseDrawsTheSameGeometry(bool active)
        {
            BendableLine line = CreateLine(active);
            line.Control = new Vector2(2f, 3f);
            line.Segments = 5;
            Assert.IsTrue(line.TryRefresh());
            Mesh released = MeshOf(line);
            Vector3[] vertices = released.vertices;
            Vector2[] uv = released.uv;
            int[] triangles = released.triangles;
            Bounds bounds = released.bounds;
            Assert.AreEqual(12, vertices.Length);

            line.ReleaseResources();
            Assert.IsTrue(released == null);
            Assert.IsTrue(line.TryRefresh());

            Mesh redrawn = MeshOf(line);
            CollectionAssert.AreEqual(vertices, redrawn.vertices);
            CollectionAssert.AreEqual(uv, redrawn.uv);
            CollectionAssert.AreEqual(triangles, redrawn.triangles);
            Assert.AreEqual(bounds, redrawn.bounds);
            Assert.IsTrue(MaterialOf(line).mainTexture == line.Sprite.texture);
            line.ReleaseResources();
        }

        [Test]
        public void ReleaseKeepsAMeshAndMaterialAssignedByTheCaller()
        {
            BendableLine line = CreateLine(active: true);
            Assert.IsTrue(line.TryRefresh());
            Mesh ownedMesh = MeshOf(line);
            Material ownedMaterial = MaterialOf(line);
            Mesh callerMesh = Track(new Mesh());
            Material callerMaterial = Track(new Material(ownedMaterial.shader));
            line.GetComponent<MeshFilter>().sharedMesh = callerMesh;
            line.GetComponent<MeshRenderer>().sharedMaterial = callerMaterial;

            line.ReleaseResources();
            line.ReleaseResources();

            Assert.IsTrue(ownedMesh == null);
            Assert.IsTrue(ownedMaterial == null);
            Assert.IsTrue(callerMesh != null);
            Assert.IsTrue(callerMaterial != null);
            Assert.AreSame(callerMesh, MeshOf(line));
            Assert.AreSame(callerMaterial, MaterialOf(line));
        }

        private BendableLine CreateLine(bool active)
        {
            GameObject host = Track(
                EditorUtility.CreateGameObjectWithHideFlags(
                    nameof(BendableLineReleaseTests),
                    HideFlags.HideAndDontSave,
                    typeof(MeshFilter),
                    typeof(MeshRenderer)
                )
            );
            host.SetActive(active);
            BendableLine line = host.AddComponent<BendableLine>();
            Texture2D texture = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            line.Sprite = Track(
                Sprite.Create(
                    texture,
                    new Rect(0, 0, 2, 2),
                    Vector2.zero,
                    1f,
                    0,
                    SpriteMeshType.FullRect
                )
            );
            line.Start = Vector2.zero;
            line.End = Vector2.one;
            line.Progress = 1f;
            return line;
        }
    }
}
