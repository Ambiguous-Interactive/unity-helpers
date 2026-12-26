// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
#if UNITY_EDITOR
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Editor.CustomEditors;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    public sealed class PolygonCollider2DOptimizerEditorTests : CommonTestBase
    {
        private const string Folder = "Assets/Temp/PolygonCollider2DOptimizerEditorTests";

        private static readonly Vector2[] DetailedSquare =
        {
            new(0, 0),
            new(1, 0.01f),
            new(2, 0),
            new(2, 2),
            new(0, 2),
        };

        private static readonly Vector2[] Square = { new(0, 0), new(2, 0), new(2, 2), new(0, 2) };
        private static readonly Vector2[] Triangle = { new(0, 0), new(5, 0), new(5, 5) };

        private static void AssertOriginalPath(
            PolygonCollider2DOptimizer optimizer,
            PolygonCollider2D collider,
            Vector2[] expected
        )
        {
            optimizer.tolerance = 0;
            optimizer.Refresh();
            CollectionAssert.AreEqual(expected, collider.GetPath(0));
        }

        [TearDown]
        public override void TearDown()
        {
            Undo.ClearAll();
            base.TearDown();
            CleanupTrackedFoldersAndAssets();
        }

        [Test]
        public void InspectorToleranceChangeIsUndoneTogetherWithTheCollider()
        {
            PolygonCollider2D collider = CreateOptimizedCollider(
                out PolygonCollider2DOptimizer optimizer
            );
            PolygonCollider2DOptimizerEditor editor =
                Track(Editor.CreateEditor(optimizer)) as PolygonCollider2DOptimizerEditor;
            Assert.IsTrue(editor != null);

            Undo.IncrementCurrentGroup();
            editor.serializedObject.Update();
            editor
                .serializedObject.FindProperty(nameof(PolygonCollider2DOptimizer.tolerance))
                .doubleValue = 0.001;
            editor.ApplyInspectorProperties();
            CollectionAssert.AreEqual(DetailedSquare, collider.GetPath(0));

            Undo.PerformUndo();
            Assert.AreEqual(0.1, optimizer.tolerance);
            CollectionAssert.AreEqual(Square, collider.GetPath(0));

            Undo.PerformRedo();
            Assert.AreEqual(0.001, optimizer.tolerance);
            CollectionAssert.AreEqual(DetailedSquare, collider.GetPath(0));
        }

        [Test]
        public void UndoOfASerializedToleranceChangeKeepsTheOriginalPaths()
        {
            PolygonCollider2D collider = CreateOptimizedCollider(
                out PolygonCollider2DOptimizer optimizer
            );
            foreach (double tolerance in new[] { 0.001, 0 })
            {
                Undo.IncrementCurrentGroup();
                using SerializedObject serialized = new(optimizer);
                serialized.FindProperty(nameof(PolygonCollider2DOptimizer.tolerance)).doubleValue =
                    tolerance;
                serialized.ApplyModifiedProperties();
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                optimizer.Refresh();
                Assert.AreEqual(0.1, optimizer.tolerance);
                CollectionAssert.AreEqual(Square, collider.GetPath(0));
            }

            AssertOriginalPath(optimizer, collider, DetailedSquare);
        }

        [Test]
        public void UndoOfAColliderEditBringsBackTheEarlierOriginalPaths()
        {
            PolygonCollider2D collider = CreateOptimizedCollider(
                out PolygonCollider2DOptimizer optimizer
            );

            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(collider, "Edit collider");
            collider.SetPath(0, Triangle);
            optimizer.Refresh();
            CollectionAssert.AreEqual(Triangle, collider.GetPath(0));

            Undo.PerformUndo();
            optimizer.Refresh();
            CollectionAssert.AreEqual(Square, collider.GetPath(0));
            AssertOriginalPath(optimizer, collider, DetailedSquare);
        }

        [Test]
        public void UndoOfTwoColliderEditsBringsBackTheFirstOriginalPaths()
        {
            PolygonCollider2D collider = CreateOptimizedCollider(
                out PolygonCollider2DOptimizer optimizer
            );
            Vector2[] kite = { new(0, 0), new(3, 1), new(4, 4), new(1, 3) };
            foreach (Vector2[] edit in new[] { Triangle, kite })
            {
                Undo.IncrementCurrentGroup();
                Undo.RegisterCompleteObjectUndo(collider, "Edit collider");
                collider.SetPath(0, edit);
                optimizer.Refresh();
                CollectionAssert.AreEqual(edit, collider.GetPath(0));
            }

            foreach (Vector2[] earlier in new[] { Triangle, Square })
            {
                Undo.PerformUndo();
                optimizer.Refresh();
                CollectionAssert.AreEqual(earlier, collider.GetPath(0));
            }
            AssertOriginalPath(optimizer, collider, DetailedSquare);
        }

        [Test]
        public void PrefabInstanceKeepsItsOwnEdit()
        {
            GameObject prefab = CreatePrefab("Edited.prefab");
            GameObject instance = Track(PrefabUtility.InstantiatePrefab(prefab) as GameObject);
            PolygonCollider2D collider = instance.GetComponent<PolygonCollider2D>();
            PolygonCollider2DOptimizer optimizer =
                instance.GetComponent<PolygonCollider2DOptimizer>();
            collider.SetPath(0, Triangle);
            optimizer.Refresh();
            CollectionAssert.AreEqual(Triangle, collider.GetPath(0));
            AssertOriginalPath(optimizer, collider, Triangle);

            PolygonCollider2D prefabCollider = prefab.GetComponent<PolygonCollider2D>();
            CollectionAssert.AreEqual(Square, prefabCollider.GetPath(0));
        }

        [Test]
        public void PrefabInstanceThatOnlyOverridesTheComponentKeepsTheDetail()
        {
            GameObject prefab = CreatePrefab("Inner.prefab");
            GameObject host = Track(new GameObject("Host"));
            GameObject inner = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            Assert.IsTrue(inner != null);
            inner.transform.SetParent(host.transform);
            PolygonCollider2DOptimizer innerOptimizer =
                inner.GetComponent<PolygonCollider2DOptimizer>();
            innerOptimizer.tolerance = 0.001;
            innerOptimizer.Refresh();
            PrefabUtility.RecordPrefabInstancePropertyModifications(innerOptimizer);
            string hostPath = Folder + "/Host.prefab";
            TrackAssetPath(hostPath);
            GameObject hostPrefab = PrefabUtility.SaveAsPrefabAsset(host, hostPath);
            Assert.IsTrue(hostPrefab != null);

            GameObject instance = Track(PrefabUtility.InstantiatePrefab(hostPrefab) as GameObject);
            PolygonCollider2DOptimizer optimizer =
                instance.GetComponentInChildren<PolygonCollider2DOptimizer>();
            PolygonCollider2D collider = optimizer.GetComponent<PolygonCollider2D>();
            optimizer.Refresh();
            Assert.AreEqual(0.001, optimizer.tolerance);
            CollectionAssert.AreEqual(DetailedSquare, collider.GetPath(0));
        }

        private PolygonCollider2D CreateOptimizedCollider(out PolygonCollider2DOptimizer optimizer)
        {
            GameObject gameObject = Track(
                new GameObject("Optimized collider", typeof(PolygonCollider2D))
            );
            PolygonCollider2D collider = gameObject.GetComponent<PolygonCollider2D>();
            collider.SetPath(0, DetailedSquare);
            optimizer = gameObject.AddComponent<PolygonCollider2DOptimizer>();
            optimizer.tolerance = 0.1;
            optimizer.Refresh();
            CollectionAssert.AreEqual(Square, collider.GetPath(0));
            return collider;
        }

        private GameObject CreatePrefab(string fileName)
        {
            EnsureFolder(Folder);
            string path = Folder + "/" + fileName;
            TrackAssetPath(path);
            PolygonCollider2D source = CreateOptimizedCollider(out _);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(source.gameObject, path);
            Assert.IsTrue(prefab != null);
            return prefab;
        }
    }
#endif
}
