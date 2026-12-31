// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Sprites
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using UnityEditor;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>The custom outline and physics shape of a single sprite, in pixels of its file from the center.</summary>
    /// <remarks>
    /// <see cref="TextureImporterSettings"/> holds neither, and the data provider for them is in an optional package.
    /// </remarks>
    internal sealed class SingleSpriteShapes
    {
        private const int MinimumPathLength = 3;
        private const int SideCount = 4;
        private const float EdgeTolerance = 0.01f;
        private const string OutlineProperty = "m_SpriteSheet.m_Outline";
        private const string PhysicsShapeProperty = "m_SpriteSheet.m_PhysicsShape";

        private readonly List<Vector2[]> _outline;
        private readonly List<Vector2[]> _physicsShape;

        private SingleSpriteShapes(List<Vector2[]> outline, List<Vector2[]> physicsShape)
        {
            _outline = outline;
            _physicsShape = physicsShape;
        }

        internal static bool TryRead(TextureImporter importer, out SingleSpriteShapes shapes)
        {
            using SerializedObject serialized = new(importer);
            List<Vector2[]> outline = ReadPaths(serialized.FindProperty(OutlineProperty));
            List<Vector2[]> physicsShape = ReadPaths(serialized.FindProperty(PhysicsShapeProperty));
            if (outline == null || physicsShape == null)
            {
                shapes = null;
                return false;
            }

            shapes = new SingleSpriteShapes(outline, physicsShape);
            return true;
        }

        /// <summary>Cuts a closed path at the edge of a rectangle around the origin.</summary>
        internal static Vector2[] CutAtEdge(IReadOnlyList<Vector2> path, Vector2 halfSize)
        {
            using PooledResource<List<Vector2>> currentLease = Buffers<Vector2>.List.Get(
                out List<Vector2> current
            );
            using PooledResource<List<Vector2>> nextLease = Buffers<Vector2>.List.Get(
                out List<Vector2> next
            );
            current.AddRange(path);
            for (int side = 0; side < SideCount; ++side)
            {
                int axis = side & 1;
                float edge = side < 2 ? halfSize[axis] : -halfSize[axis];
                float direction = side < 2 ? 1f : -1f;
                int count = current.Count;
                for (int i = 0; i < count; ++i)
                {
                    Vector2 from = current[i];
                    Vector2 to = current[(i + 1) % count];
                    float fromDepth = (edge - from[axis]) * direction;
                    float toDepth = (edge - to[axis]) * direction;
                    if (0f <= fromDepth)
                    {
                        next.Add(from);
                    }
                    if ((fromDepth < 0f && 0f < toDepth) || (0f < fromDepth && toDepth < 0f))
                    {
                        Vector2 crossing = Vector2.LerpUnclamped(
                            from,
                            to,
                            fromDepth / (fromDepth - toDepth)
                        );
                        crossing[axis] = edge;
                        next.Add(crossing);
                    }
                }
                (current, next) = (next, current);
                next.Clear();
            }
            return current.ToArray();
        }

        private static void TranslatePaths(List<Vector2[]> paths, Vector2 offset)
        {
            foreach (Vector2[] path in paths)
            {
                int length = path.Length;
                for (int i = 0; i < length; ++i)
                {
                    path[i] += offset;
                }
            }
        }

        private static bool Fit(
            List<Vector2[]> paths,
            Vector2 scale,
            Vector2 movement,
            Vector2 halfSize,
            List<Vector2[]> fitted
        )
        {
            using PooledResource<List<Vector2>> movedLease = Buffers<Vector2>.List.Get(
                out List<Vector2> moved
            );
            bool wasCut = false;
            foreach (Vector2[] path in paths)
            {
                foreach (Vector2 pathPoint in path)
                {
                    Vector2 point = Vector2.Scale(pathPoint, scale) + movement;
                    moved.Add(point);
                    wasCut =
                        wasCut
                        || halfSize.x + EdgeTolerance < Mathf.Abs(point.x)
                        || halfSize.y + EdgeTolerance < Mathf.Abs(point.y);
                }

                Vector2[] inside = CutAtEdge(moved, halfSize);
                if (MinimumPathLength <= inside.Length)
                {
                    fitted.Add(inside);
                }
                moved.Clear();
            }

            return wasCut;
        }

        private static List<Vector2[]> ReadPaths(SerializedProperty property)
        {
            if (property is not { isArray: true })
            {
                return null;
            }

            List<Vector2[]> paths = new();
            int pathCount = property.arraySize;
            for (int i = 0; i < pathCount; ++i)
            {
                SerializedProperty pathProperty = property.GetArrayElementAtIndex(i);
                int pointCount = pathProperty.arraySize;
                Vector2[] path = new Vector2[pointCount];
                for (int j = 0; j < pointCount; ++j)
                {
                    path[j] = pathProperty.GetArrayElementAtIndex(j).vector2Value;
                }
                paths.Add(path);
            }
            return paths;
        }

        private static void WritePaths(SerializedProperty property, List<Vector2[]> paths)
        {
            int pathCount = paths.Count;
            property.arraySize = pathCount;
            for (int i = 0; i < pathCount; ++i)
            {
                Vector2[] path = paths[i];
                int pointCount = path.Length;
                SerializedProperty pathProperty = property.GetArrayElementAtIndex(i);
                pathProperty.arraySize = pointCount;
                for (int j = 0; j < pointCount; ++j)
                {
                    pathProperty.GetArrayElementAtIndex(j).vector2Value = path[j];
                }
            }
        }

        /// <summary>Moves all path points with the origin of a larger canvas, without cutting them.</summary>
        internal void Translate(TextureImporter importer, Vector2 offset)
        {
            if (_outline.Count == 0 && _physicsShape.Count == 0)
            {
                return;
            }

            using SerializedObject serialized = new(importer);
            TranslatePaths(_outline, offset);
            TranslatePaths(_physicsShape, offset);
            WritePaths(serialized.FindProperty(OutlineProperty), _outline);
            WritePaths(serialized.FindProperty(PhysicsShapeProperty), _physicsShape);
            _ = serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Writes the shapes that exist to another importer, cut at the edge of the new image. Unity may not
        /// keep points outside it.
        /// </summary>
        /// <param name="importer">The importer of the new image.</param>
        /// <param name="scale">Pixels of the new image for each pixel of the source file.</param>
        /// <param name="movement">Added to each scaled point, in pixels of the new image.</param>
        /// <param name="imageSize">The size of the new image in pixels.</param>
        /// <returns>What the edge did to the physics shape, or null when all of it fits.</returns>
        internal string WriteTo(
            TextureImporter importer,
            Vector2 scale,
            Vector2 movement,
            Vector2 imageSize
        )
        {
            if (_outline.Count == 0 && _physicsShape.Count == 0)
            {
                return null;
            }

            using SerializedObject serialized = new(importer);
            Vector2 halfSize = imageSize * 0.5f;
            string physicsShapeLoss = null;
            using PooledResource<List<Vector2[]>> fittedLease = Buffers<Vector2[]>.List.Get(
                out List<Vector2[]> fitted
            );
            if (0 < _outline.Count)
            {
                _ = Fit(_outline, scale, movement, halfSize, fitted);
                WritePaths(serialized.FindProperty(OutlineProperty), fitted);
                fitted.Clear();
            }
            if (0 < _physicsShape.Count)
            {
                bool wasCut = Fit(_physicsShape, scale, movement, halfSize, fitted);
                if (fitted.Count == 0)
                {
                    physicsShapeLoss =
                        "is completely outside the crop and was removed, so Unity uses its default shape";
                }
                else if (wasCut)
                {
                    physicsShapeLoss = "reached outside the crop and was cut at its edge";
                }
                WritePaths(serialized.FindProperty(PhysicsShapeProperty), fitted);
            }
            _ = serialized.ApplyModifiedPropertiesWithoutUndo();
            return physicsShapeLoss;
        }
    }
#endif
}
