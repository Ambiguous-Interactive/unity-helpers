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

    public static partial class SceneCanonicalizer
    {
        private sealed class SceneModel
        {
            private static readonly List<long> NoComponents = new List<long>(0);

            private readonly Dictionary<long, SceneDocument> _byId;
            private readonly Dictionary<long, long> _transformByGameObject;
            private readonly Dictionary<long, long> _father;
            private readonly Dictionary<long, int> _childIndex;
            private readonly Dictionary<long, int> _rootIndex;
            private readonly Dictionary<long, int> _prefabSiblingIndex;
            private readonly Dictionary<long, string> _nameByGameObject;
            private readonly Dictionary<long, List<long>> _componentsByGameObject;
            private readonly Dictionary<long, string> _hierarchyPathByGameObject;

            internal SceneModel(List<SceneDocument> documents, Dictionary<long, SceneDocument> byId)
            {
                _byId = byId;
                _transformByGameObject = new Dictionary<long, long>(documents.Count);
                _father = new Dictionary<long, long>(documents.Count);
                _childIndex = new Dictionary<long, int>(documents.Count);
                _rootIndex = new Dictionary<long, int>();
                _prefabSiblingIndex = new Dictionary<long, int>();
                _nameByGameObject = new Dictionary<long, string>(documents.Count);
                _componentsByGameObject = new Dictionary<long, List<long>>(documents.Count);
                _hierarchyPathByGameObject = new Dictionary<long, string>(documents.Count);

                foreach (SceneDocument document in documents)
                {
                    if (document._classId == GameObjectClassId)
                    {
                        _nameByGameObject[document._fileId] = FindFieldValue(document, FieldName)
                            .ToString();
                        _componentsByGameObject[document._fileId] = ParseRefListItems(
                            document,
                            FieldComponent,
                            ComponentItemPrefix
                        );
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
                            _rootIndex[document._fileId] = rootOrder;
                            RecordPrefabSiblingIndex(document._fileId, rootOrder);
                        }
                        _father[document._fileId] = ParseFileIdFromRef(
                            FindFieldValue(document, FieldFather)
                        );

                        List<long> children = ParseRefListItems(
                            document,
                            FieldChildren,
                            ChildItemPrefix
                        );
                        for (int i = 0; i < children.Count; ++i)
                        {
                            _childIndex[children[i]] = i;
                            RecordPrefabSiblingIndex(children[i], i);
                        }
                    }
                    List<long> roots = ParseRefListItems(document, FieldRoots, ChildItemPrefix);
                    for (int i = 0; i < roots.Count; ++i)
                    {
                        _rootIndex[roots[i]] = i;
                        RecordPrefabSiblingIndex(roots[i], i);
                    }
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

            internal List<long> Components(long gameObjectId)
            {
                List<long> components;
                return _componentsByGameObject.TryGetValue(gameObjectId, out components)
                    ? components
                    : NoComponents;
            }

            internal int SiblingIndex(long transformId)
            {
                bool hasFather = _father.TryGetValue(transformId, out long father) && father != 0;
                if (hasFather && _childIndex.TryGetValue(transformId, out int childIndex))
                {
                    return childIndex;
                }

                int rootIndex;
                return _rootIndex.TryGetValue(transformId, out rootIndex) ? rootIndex : 0;
            }

            internal int PrefabSiblingIndex(long prefabId)
            {
                return _prefabSiblingIndex.TryGetValue(prefabId, out int index) ? index : 0;
            }

            internal string HierarchyPath(long gameObjectId)
            {
                string cached;
                if (_hierarchyPathByGameObject.TryGetValue(gameObjectId, out cached))
                {
                    return cached;
                }

                string path = BuildHierarchyPath(gameObjectId);
                _hierarchyPathByGameObject[gameObjectId] = path;
                return path;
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

                List<long> chain = new List<long>();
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
                    if (!_father.TryGetValue(current, out long father) || father == 0)
                    {
                        break;
                    }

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

                StringBuilder builder = new StringBuilder();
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
                    string name;
                    if (!_nameByGameObject.TryGetValue(info._gameObjectId, out name))
                    {
                        name = string.Empty;
                    }
                    if (0 < builder.Length)
                    {
                        builder.Append('/');
                    }
                    AppendEscapedHierarchyName(builder, name);
                    builder.Append(KeyOrdinalSeparator);
                    builder.Append(
                        SiblingIndex(transformId).ToString(CultureInfo.InvariantCulture)
                    );
                }

                return builder.ToString();
            }

            private void ValidateHierarchy(List<SceneDocument> documents)
            {
                Dictionary<long, long> parents = new();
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
                Dictionary<long, int> depths = new();
                HashSet<long> visited = new();
                List<long> path = new();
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
                            _childIndex[transformId] = ordinal;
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
