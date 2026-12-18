// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils
{
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using WallstopStudios.UnityHelpers.Utils;

    public static partial class SceneCanonicalizer
    {
        private sealed class SceneModel
        {
            private readonly Dictionary<long, SceneDocument> _byId;
            private readonly Dictionary<long, long> _transformByGameObject;
            private readonly Dictionary<long, int> _prefabSiblingIndex;

            internal SceneModel(
                List<SceneDocument> documents,
                Dictionary<long, SceneDocument> byId,
                Dictionary<long, long> transformByGameObject,
                Dictionary<long, int> prefabSiblingIndex
            )
            {
                _byId = byId;
                _transformByGameObject = transformByGameObject;
                _prefabSiblingIndex = prefabSiblingIndex;
                _transformByGameObject.EnsureCapacity(documents.Count);
                _prefabSiblingIndex.EnsureCapacity(documents.Count);
                using PooledResource<List<long>> itemsLease = Buffers<long>.List.Get(
                    out List<long> items
                );
                using PooledResource<Dictionary<int, int>> classCountsLease = DictionaryBuffer<
                    int,
                    int
                >.Dictionary.Get(out Dictionary<int, int> classCounts);
                foreach (SceneDocument document in documents)
                {
                    if (document._classId == GameObjectClassId)
                    {
                        document._name = FindFieldValue(document, FieldName).ToString();
                    }
                    else if (IsTransform(document._classId))
                    {
                        if (
                            document._gameObjectId != 0
                            && !_transformByGameObject.TryAdd(
                                document._gameObjectId,
                                document._fileId
                            )
                        )
                        {
                            throw new InvalidDataException(
                                "A GameObject cannot own multiple transforms."
                            );
                        }
                        if (
                            int.TryParse(
                                FindFieldValue(document, FieldRootOrder),
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out int rootOrder
                            )
                        )
                        {
                            document._rootIndex = rootOrder;
                            RecordPrefabSiblingIndex(document._fileId, rootOrder);
                        }
                        document._fatherId = ParseFileIdFromRef(
                            FindFieldValue(document, FieldFather)
                        );

                        ParseRefListItems(document, FieldChildren, ChildItemPrefix, items);
                        for (int i = 0; i < items.Count; ++i)
                        {
                            long childId = items[i];
                            SceneDocument child = Find(childId);
                            if (child != null)
                            {
                                child._childIndex = i;
                                child._hasChildIndex = true;
                            }
                            RecordPrefabSiblingIndex(childId, i);
                        }
                    }
                    ParseRefListItems(document, FieldRoots, ChildItemPrefix, items);
                    for (int i = 0; i < items.Count; ++i)
                    {
                        long rootId = items[i];
                        SceneDocument root = Find(rootId);
                        if (root != null)
                        {
                            root._rootIndex = i;
                        }
                        RecordPrefabSiblingIndex(rootId, i);
                    }
                }
                foreach (SceneDocument document in documents)
                {
                    if (document._classId != GameObjectClassId)
                    {
                        continue;
                    }
                    classCounts.Clear();
                    ParseRefListItems(document, FieldComponent, ComponentItemPrefix, items);
                    foreach (long componentId in items)
                    {
                        SceneDocument component = Find(componentId);
                        if (component == null)
                        {
                            continue;
                        }
                        int componentClassId = component._classId;
                        int ordinal = classCounts.TryGetValue(componentClassId, out int count)
                            ? count
                            : 0;
                        if (
                            component._gameObjectId == document._fileId
                            && !component._componentOrdinalAssigned
                        )
                        {
                            component._componentOrdinal = ordinal;
                            component._componentOrdinalAssigned = true;
                        }
                        classCounts[componentClassId] = ordinal + 1;
                    }
                }
                foreach (SceneDocument document in documents)
                {
                    if (
                        document._stripped
                        || document._gameObjectId == 0
                        || document._classId == GameObjectClassId
                        || IsTransform(document._classId)
                        || document._classId == PrefabInstanceClassId
                        || document._componentOrdinalAssigned
                    )
                    {
                        continue;
                    }
                    SceneDocument owner = Find(document._gameObjectId);
                    int ordinal = 0;
                    if (owner != null && owner._classId == GameObjectClassId)
                    {
                        ParseRefListItems(owner, FieldComponent, ComponentItemPrefix, items);
                        foreach (long componentId in items)
                        {
                            SceneDocument sibling = Find(componentId);
                            if (sibling != null && sibling._classId == document._classId)
                            {
                                ++ordinal;
                            }
                        }
                    }
                    document._componentOrdinal = ordinal;
                    document._componentOrdinalAssigned = true;
                }
                foreach (SceneDocument document in documents)
                {
                    if (document._classId == PrefabInstanceClassId)
                    {
                        RecordAddedGameObjects(document);
                    }
                }
                ValidateHierarchy(documents);
            }

            private static void AppendEscapedHierarchyName(StringBuilder builder, string name)
            {
                int length = name.Length;
                for (int i = 0; i < length; ++i)
                {
                    char character = name[i];
                    if (character == '\\')
                    {
                        builder.Append("\\\\");
                    }
                    else if (character == '/')
                    {
                        builder.Append("\\/");
                    }
                    else if (character == '#')
                    {
                        builder.Append("\\#");
                    }
                    else
                    {
                        builder.Append(character);
                    }
                }
            }

            internal SceneDocument Find(long id)
            {
                SceneDocument document;
                return _byId.TryGetValue(id, out document) ? document : null;
            }

            internal int SiblingIndex(SceneDocument transform)
            {
                if (transform._fatherId != 0 && transform._hasChildIndex)
                {
                    return transform._childIndex;
                }

                return transform._rootIndex;
            }

            internal int PrefabSiblingIndex(long prefabId)
            {
                return _prefabSiblingIndex.TryGetValue(prefabId, out int index) ? index : 0;
            }

            internal string HierarchyPath(long gameObjectId)
            {
                SceneDocument document;
                if (_byId.TryGetValue(gameObjectId, out document))
                {
                    if (document._hierarchyPath != null)
                    {
                        return document._hierarchyPath;
                    }

                    string path = BuildHierarchyPath(gameObjectId);
                    document._hierarchyPath = path;
                    return path;
                }

                return BuildHierarchyPath(gameObjectId);
            }

            internal string StrippedHierarchyPath(SceneDocument document)
            {
                ReadOnlySpan<char> source = FindFieldValue(
                    document,
                    FieldCorrespondingSourceObject
                );
                long ownerId = ParseFileIdFromRef(FindFieldValue(document, FieldPrefabInstance));
                SceneDocument owner = Find(ownerId);
                string ownerKey =
                    owner == null ? string.Empty : BuildPrefabInstanceKey(owner, this);
                return KeyStrippedSource
                    + ParseFileIdFromRef(source).ToString(CultureInfo.InvariantCulture)
                    + KeyClassSeparator
                    + ExtractGuid(source)
                    + KeyClassSeparator
                    + ownerKey
                    + KeyOrdinalSeparator
                    + PrefabSiblingIndex(ownerId).ToString(CultureInfo.InvariantCulture);
            }

            private string BuildHierarchyPath(long gameObjectId)
            {
                long current;
                if (!_transformByGameObject.TryGetValue(gameObjectId, out current))
                {
                    return string.Empty;
                }

                using PooledResource<List<long>> chainLease = Buffers<long>.List.Get(
                    out List<long> chain
                );
                string topSegment = null;
                int guard = 0;
                while (current != 0)
                {
                    if (MaxHierarchyDepth <= guard)
                    {
                        throw new InvalidDataException(
                            "The hierarchy is cyclic or exceeds the supported depth."
                        );
                    }
                    ++guard;
                    SceneDocument info;
                    if (!_byId.TryGetValue(current, out info))
                    {
                        break;
                    }
                    chain.Add(current);
                    if (info._fatherId == 0)
                    {
                        break;
                    }

                    long father = info._fatherId;
                    SceneDocument next;
                    bool haveNext = _byId.TryGetValue(father, out next);
                    if (haveNext && next._stripped)
                    {
                        topSegment = StrippedHierarchyPath(next);
                        break;
                    }
                    if (!haveNext || !IsTransform(next._classId))
                    {
                        long source = haveNext
                            ? ParseFileIdFromRef(
                                FindFieldValue(next, FieldCorrespondingSourceObject)
                            )
                            : father;
                        topSegment =
                            KeyStrippedSource + source.ToString(CultureInfo.InvariantCulture);
                        break;
                    }

                    current = father;
                }

                using PooledResource<StringBuilder> builderLease = Buffers.StringBuilder.Get(
                    out StringBuilder builder
                );
                if (topSegment != null)
                {
                    builder.Append(topSegment);
                }
                for (int i = chain.Count - 1; 0 <= i; --i)
                {
                    long transformId = chain[i];
                    SceneDocument info;
                    if (!_byId.TryGetValue(transformId, out info))
                    {
                        continue;
                    }
                    SceneDocument gameObject;
                    string name =
                        _byId.TryGetValue(info._gameObjectId, out gameObject)
                        && gameObject._name != null
                            ? gameObject._name
                            : string.Empty;
                    if (0 < builder.Length)
                    {
                        builder.Append('/');
                    }
                    AppendEscapedHierarchyName(builder, name);
                    builder.Append(KeyOrdinalSeparator);
                    builder.Append(SiblingIndex(info).ToString(CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }

            private void ValidateHierarchy(List<SceneDocument> documents)
            {
                using PooledResource<Dictionary<long, long>> parentsLease = DictionaryBuffer<
                    long,
                    long
                >.Dictionary.Get(out Dictionary<long, long> parents);
                using PooledResource<Dictionary<long, int>> depthsLease = DictionaryBuffer<
                    long,
                    int
                >.Dictionary.Get(out Dictionary<long, int> depths);
                using PooledResource<HashSet<long>> visitedLease = Buffers<long>.HashSet.Get(
                    out HashSet<long> visited
                );
                using PooledResource<List<long>> pathLease = Buffers<long>.List.Get(
                    out List<long> path
                );
                parents.EnsureCapacity(documents.Count);
                depths.EnsureCapacity(documents.Count);
                visited.EnsureCapacity(documents.Count);
                foreach (SceneDocument document in documents)
                {
                    long parent = 0;
                    if (document._stripped)
                    {
                        parent = ParseFileIdFromRef(FindFieldValue(document, FieldPrefabInstance));
                    }
                    else if (document._classId == PrefabInstanceClassId)
                    {
                        parent = ParseFileIdFromRef(FindFieldValue(document, FieldTransformParent));
                    }
                    else if (IsTransform(document._classId))
                    {
                        parent = ParseFileIdFromRef(FindFieldValue(document, FieldFather));
                    }
                    if (parent != 0)
                    {
                        parents[document._fileId] = parent;
                    }
                }
                foreach (long start in parents.Keys)
                {
                    visited.Clear();
                    path.Clear();
                    long current = start;
                    while (
                        !depths.ContainsKey(current)
                        && parents.TryGetValue(current, out long parent)
                    )
                    {
                        if (!visited.Add(current) || MaxHierarchyDepth <= path.Count)
                        {
                            throw new InvalidDataException(
                                "The hierarchy is cyclic or exceeds the supported depth."
                            );
                        }
                        path.Add(current);
                        current = parent;
                    }
                    int depth = depths.TryGetValue(current, out int knownDepth) ? knownDepth : 0;
                    for (int i = path.Count - 1; 0 <= i; --i)
                    {
                        ++depth;
                        if (MaxHierarchyDepth < depth)
                        {
                            throw new InvalidDataException(
                                "The hierarchy exceeds the supported depth."
                            );
                        }
                        depths[path[i]] = depth;
                    }
                }
            }

            private void RecordAddedGameObjects(SceneDocument document)
            {
                int listIndent = -1;
                int ordinal = 0;
                ReadOnlySpan<char> text = document._source.AsSpan(
                    document._start,
                    document._length
                );
                int lineStart = 0;
                while (lineStart < text.Length)
                {
                    int lineEnd = FindLineEnd(text, lineStart);
                    int contentEnd = TrimLineEnd(text, lineStart, lineEnd);
                    int start = SkipLeadingSpaces(text, lineStart, contentEnd);
                    if (start == contentEnd)
                    {
                        lineStart = lineEnd + 1;
                        continue;
                    }
                    if (listIndent < 0)
                    {
                        if (MatchesFieldName(text, start, contentEnd, FieldAddedGameObjects))
                        {
                            int after = start + FieldAddedGameObjects.Length + 1;
                            ReadOnlySpan<char> value =
                                after < contentEnd
                                    ? text.Slice(after, contentEnd - after).Trim()
                                    : ReadOnlySpan<char>.Empty;
                            if (value.SequenceEqual(EmptyList.AsSpan()))
                            {
                                return;
                            }
                            listIndent = start - lineStart;
                        }
                        lineStart = lineEnd + 1;
                        continue;
                    }
                    if (start - lineStart <= listIndent && text[start] != '-')
                    {
                        break;
                    }
                    if (MatchesFieldName(text, start, contentEnd, FieldAddedObject))
                    {
                        int after = start + FieldAddedObject.Length + 1;
                        ReadOnlySpan<char> reference =
                            after < contentEnd
                                ? text.Slice(after, contentEnd - after)
                                : ReadOnlySpan<char>.Empty;
                        long referenceId = ParseFileIdFromRef(reference);
                        if (referenceId != 0)
                        {
                            long transformId = _transformByGameObject.TryGetValue(
                                referenceId,
                                out long transform
                            )
                                ? transform
                                : referenceId;
                            SceneDocument added = Find(transformId);
                            if (added != null)
                            {
                                added._childIndex = ordinal;
                                added._hasChildIndex = true;
                            }
                            RecordPrefabSiblingIndex(referenceId, ordinal);
                        }
                        ++ordinal;
                    }
                    lineStart = lineEnd + 1;
                }
            }

            private void RecordPrefabSiblingIndex(long referenceId, int index)
            {
                if (!_byId.TryGetValue(referenceId, out SceneDocument document))
                {
                    return;
                }
                long prefabId =
                    document._classId == PrefabInstanceClassId
                        ? referenceId
                        : ParseFileIdFromRef(FindFieldValue(document, FieldPrefabInstance));
                if (prefabId != 0)
                {
                    _prefabSiblingIndex[prefabId] = index;
                }
            }
        }
    }
#endif
}
