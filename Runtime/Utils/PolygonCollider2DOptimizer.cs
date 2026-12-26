// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using Core.Attributes;
    using Core.Helper;
    using UnityEngine;
#if UNITY_EDITOR
    using UnityEditor;
#endif

    /// <summary>
    /// Polygon collider optimizer. Removes points from the collider polygon with
    /// the given reduction Tolerance
    /// </summary>
    /// <remarks>
    /// The component keeps the paths it simplified, so a smaller tolerance brings detail back. When the
    /// collider was edited since then, the edited paths replace the kept ones.
    /// </remarks>
    [AddComponentMenu("Wallstop Studios/Unity Helpers/Polygon Collider Optimizer")]
    [RequireComponent(typeof(PolygonCollider2D))]
    public sealed class PolygonCollider2DOptimizer : MonoBehaviour
    {
#if UNITY_EDITOR
        private const int EarlierResultLimit = 32;

        private static int UndoCount;
#endif

        public double tolerance;

        [SerializeField]
        internal List<PolygonColliderPath> _originalPaths = new();

        /* What the collider looked like after the last run. Empty in data saved by older versions. */
        [SerializeField]
        internal List<PolygonColliderPath> _appliedPaths = new();

        [SiblingComponent]
#pragma warning disable CS0649
        private PolygonCollider2D _collider;
#pragma warning restore CS0649

#if UNITY_EDITOR
        /*
            Undo restores the lists above, but not always the collider paths that were written with them.
            The last results are kept outside of Undo, so that such a collider is not taken for an edit. The
            earlier ones count only after an Undo, because an edit can also draw an earlier result again.
        */
        [NonSerialized]
        private List<PolygonColliderPath> _latestOriginalPaths;

        [NonSerialized]
        private List<PolygonColliderPath> _latestAppliedPaths;

        [NonSerialized]
        private readonly List<(
            List<PolygonColliderPath> original,
            List<PolygonColliderPath> applied
        )> _earlierResults = new();

        [NonSerialized]
        private int _undoCountAtLastRun;

        [InitializeOnLoadMethod]
        private static void CountUndos()
        {
            Undo.undoRedoPerformed -= CountUndo;
            Undo.undoRedoPerformed += CountUndo;
        }

        private static void CountUndo()
        {
            ++UndoCount;
        }
#endif

        private static List<PolygonColliderPath> Copy(List<PolygonColliderPath> paths)
        {
            List<PolygonColliderPath> copy = new(paths.Count);
            foreach (PolygonColliderPath path in paths)
            {
                copy.Add(new PolygonColliderPath(path.points));
            }

            return copy;
        }

        private static bool IsSamePath(List<Vector2> current, List<Vector2> expected)
        {
            int count = CountWithoutClosingPoint(current);
            if (count != CountWithoutClosingPoint(expected))
            {
                return false;
            }

            for (int index = 0; index < count; ++index)
            {
                if (current[index] != expected[index])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsReducedPath(List<Vector2> current, List<Vector2> original)
        {
            int count = CountWithoutClosingPoint(current);
            int matched = 0;
            foreach (Vector2 point in original)
            {
                if (matched < count && current[matched] == point)
                {
                    ++matched;
                }
            }

            return matched == count && (0 < count || original.Count == 0);
        }

        /* Older versions stored the first point again at the end of a path. */
        private static int CountWithoutClosingPoint(List<Vector2> points)
        {
            int count = points.Count;
            return 1 < count && points[0] == points[count - 1] ? count - 1 : count;
        }

        public void Refresh()
        {
            OnValidate();
        }

        private void OnValidate()
        {
            if (_collider == null)
            {
                this.AssignRelationalComponents();
            }

            if (_collider == null)
            {
                return;
            }

#if UNITY_EDITOR
            List<PolygonColliderPath> previousOriginalPaths = _originalPaths;
            List<PolygonColliderPath> previousAppliedPaths = _appliedPaths;
#endif
            List<PolygonColliderPath> originalPaths = FindOriginalPaths() ?? ReadEditedPaths();
            if (!ReferenceEquals(originalPaths, _originalPaths))
            {
                _originalPaths = Copy(originalPaths);
            }

            ApplyOriginalPaths();
            if (!ColliderHasPaths(_appliedPaths))
            {
                _appliedPaths = ReadColliderPaths();
            }

#if UNITY_EDITOR
            _undoCountAtLastRun = UndoCount;
            bool originalsChanged = !ReferenceEquals(previousOriginalPaths, _originalPaths);
            if (originalsChanged)
            {
                if (_earlierResults.Count == EarlierResultLimit)
                {
                    _earlierResults.RemoveAt(0);
                }
                _earlierResults.Add((previousOriginalPaths, previousAppliedPaths));
            }

            bool changed =
                originalsChanged || !ReferenceEquals(previousAppliedPaths, _appliedPaths);
            if (changed || _latestOriginalPaths == null)
            {
                _latestOriginalPaths = Copy(_originalPaths);
                _latestAppliedPaths = Copy(_appliedPaths);
            }

            if (changed && !Application.isPlaying)
            {
                EditorUtility.SetDirty(this);
            }
#endif
        }

        private void ApplyOriginalPaths()
        {
            using PooledResource<List<Vector2>> outputLease = Buffers<Vector2>.List.Get(
                out List<Vector2> output
            );
            using PooledResource<List<Vector2>> currentLease = Buffers<Vector2>.List.Get(
                out List<Vector2> current
            );
            int index = 0;
            foreach (PolygonColliderPath path in _originalPaths)
            {
                List<Vector2> points =
                    0 < tolerance
                        ? LineHelper.SimplifyPrecise(path.points, tolerance, output)
                        : path.points;
                ReadPath(index, current);
                if (!IsSamePath(current, points))
                {
                    _collider.SetPath(index, points);
                }

                ++index;
            }
        }

        /* Null means that the collider was edited after the last run, or that this is the first run. */
        private List<PolygonColliderPath> FindOriginalPaths()
        {
            if (ColliderShowsResult(_originalPaths, _appliedPaths))
            {
                return _originalPaths;
            }

#if UNITY_EDITOR
            if (ColliderShowsResult(_latestOriginalPaths, _latestAppliedPaths))
            {
                return _latestOriginalPaths;
            }

            if (_undoCountAtLastRun != UndoCount)
            {
                for (int index = _earlierResults.Count - 1; 0 <= index; --index)
                {
                    (List<PolygonColliderPath> original, List<PolygonColliderPath> applied) =
                        _earlierResults[index];
                    if (ColliderShowsResult(original, applied))
                    {
                        _earlierResults.RemoveAt(index);
                        return original;
                    }
                }
            }

            /*
                An instance can override this component and still take the collider from its prefab. The
                collider then shows the prefab's result.
            */
            PolygonCollider2DOptimizer source = PrefabUtility.GetCorrespondingObjectFromSource(
                this
            );
            while (source != null)
            {
                if (ColliderShowsResult(source._originalPaths, source._appliedPaths))
                {
                    return source._originalPaths;
                }

                source = PrefabUtility.GetCorrespondingObjectFromSource(source);
            }
#endif

            return null;
        }

        private bool ColliderShowsResult(
            List<PolygonColliderPath> originalPaths,
            List<PolygonColliderPath> appliedPaths
        )
        {
            if (originalPaths == null || originalPaths.Count == 0)
            {
                return false;
            }

            return 0 < appliedPaths.Count
                ? ColliderHasPaths(appliedPaths)
                : ColliderHasReducedPaths(originalPaths);
        }

        private bool ColliderHasPaths(List<PolygonColliderPath> paths)
        {
            if (_collider.pathCount != paths.Count)
            {
                return false;
            }

            using PooledResource<List<Vector2>> currentLease = Buffers<Vector2>.List.Get(
                out List<Vector2> current
            );
            int index = 0;
            foreach (PolygonColliderPath path in paths)
            {
                ReadPath(index++, current);
                if (!IsSamePath(current, path.points))
                {
                    return false;
                }
            }

            return true;
        }

        /*
            Data saved by older versions does not say which tolerance made the collider's paths, so any
            path that only leaves out original points counts as a result.
        */
        private bool ColliderHasReducedPaths(List<PolygonColliderPath> originalPaths)
        {
            if (_collider.pathCount != originalPaths.Count)
            {
                return false;
            }

            using PooledResource<List<Vector2>> currentLease = Buffers<Vector2>.List.Get(
                out List<Vector2> current
            );
            int index = 0;
            foreach (PolygonColliderPath path in originalPaths)
            {
                ReadPath(index++, current);
                if (!IsReducedPath(current, path.points))
                {
                    return false;
                }
            }

            return true;
        }

        /*
            A path that still shows the last result keeps its original. Removing a path moves the later ones down,
            also when another path is added after that.
        */
        private List<PolygonColliderPath> ReadEditedPaths()
        {
            List<PolygonColliderPath> paths = ReadColliderPaths();
            int pathCount = paths.Count;
            int originalCount = _originalPaths.Count;
            bool isSameCount = pathCount == originalCount;
            using PooledArray<bool> isInPlaceLease = SystemArrayPool<bool>.Get(
                originalCount,
                clearArray: true,
                out bool[] isInPlace
            );
            for (int index = 0; isSameCount && index < pathCount; ++index)
            {
                isInPlace[index] = PathShowsResult(paths[index].points, index);
            }

            // Without applied paths, a match is only a guess, which is too weak to look at other positions.
            bool canMove = !isSameCount || 0 < _appliedPaths.Count;
            int next = 0;
            for (int index = 0; index < pathCount; ++index)
            {
                if (isSameCount && isInPlace[index])
                {
                    paths[index] = _originalPaths[index];
                    continue;
                }

                int match = canMove ? next : originalCount;
                while (
                    match < originalCount
                    && (isInPlace[match] || !PathShowsResult(paths[index].points, match))
                )
                {
                    ++match;
                }

                if (match < originalCount)
                {
                    paths[index] = _originalPaths[match];
                    next = match + 1;
                }
            }

            return paths;
        }

        private bool PathShowsResult(List<Vector2> current, int index)
        {
            int appliedCount = _appliedPaths.Count;
            return appliedCount == 0
                ? IsReducedPath(current, _originalPaths[index].points)
                : index < appliedCount && IsSamePath(current, _appliedPaths[index].points);
        }

        private List<PolygonColliderPath> ReadColliderPaths()
        {
            int pathCount = _collider.pathCount;
            List<PolygonColliderPath> paths = new(pathCount);
            for (int index = 0; index < pathCount; ++index)
            {
                PolygonColliderPath path = new();
                ReadPath(index, path.points);
                paths.Add(path);
            }

            return paths;
        }

        private void ReadPath(int index, List<Vector2> points)
        {
            // Unity only documents that it makes a short list longer.
            points.Clear();
            _ = _collider.GetPath(index, points);
        }
    }
}
