// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using UnityEngine;
    using Utils;

    /// <summary>
    /// Immutable octree for efficient 3D spatial queries.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// OctTree3D<Vector3>.Entry[] entries = points.Select(p => new OctTree3D<Vector3>.Entry(p, p)).ToArray();
    /// OctTree3D<Vector3> tree = OctTree3D<Vector3>.Build(entries);
    /// List<Vector3> hits = new List<Vector3>();
    /// tree.GetElementsInBounds(searchBounds, hits);
    /// ]]></code>
    /// </example>
    /// <typeparam name="T">Element type contained in the tree.</typeparam>
    /// <remarks>
    /// <para>Non-finite positions are excluded from the index. The original <c>elements</c> snapshot and source insertion identities are retained.</para>
    /// <para>Pros: Good all-around performance for 3D point queries, range queries, and approximate nearest neighbor searches.</para>
    /// <para>Cons: Immutable structure by design; rebuild when positions change frequently.</para>
    /// <para>Semantics: OctTree3D uses octant subdivision and inclusive half-open containment checks with internal
    /// fast-paths when nodes are fully contained. These choices can lead to different results from KdTree3D for points
    /// on boundaries or when numeric precision interacts with minimum node-size adjustments. See docs/features/spatial/spatial-tree-semantics.md.</para>
    /// <para><b>A null destination throws <see cref="System.ArgumentNullException"/>.</b> That is a
    /// bug in the calling code rather than data the caller was handed, and the alternative is a bare
    /// <see cref="System.NullReferenceException"/> raised from inside the traversal, naming nothing.
    /// Do not "fix" it into a silent return.</para>
    /// </remarks>
    [Serializable]
    public sealed class OctTree3D<T> : ISpatialTree3D<T>
    {
        public const int DefaultBucketSize = 12;

        private const float MinimumNodeSize = 0.001f;
        private const int NumChildren = 8;

        /// <summary>Gets the overall bounding box of the indexed points.</summary>
        /// <remarks>Bounds conservatively enclose finite entries. Float size or edges can be infinite
        /// when the enclosing span is not representable; queries still test the stored geometry.</remarks>
        public Bounds Boundary => _boundary;

        public readonly ImmutableArray<T> elements;

        private readonly BoundingBox3D _bounds;
        private readonly Bounds _boundary;
        private readonly Entry[] _entries;
        private readonly int[] _indices;
        private readonly OctTreeNode _head;

        /// <summary>
        /// Builds an oct tree from elements using a transformer to extract 3D positions.
        /// </summary>
        /// <param name="points">Source elements.</param>
        /// <param name="elementTransformer">Maps elements to positions; non-finite positions are excluded from the index.</param>
        /// <param name="boundary">Optional precomputed bounds. If null, or if it cannot describe a
        /// region because an edge is NaN or its max sits below its min, bounds are computed from
        /// the points.</param>
        /// <param name="bucketSize">Max elements in a leaf before subdividing. Minimum 1.</param>
        /// <exception cref="ArgumentNullException">Thrown when points or elementTransformer are null.</exception>
        public OctTree3D(
            IEnumerable<T> points,
            Func<T, Vector3> elementTransformer,
            Bounds? boundary = null,
            int bucketSize = DefaultBucketSize
        )
        {
            if (elementTransformer is null)
            {
                throw new ArgumentNullException(nameof(elementTransformer));
            }

            elements = points?.ToImmutableArray()
                ?? throw new ArgumentNullException(nameof(points));

            int elementCount = elements.Length;
            _entries = elementCount == 0 ? Array.Empty<Entry>() : new Entry[elementCount];
            _indices = elementCount == 0 ? Array.Empty<int>() : new int[elementCount];

            // Invalid supplied bounds fall back to finite point extents.
            bool hasUsableBoundary =
                boundary.HasValue && !SpatialQueryMath.IsInvalidQueryBounds(boundary.Value);
            BoundingBox3D bounds = hasUsableBoundary
                ? BoundingBox3D.FromClosedBounds(boundary.Value)
                : BoundingBox3D.Empty;
            bool anyPoints = hasUsableBoundary;

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            float maxZ = float.NegativeInfinity;
            int indexedCount = 0;

            for (int i = 0; i < elementCount; ++i)
            {
                T element = elements[i];
                Vector3 position = elementTransformer(element);
                _entries[i] = new Entry(element, position);
                if (!SpatialQueryMath.IsFinite(position))
                {
                    continue;
                }
                if (position.x < minX)
                {
                    minX = position.x;
                }

                if (position.y < minY)
                {
                    minY = position.y;
                }

                if (position.z < minZ)
                {
                    minZ = position.z;
                }

                if (maxX < position.x)
                {
                    maxX = position.x;
                }

                if (maxY < position.y)
                {
                    maxY = position.y;
                }

                if (maxZ < position.z)
                {
                    maxZ = position.z;
                }

                if (anyPoints)
                {
                    bounds = bounds.ExpandToInclude(position);
                }
                else
                {
                    bounds = BoundingBox3D.FromPoint(position);
                    anyPoints = true;
                }

                _indices[indexedCount++] = i;
            }

            elementCount = indexedCount;
            if (anyPoints)
            {
                bounds = bounds.EnsureMinimumSize(0.001f);
            }

            _bounds = bounds;

            if (elementCount == 0)
            {
                _boundary = new Bounds();
            }
            else
            {
                Vector3 closedMin = new(minX, minY, minZ);
                Vector3 closedMax = new(maxX, maxY, maxZ);
                _boundary = SpatialQueryMath.CreateConservativeBounds(closedMin, closedMax);
            }

            if (elementCount == 0)
            {
                _head = OctTreeNode.CreateLeaf(_bounds, 0, 0, new Bounds());
                return;
            }

            bucketSize = Math.Max(1, bucketSize);
            // Runtime-sized rents use SystemArrayPool to avoid a permanent pool bucket per distinct size.
            using PooledArray<int> scratchLease = SystemArrayPool<int>.Get(
                elementCount,
                clearArray: false,
                out int[] scratch
            );
            _head = BuildNode(_bounds, 0, elementCount, bucketSize, scratch);
        }

        private static void EnsureMinimumUnityBounds(ref Bounds bounds)
        {
            bounds = SpatialQueryMath.CreateConservativeBounds(
                bounds.min,
                bounds.max,
                MinimumNodeSize
            );
        }

        /// <summary>
        /// Finds all elements within distance <paramref name="range"/> of <paramref name="position"/>.
        /// </summary>
        /// <param name="position">Query center. A non-finite center returns no results.</param>
        /// <param name="range">Query radius. Zero returns only exact matches; a negative or NaN
        /// radius returns nothing.</param>
        /// <param name="elementsInRange">Destination list, cleared exactly once before use.</param>
        /// <param name="minimumRange">Optional inner exclusion radius.</param>
        /// <returns>The destination list, for chaining. Results are a multiset.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="elementsInRange"/> is null.</exception>
        public List<T> GetElementsInRange(
            Vector3 position,
            float range,
            List<T> elementsInRange,
            float minimumRange = 0
        )
        {
            if (elementsInRange == null)
            {
                throw new ArgumentNullException(nameof(elementsInRange));
            }

            elementsInRange.Clear();

            if (
                float.IsNaN(range)
                || range < 0f
                || _head._count <= 0
                || !SpatialQueryMath.IsFinite(position)
            )
            {
                return elementsInRange;
            }

            Sphere querySphere = new(position, range);
            BoundingBox3D queryBounds = BoundingBox3D.FromClosedBoundsInclusiveMax(
                new Bounds(position, new Vector3(range * 2f, range * 2f, range * 2f))
            );

            if (!queryBounds.Intersects(_bounds))
            {
                return elementsInRange;
            }

            using PooledResource<Stack<OctTreeNode>> nodesToVisitResource =
                Buffers<OctTreeNode>.Stack.Get(out Stack<OctTreeNode> nodesToVisit);
            nodesToVisit.Push(_head);

            Entry[] entries = _entries;
            int[] indices = _indices;
            float rangeSquared = range * range;
            bool hasMinimumRange = 0f < minimumRange;
            float minimumRangeSquared = minimumRange * minimumRange;
            Sphere minimumSphere = hasMinimumRange ? new Sphere(position, minimumRange) : default;
            bool exactComparison =
                SpatialQueryMath.NeedsDoublePrecision(range)
                || (hasMinimumRange && SpatialQueryMath.NeedsDoublePrecision(minimumRange));
            double exactRangeSquared = (double)range * range;
            double exactMinimumRangeSquared = (double)minimumRange * minimumRange;

            while (nodesToVisit.TryPop(out OctTreeNode currentNode))
            {
                if (currentNode is null || currentNode._count <= 0)
                {
                    continue;
                }

                if (!queryBounds.Intersects(currentNode.boundary))
                {
                    continue;
                }

                // Large radii overflow the float-based containment shortcut; compare individual distances in double.
                bool nodeFullyContained =
                    !exactComparison && querySphere.Overlaps(currentNode.boundary);

                if (currentNode.isTerminal || nodeFullyContained)
                {
                    int start = currentNode._startIndex;
                    int end = start + currentNode._count;

                    if (nodeFullyContained)
                    {
                        if (!hasMinimumRange)
                        {
                            for (int i = start; i < end; ++i)
                            {
                                Entry entry = entries[indices[i]];
                                if (!SpatialQueryMath.IsNaN(entry.position))
                                {
                                    elementsInRange.Add(entry.value);
                                }
                            }
                        }
                        else
                        {
                            bool nodeFullyOutsideMinimum = !minimumSphere.Intersects(
                                currentNode.boundary
                            );
                            if (nodeFullyOutsideMinimum)
                            {
                                for (int i = start; i < end; ++i)
                                {
                                    Entry entry = entries[indices[i]];
                                    if (!SpatialQueryMath.IsNaN(entry.position))
                                    {
                                        elementsInRange.Add(entry.value);
                                    }
                                }
                            }
                            else
                            {
                                for (int i = start; i < end; ++i)
                                {
                                    Entry entry = entries[indices[i]];
                                    float squareDistance = (entry.position - position).sqrMagnitude;
                                    if (minimumRangeSquared < squareDistance)
                                    {
                                        elementsInRange.Add(entry.value);
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        for (int i = start; i < end; ++i)
                        {
                            Entry entry = entries[indices[i]];
                            if (exactComparison)
                            {
                                double exactDistance = SpatialQueryMath.DistanceSquared(
                                    entry.position,
                                    position
                                );
                                if (!(exactDistance <= exactRangeSquared))
                                {
                                    continue;
                                }

                                if (hasMinimumRange && exactDistance <= exactMinimumRangeSquared)
                                {
                                    continue;
                                }

                                elementsInRange.Add(entry.value);
                                continue;
                            }

                            float squareDistance = (entry.position - position).sqrMagnitude;
                            if (!(squareDistance <= rangeSquared))
                            {
                                continue;
                            }

                            if (hasMinimumRange && squareDistance <= minimumRangeSquared)
                            {
                                continue;
                            }

                            elementsInRange.Add(entry.value);
                        }
                    }

                    continue;
                }

                OctTreeNode[] childNodes = currentNode._children;
                foreach (OctTreeNode child in childNodes)
                {
                    if (child is null || child._count <= 0)
                    {
                        continue;
                    }

                    if (queryBounds.Intersects(child.boundary))
                    {
                        nodesToVisit.Push(child);
                    }
                }
            }

            return elementsInRange;
        }

        /// <summary>
        /// Finds all elements whose positions lie within the specified bounds.
        /// </summary>
        /// <param name="queryBounds">Axis-aligned query bounds, max face inclusive. A box with a
        /// NaN edge returns nothing.</param>
        /// <param name="elementsInBounds">Destination list, cleared exactly once before use.</param>
        /// <returns>The destination list, for chaining. Results are a multiset.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="elementsInBounds"/> is null.</exception>
        public List<T> GetElementsInBounds(Bounds queryBounds, List<T> elementsInBounds)
        {
            return GetElementsInBoundsInternal(queryBounds, elementsInBounds, logger: null);
        }

        internal List<T> GetElementsInBoundsWithDiagnostics(
            Bounds queryBounds,
            List<T> elementsInBounds,
            IOctTreeBoundsQueryLogger logger
        )
        {
            if (logger is null)
            {
                throw new ArgumentNullException(nameof(logger));
            }

            return GetElementsInBoundsInternal(queryBounds, elementsInBounds, logger);
        }

        private OctTreeNode BuildNode(
            BoundingBox3D boundary,
            int startIndex,
            int count,
            int bucketSize,
            int[] scratch
        )
        {
            if (count <= 0)
            {
                return OctTreeNode.CreateLeaf(boundary, startIndex, 0, new Bounds());
            }

            if (count <= bucketSize)
            {
                Bounds leafUnity = CalculateUnityBounds(startIndex, count);
                return OctTreeNode.CreateLeaf(boundary, startIndex, count, leafUnity);
            }

            Vector3 boundaryCenter = SpatialQueryMath.Midpoint(
                boundary.min,
                Vector3.Min(
                    boundary.max,
                    new Vector3(float.MaxValue, float.MaxValue, float.MaxValue)
                )
            );
            if (!SpatialQueryMath.IsFinite(boundaryCenter))
            {
                Bounds unsplittableUnity = CalculateUnityBounds(startIndex, count);
                return OctTreeNode.CreateLeaf(boundary, startIndex, count, unsplittableUnity);
            }

            Span<int> counts = stackalloc int[NumChildren];
            Span<int> starts = stackalloc int[NumChildren];
            Span<int> next = stackalloc int[NumChildren];

            Span<int> source = _indices.AsSpan(startIndex, count);
            Span<int> temp = scratch.AsSpan(0, count);

            Vector3 boundaryMin = boundary.min;
            Vector3 boundaryMax = boundary.max;
            float centerX = boundaryCenter.x;
            float centerY = boundaryCenter.y;
            float centerZ = boundaryCenter.z;

            Entry[] entries = _entries;
            foreach (int entryIndex in source)
            {
                Vector3 position = entries[entryIndex].position;
                bool east = centerX <= position.x;
                bool north = centerY <= position.y;
                bool up = centerZ <= position.z;
                int octant = (up ? 4 : 0) | (east ? 2 : 0) | (north ? 1 : 0);
                ++counts[octant];
            }

            int maxChildCount = 0;
            int running = 0;
            for (int q = 0; q < NumChildren; ++q)
            {
                starts[q] = running;
                next[q] = running;
                running += counts[q];
                if (maxChildCount < counts[q])
                {
                    maxChildCount = counts[q];
                }
            }

            if (maxChildCount == count)
            {
                Bounds degenerateUnity = CalculateUnityBounds(startIndex, count);
                return OctTreeNode.CreateLeaf(boundary, startIndex, count, degenerateUnity);
            }

            foreach (int entryIndex in source)
            {
                Vector3 position = entries[entryIndex].position;
                bool east = centerX <= position.x;
                bool north = centerY <= position.y;
                bool up = centerZ <= position.z;
                int octant = (up ? 4 : 0) | (east ? 2 : 0) | (north ? 1 : 0);
                int destination = next[octant]++;
                temp[destination] = entryIndex;
            }

            temp.CopyTo(source);

            float minX = boundaryMin.x;
            float minY = boundaryMin.y;
            float minZ = boundaryMin.z;
            float maxX = boundaryMax.x;
            float maxY = boundaryMax.y;
            float maxZ = boundaryMax.z;

            Span<BoundingBox3D> octants = stackalloc BoundingBox3D[NumChildren];

            octants[0] = new BoundingBox3D(
                new Vector3(minX, minY, minZ),
                new Vector3(centerX, centerY, centerZ)
            );
            octants[2] = new BoundingBox3D(
                new Vector3(centerX, minY, minZ),
                new Vector3(maxX, centerY, centerZ)
            );
            octants[1] = new BoundingBox3D(
                new Vector3(minX, centerY, minZ),
                new Vector3(centerX, maxY, centerZ)
            );
            octants[3] = new BoundingBox3D(
                new Vector3(centerX, centerY, minZ),
                new Vector3(maxX, maxY, centerZ)
            );

            octants[4] = new BoundingBox3D(
                new Vector3(minX, minY, centerZ),
                new Vector3(centerX, centerY, maxZ)
            );
            octants[6] = new BoundingBox3D(
                new Vector3(centerX, minY, centerZ),
                new Vector3(maxX, centerY, maxZ)
            );
            octants[5] = new BoundingBox3D(
                new Vector3(minX, centerY, centerZ),
                new Vector3(centerX, maxY, maxZ)
            );
            octants[7] = new BoundingBox3D(
                new Vector3(centerX, centerY, centerZ),
                new Vector3(maxX, maxY, maxZ)
            );

            OctTreeNode[] children = new OctTreeNode[NumChildren];
            for (int q = 0; q < NumChildren; ++q)
            {
                int childCount = counts[q];
                if (childCount <= 0)
                {
                    continue;
                }

                int childStart = startIndex + starts[q];
                children[q] = BuildNode(octants[q], childStart, childCount, bucketSize, scratch);
            }

            Bounds nodeUnity = default;
            bool initialized = false;
            for (int q = 0; q < NumChildren; ++q)
            {
                OctTreeNode child = children[q];
                if (child is null || child._count <= 0)
                {
                    continue;
                }
                if (!initialized)
                {
                    nodeUnity = child.unityBoundary;
                    initialized = true;
                }
                else
                {
                    nodeUnity = SpatialQueryMath.Union(nodeUnity, child.unityBoundary);
                }
            }
            EnsureMinimumUnityBounds(ref nodeUnity);
            return OctTreeNode.CreateInternal(boundary, children, startIndex, count, nodeUnity);
        }

        private List<T> GetElementsInBoundsInternal(
            Bounds queryBounds,
            List<T> elementsInBounds,
            IOctTreeBoundsQueryLogger logger
        )
        {
            if (elementsInBounds == null)
            {
                throw new ArgumentNullException(nameof(elementsInBounds));
            }

            elementsInBounds.Clear();
            if (SpatialQueryMath.IsInvalidQueryBounds(queryBounds))
            {
                logger?.OnQueryInitialized(queryBounds, BoundingBox3D.Empty, _bounds);
                logger?.OnRootPruned();
                return elementsInBounds;
            }

            if (_head._count <= 0)
            {
                logger?.OnQueryInitialized(queryBounds, BoundingBox3D.Empty, _bounds);
                logger?.OnRootPruned();
                return elementsInBounds;
            }

            // Inclusive maxima keep boundary points eligible, matching KDTree queries.
            BoundingBox3D queryHalfOpen = BoundingBox3D.FromClosedBoundsInclusiveMax(queryBounds);
            logger?.OnQueryInitialized(queryBounds, queryHalfOpen, _bounds);
            // Heavy closed-bounds asserts are optional to keep performance tests lightweight.
#if UNITY_ASSERTIONS && ENABLE_SPATIAL_DIAGNOSTICS
            Bounds closedQuery = queryBounds;
#endif
            bool rootIntersects = queryHalfOpen.Intersects(_bounds);
#if UNITY_ASSERTIONS && ENABLE_SPATIAL_DIAGNOSTICS
            bool closedRootIntersects = ClosedIntersects(closedQuery, _bounds);
            UnityEngine.Assertions.Assert.AreEqual(
                closedRootIntersects,
                rootIntersects,
                "[OctTree3D] Root intersection semantics mismatch between half-open and closed bounds."
            );
#endif
            if (!rootIntersects)
            {
                logger?.OnRootPruned();
                return elementsInBounds;
            }

            using PooledResource<Stack<OctTreeNode>> stackResource = Buffers<OctTreeNode>.Stack.Get(
                out Stack<OctTreeNode> nodesToVisit
            );
            nodesToVisit.Push(_head);

            Entry[] entries = _entries;
            int[] indices = _indices;

            while (nodesToVisit.TryPop(out OctTreeNode currentNode))
            {
                if (currentNode is null || currentNode._count <= 0)
                {
                    logger?.OnChildPruned(
                        currentNode?.boundary ?? BoundingBox3D.Empty,
                        NodePruneReason.EmptyOrNullChild
                    );
                    continue;
                }

                bool nodeFullyContained = queryHalfOpen.Contains(currentNode.boundary);
#if UNITY_ASSERTIONS && ENABLE_SPATIAL_DIAGNOSTICS
                bool closedNodeContained = ClosedContains(closedQuery, currentNode.boundary);
                UnityEngine.Assertions.Assert.AreEqual(
                    closedNodeContained,
                    nodeFullyContained,
                    "[OctTree3D] Node containment semantics mismatch between half-open and closed bounds."
                );
#endif
                BoundsQueryNodeTrace trace = new(
                    currentNode.boundary,
                    currentNode.unityBoundary,
                    currentNode._count,
                    currentNode.isTerminal,
                    nodeFullyContained
                );
                logger?.OnNodeVisited(trace);

                if (nodeFullyContained)
                {
                    // Leaf shortcuts require closed containment; per-point tests handle all other cases.
                    if (currentNode.isTerminal)
                    {
                        Bounds u = currentNode.unityBoundary;

                        if (queryHalfOpen.Contains(u.min) && queryHalfOpen.Contains(u.max))
                        {
                            int start = currentNode._startIndex;
                            int end = start + currentNode._count;
                            for (int i = start; i < end; ++i)
                            {
                                elementsInBounds.Add(entries[indices[i]].value);
                            }
                            logger?.OnBulkAppend(
                                trace,
                                currentNode._count,
                                viaClosedContainment: true
                            );
                            continue;
                        }
                    }
                    else
                    {
                        int start = currentNode._startIndex;
                        int end = start + currentNode._count;
                        for (int i = start; i < end; ++i)
                        {
                            elementsInBounds.Add(entries[indices[i]].value);
                        }
                        logger?.OnBulkAppend(
                            trace,
                            currentNode._count,
                            viaClosedContainment: false
                        );
                        continue;
                    }
                }

                if (currentNode.isTerminal)
                {
                    int start = currentNode._startIndex;
                    int end = start + currentNode._count;
                    for (int i = start; i < end; ++i)
                    {
                        Entry entry = entries[indices[i]];

                        bool contains = queryHalfOpen.Contains(entry.position);
#if UNITY_ASSERTIONS && ENABLE_SPATIAL_DIAGNOSTICS
                        bool closedContains = queryBounds.Contains(entry.position);
                        UnityEngine.Assertions.Assert.AreEqual(
                            closedContains,
                            contains,
                            "[OctTree3D] Point inclusion mismatch between half-open and closed bounds."
                        );
#endif
                        logger?.OnPointEvaluated(entry.position, contains, trace);
                        if (contains)
                        {
                            elementsInBounds.Add(entry.value);
                        }
                    }

                    continue;
                }

                OctTreeNode[] childNodes = currentNode._children;
                foreach (OctTreeNode child in childNodes)
                {
                    if (child is null || child._count <= 0)
                    {
                        logger?.OnChildPruned(
                            child?.boundary ?? BoundingBox3D.Empty,
                            NodePruneReason.EmptyOrNullChild
                        );
                        continue;
                    }

                    bool childIntersects = queryHalfOpen.Intersects(child.boundary);
#if UNITY_ASSERTIONS && ENABLE_SPATIAL_DIAGNOSTICS
                    bool closedChildIntersects = ClosedIntersects(closedQuery, child.boundary);
                    UnityEngine.Assertions.Assert.AreEqual(
                        closedChildIntersects,
                        childIntersects,
                        "[OctTree3D] Child traversal semantics mismatch between half-open and closed bounds."
                    );
#endif
                    if (childIntersects)
                    {
                        nodesToVisit.Push(child);
                    }
                    else
                    {
                        logger?.OnChildPruned(child.boundary, NodePruneReason.NoIntersection);
                    }
                }
            }

            return elementsInBounds;
        }

        private Bounds CalculateUnityBounds(int startIndex, int count)
        {
            if (count <= 0)
            {
                return new Bounds();
            }

            Entry[] entries = _entries;
            int[] indices = _indices;
            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            float maxZ = float.NegativeInfinity;

            int end = startIndex + count;
            for (int i = startIndex; i < end; ++i)
            {
                Vector3 p = entries[indices[i]].position;
                if (p.x < minX)
                {
                    minX = p.x;
                }

                if (p.y < minY)
                {
                    minY = p.y;
                }

                if (p.z < minZ)
                {
                    minZ = p.z;
                }

                if (maxX < p.x)
                {
                    maxX = p.x;
                }

                if (maxY < p.y)
                {
                    maxY = p.y;
                }

                if (maxZ < p.z)
                {
                    maxZ = p.z;
                }
            }

            Vector3 min = new(minX, minY, minZ);
            Vector3 max = new(maxX, maxY, maxZ);
            Bounds b = SpatialQueryMath.CreateConservativeBounds(min, max, MinimumNodeSize);
            EnsureMinimumUnityBounds(ref b);
            return b;
        }

#if UNITY_ASSERTIONS && ENABLE_SPATIAL_DIAGNOSTICS
        private static Vector3 ComputeClosedMax(Vector3 min, Vector3 exclusiveMax)
        {
            float closedX = PrevFloat(exclusiveMax.x);
            float closedY = PrevFloat(exclusiveMax.y);
            float closedZ = PrevFloat(exclusiveMax.z);

            if (closedX < min.x)
            {
                closedX = min.x;
            }
            if (closedY < min.y)
            {
                closedY = min.y;
            }
            if (closedZ < min.z)
            {
                closedZ = min.z;
            }

            return new Vector3(closedX, closedY, closedZ);
        }

        private static bool ClosedContains(Bounds container, BoundingBox3D contents)
        {
            Vector3 contentMin = contents.min;
            Vector3 contentMax = ComputeClosedMax(contentMin, contents.max);
            Vector3 containerMin = container.min;
            Vector3 containerMax = container.max;
            return containerMin.x <= contentMin.x
                && containerMin.y <= contentMin.y
                && containerMin.z <= contentMin.z
                && contentMax.x <= containerMax.x
                && contentMax.y <= containerMax.y
                && contentMax.z <= containerMax.z;
        }

        private static bool ClosedIntersects(Bounds closedQuery, BoundingBox3D nodeBoundary)
        {
            Vector3 nodeMin = nodeBoundary.min;
            Vector3 nodeMax = ComputeClosedMax(nodeMin, nodeBoundary.max);
            Vector3 queryMin = closedQuery.min;
            Vector3 queryMax = closedQuery.max;
            return queryMin.x <= nodeMax.x
                && nodeMin.x <= queryMax.x
                && queryMin.y <= nodeMax.y
                && nodeMin.y <= queryMax.y
                && queryMin.z <= nodeMax.z
                && nodeMin.z <= queryMax.z;
        }
#endif

        private static float PrevFloat(float value)
        {
            if (float.IsPositiveInfinity(value))
            {
                return float.MaxValue;
            }
            if (float.IsNaN(value) || float.IsNegativeInfinity(value))
            {
                return value;
            }

            if (value == float.MinValue)
            {
                return value;
            }

            if (value == 0f)
            {
                return -float.Epsilon;
            }

            int bits = BitConverter.SingleToInt32Bits(value);
            bits = 0f < value ? bits - 1 : bits + 1;
            return BitConverter.Int32BitsToSingle(bits);
        }

        /// <summary>
        /// Returns an approximate set of the nearest <paramref name="count"/> neighbors to <paramref name="position"/>.
        /// </summary>
        /// <param name="position">Query center. A non-finite center returns no results.</param>
        /// <param name="count">How many neighbors with non-NaN distances to return. Zero or fewer returns nothing.</param>
        /// <param name="nearestNeighbors">Destination list, cleared exactly once before use.</param>
        /// <returns>The destination list, for chaining.</returns>
        /// <remarks>
        /// <para>Returns exactly <c>min(count, eligibleElementCount)</c> entries, excluding NaN distances.
        /// Equal-valued elements stay
        /// distinct: identity is the element's insertion index, not its value. What comes back is
        /// ordered by ascending distance and then by ascending insertion index.</para>
        /// <para><b>Which</b> equidistant elements come back is a separate question, and it is not
        /// specified. This tree admits a candidate only when it is strictly closer than the current
        /// worst, so among equidistant elements the one the traversal reaches first wins. The
        /// collect-then-sort trees (<see cref="KdTree3D{T}"/>) resolve the same tie the other way,
        /// by lowest insertion index among whatever the descent visited.</para>
        /// <para><b>Cost:</b> a best-first descent, keyed on each node's distance to
        /// <paramref name="position"/>, that stops once <paramref name="count"/> candidates are held
        /// and the nearest unexpanded node is no closer than the worst of them. That makes the
        /// answer exact for the elements it indexes, and it makes a <paramref name="count"/> near
        /// the element count visit every leaf.</para>
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="nearestNeighbors"/> is null.</exception>
        public List<T> GetApproximateNearestNeighbors(
            Vector3 position,
            int count,
            List<T> nearestNeighbors
        )
        {
            if (nearestNeighbors == null)
            {
                throw new ArgumentNullException(nameof(nearestNeighbors));
            }

            nearestNeighbors.Clear();

            if (count <= 0 || _head._count == 0 || !SpatialQueryMath.IsFinite(position))
            {
                return nearestNeighbors;
            }

            Entry[] entries = _entries;
            int[] indices = _indices;

            using PooledResource<List<NodeDistance>> nodeHeapResource =
                Buffers<NodeDistance>.List.Get(out List<NodeDistance> nodeHeap);
            PushNode(nodeHeap, _head, position);

            using PooledResource<List<EntryDistance>> bestNeighborResource =
                Buffers<EntryDistance>.List.Get(out List<EntryDistance> bestNeighbors);

            double currentWorstDistanceSquared = float.PositiveInfinity;

            while (0 < nodeHeap.Count)
            {
                NodeDistance best = PopNode(nodeHeap);

                if (
                    count <= bestNeighbors.Count
                    && currentWorstDistanceSquared <= best._distanceSquared
                )
                {
                    break;
                }

                OctTreeNode currentNode = best._node;

                if (!currentNode.isTerminal)
                {
                    OctTreeNode[] childNodes = currentNode._children;
                    foreach (OctTreeNode child in childNodes)
                    {
                        if (child is not null && 0 < child._count)
                        {
                            PushNode(nodeHeap, child, position);
                        }
                    }

                    continue;
                }

                int startIndex = currentNode._startIndex;
                int endIndex = startIndex + currentNode._count;
                for (int i = startIndex; i < endIndex; ++i)
                {
                    int elementIndex = indices[i];
                    Entry entry = entries[elementIndex];
                    double distanceSquared = SpatialQueryMath.DistanceSquared(
                        entry.position,
                        position
                    );
                    if (!(0f <= distanceSquared))
                    {
                        continue;
                    }

                    if (bestNeighbors.Count < count)
                    {
                        bestNeighbors.Add(new EntryDistance(elementIndex, distanceSquared));
                        if (bestNeighbors.Count == count)
                        {
                            currentWorstDistanceSquared = FindWorstDistanceSquared(bestNeighbors);
                        }
                        continue;
                    }

                    if (currentWorstDistanceSquared <= distanceSquared)
                    {
                        continue;
                    }

                    ReplaceWorstNeighbor(bestNeighbors, elementIndex, distanceSquared);
                    currentWorstDistanceSquared = FindWorstDistanceSquared(bestNeighbors);
                }
            }

            if (1 < bestNeighbors.Count)
            {
                bestNeighbors.Sort(EntryDistanceComparer.Instance);
            }

            int resultCount = Math.Min(count, bestNeighbors.Count);
            for (int i = 0; i < resultCount; ++i)
            {
                nearestNeighbors.Add(entries[bestNeighbors[i].index].value);
            }

            return nearestNeighbors;

            static void PushNode(List<NodeDistance> heap, OctTreeNode node, Vector3 point)
            {
                NodeDistance entry = new(
                    node,
                    SpatialQueryMath.DistanceSquaredToBox(
                        node.boundary.min,
                        node.boundary.max,
                        point
                    )
                );
                heap.Add(entry);
                int index = heap.Count - 1;

                while (0 < index)
                {
                    int parent = (index - 1) >> 1;
                    NodeDistance parentEntry = heap[parent];
                    if (parentEntry._distanceSquared <= entry._distanceSquared)
                    {
                        break;
                    }

                    heap[index] = parentEntry;
                    index = parent;
                }

                heap[index] = entry;
            }

            static NodeDistance PopNode(List<NodeDistance> heap)
            {
                int lastIndex = heap.Count - 1;
                NodeDistance result = heap[0];
                NodeDistance last = heap[lastIndex];
                heap.RemoveAt(lastIndex);

                int index = 0;
                int count = heap.Count;
                while (true)
                {
                    int left = (index << 1) + 1;
                    if (count <= left)
                    {
                        break;
                    }

                    int right = left + 1;
                    int smallest =
                        right < count && heap[right]._distanceSquared < heap[left]._distanceSquared
                            ? right
                            : left;

                    if (last._distanceSquared <= heap[smallest]._distanceSquared)
                    {
                        break;
                    }

                    heap[index] = heap[smallest];
                    index = smallest;
                }

                if (0 < count)
                {
                    heap[index] = last;
                }

                return result;
            }

            static double FindWorstDistanceSquared(List<EntryDistance> candidates)
            {
                double worst = 0f;
                foreach (EntryDistance candidate in candidates)
                {
                    double distance = candidate.distanceSquared;
                    if (worst < distance)
                    {
                        worst = distance;
                    }
                }

                return worst;
            }

            static void ReplaceWorstNeighbor(
                List<EntryDistance> candidates,
                int elementIndex,
                double distanceSquared
            )
            {
                int worstIndex = 0;
                EntryDistance worst = candidates[0];

                int candidatesCount = candidates.Count;
                for (int i = 1; i < candidatesCount; ++i)
                {
                    EntryDistance candidate = candidates[i];
                    if (0 < EntryDistanceComparer.Instance.Compare(candidate, worst))
                    {
                        worst = candidate;
                        worstIndex = i;
                    }
                }

                candidates[worstIndex] = new EntryDistance(elementIndex, distanceSquared);
            }
        }

        [Serializable]
        public readonly struct Entry : global::System.IEquatable<Entry>
        {
            public readonly T value;
            public readonly Vector3 position;

            public Entry(T value, Vector3 position)
            {
                this.value = value;
                this.position = position;
            }

            /// <summary>Compares the stored fields with another value.</summary>
            public bool Equals(Entry other)
            {
                return EqualityComparer<T>.Default.Equals(value, other.value)
                    && EqualityComparer<Vector3>.Default.Equals(position, other.position);
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is Entry other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    value,
                    position
                );
            }
        }

        [Serializable]
        public sealed class OctTreeNode
        {
            public readonly BoundingBox3D boundary;
            public readonly bool isTerminal;
            public readonly Bounds unityBoundary;
            internal readonly OctTreeNode[] _children;
            internal readonly int _startIndex;
            internal readonly int _count;

            private OctTreeNode(
                BoundingBox3D boundary,
                int startIndex,
                int count,
                bool isTerminal,
                OctTreeNode[] children,
                Bounds unityBoundary
            )
            {
                this.boundary = boundary;
                _startIndex = startIndex;
                _count = count;
                this.isTerminal = isTerminal;
                _children = children ?? Array.Empty<OctTreeNode>();
                this.unityBoundary = unityBoundary;
            }

            internal static OctTreeNode CreateLeaf(
                BoundingBox3D boundary,
                int startIndex,
                int count,
                Bounds unityBoundary
            )
            {
                return new OctTreeNode(
                    boundary,
                    startIndex,
                    count,
                    true,
                    Array.Empty<OctTreeNode>(),
                    unityBoundary
                );
            }

            internal static OctTreeNode CreateInternal(
                BoundingBox3D boundary,
                OctTreeNode[] children,
                int startIndex,
                int count,
                Bounds unityBoundary
            )
            {
                return new OctTreeNode(boundary, startIndex, count, false, children, unityBoundary);
            }
        }

        private readonly struct NodeDistance
        {
            internal readonly OctTreeNode _node;
            internal readonly double _distanceSquared;

            internal NodeDistance(OctTreeNode node, double distanceSquared)
            {
                _node = node;
                _distanceSquared = distanceSquared;
            }
        }

        private readonly struct EntryDistance
        {
            internal readonly int index;
            internal readonly double distanceSquared;

            internal EntryDistance(int index, double distanceSquared)
            {
                this.index = index;
                this.distanceSquared = distanceSquared;
            }
        }

        private sealed class EntryDistanceComparer : IComparer<EntryDistance>
        {
            internal static readonly EntryDistanceComparer Instance = new();

            public int Compare(EntryDistance x, EntryDistance y)
            {
                int byDistance = x.distanceSquared.CompareTo(y.distanceSquared);
                return byDistance == 0 ? x.index.CompareTo(y.index) : byDistance;
            }
        }

        public enum NodeVisitKind
        {
            FullyContainedInternal,
            FullyContainedLeaf,
            PartiallyContainedInternal,
            PartiallyContainedLeaf,
        }

        public enum NodePruneReason
        {
            EmptyOrNullChild,
            NoIntersection,
        }

        public readonly struct BoundsQueryNodeTrace
            : global::System.IEquatable<BoundsQueryNodeTrace>
        {
            public BoundingBox3D Boundary { get; }

            public Bounds UnityBounds { get; }

            public int Count { get; }

            public bool IsTerminal { get; }

            public bool NodeFullyContained { get; }

            public NodeVisitKind VisitKind { get; }

            public BoundsQueryNodeTrace(
                BoundingBox3D boundary,
                Bounds unityBounds,
                int count,
                bool isTerminal,
                bool nodeFullyContained
            )
            {
                Boundary = boundary;
                UnityBounds = unityBounds;
                Count = count;
                IsTerminal = isTerminal;
                NodeFullyContained = nodeFullyContained;
                VisitKind = DetermineVisitKind(isTerminal, nodeFullyContained);
            }

            private static NodeVisitKind DetermineVisitKind(
                bool isTerminal,
                bool nodeFullyContained
            )
            {
                if (nodeFullyContained)
                {
                    return isTerminal
                        ? NodeVisitKind.FullyContainedLeaf
                        : NodeVisitKind.FullyContainedInternal;
                }

                return isTerminal
                    ? NodeVisitKind.PartiallyContainedLeaf
                    : NodeVisitKind.PartiallyContainedInternal;
            }

            /// <summary>Compares the stored fields with another value.</summary>
            public bool Equals(BoundsQueryNodeTrace other)
            {
                return EqualityComparer<BoundingBox3D>.Default.Equals(Boundary, other.Boundary)
                    && EqualityComparer<Bounds>.Default.Equals(UnityBounds, other.UnityBounds)
                    && Count.Equals(other.Count)
                    && IsTerminal.Equals(other.IsTerminal)
                    && NodeFullyContained.Equals(other.NodeFullyContained)
                    && EqualityComparer<NodeVisitKind>.Default.Equals(VisitKind, other.VisitKind);
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is BoundsQueryNodeTrace other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    Boundary,
                    UnityBounds,
                    Count,
                    IsTerminal,
                    NodeFullyContained,
                    VisitKind
                );
            }
        }

        public interface IOctTreeBoundsQueryLogger
        {
            void OnQueryInitialized(
                Bounds closedQuery,
                BoundingBox3D halfOpenQuery,
                BoundingBox3D treeBounds
            );
            void OnRootPruned();
            void OnNodeVisited(in BoundsQueryNodeTrace trace);
            void OnBulkAppend(
                in BoundsQueryNodeTrace trace,
                int appendedCount,
                bool viaClosedContainment
            );
            void OnPointEvaluated(Vector3 position, bool included, in BoundsQueryNodeTrace trace);
            void OnChildPruned(BoundingBox3D childBounds, NodePruneReason reason);
        }
    }
}
