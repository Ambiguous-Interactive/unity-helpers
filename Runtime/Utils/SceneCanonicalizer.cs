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
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>Canonicalizes Unity text scenes and prefabs using structural object identities.</summary>
    /// <remarks>Generated IDs preserve legacy prefab sibling order, skip Unity-reserved values and leave external references unchanged. Available in the runtime assembly only while UNITY_EDITOR is defined.</remarks>
    [EditorOnlyType]
    public static partial class SceneCanonicalizer
    {
        private const string DocumentMarker = "--- !u!";
        private const string NewlineDocumentMarker = "\n" + DocumentMarker;
        private const string LocalRefPrefix = "{fileID: ";
        private const string LocalRefToken = "{L}";
        private const string AnchorToken = "ANCH";
        private const string FileIdLabel = "fileID: ";
        private const string GuidLabel = "guid: ";
        private const string StrippedSuffix = " stripped";
        private const string EmptyList = "[]";

        private const string FieldGameObject = "m_GameObject";
        private const string FieldFather = "m_Father";
        private const string FieldChildren = "m_Children";
        private const string FieldComponent = "m_Component";
        private const string FieldName = "m_Name";
        private const string FieldRoots = "m_Roots";
        private const string FieldRootOrder = "m_RootOrder";
        private const string FieldCorrespondingSourceObject = "m_CorrespondingSourceObject";
        private const string FieldTransformParent = "m_TransformParent";
        private const string FieldSourcePrefab = "m_SourcePrefab";
        private const string FieldPrefabInstance = "m_PrefabInstance";
        private const string FieldAddedGameObjects = "m_AddedGameObjects";
        private const string FieldAddedObject = "addedObject";

        private const string ChildItemPrefix = "- {fileID: ";
        private const string ComponentItemPrefix = "- component: {fileID: ";

        private const string KeyGameObject = "GO:";
        private const string KeyTransform = "TR:";
        private const string KeyComponent = "CO:";
        private const string KeyPrefabInstance = "PI:";
        private const string KeyStripped = "ST:";
        private const string KeySingleton = "ZZSINGLETON:";
        private const string KeyStrippedSource = "SRC#";
        private const string KeyClassSeparator = ":";
        private const string KeyOrdinalSeparator = "#";

        private const int GameObjectClassId = 1;
        private const int TransformClassId = 4;
        private const int RectTransformClassId = 224;
        private const int PrefabInstanceClassId = 1001;
        private const long SceneRootsSentinelFileId = long.MaxValue;

        private const int MaxHierarchyDepth = 1024;
        private const long FileIdMask = 0x7FFFFFFF;

        private const ulong FnvOffsetBasis = 0xcbf29ce484222325UL;
        private const ulong FnvPrime = 0x100000001b3UL;

        private static readonly long[] ReservedFileIds = { 0, 1, 3 };
        private static readonly UTF8Encoding Utf8WithPreamble = new(true, true);
        private static readonly UTF8Encoding Utf8WithoutPreamble = new(false, true);

        /// <summary>Canonicalizes a saved scene or prefab, returning true only when the file changes.</summary>
        /// <remarks>File replacement is outside Unity Undo. Reopen loaded assets after rewriting their identifiers.</remarks>
        public static bool CanonicalizeSceneFile(string path)
        {
            return TryCanonicalizeFile(path, out bool changed, out _) && changed;
        }

        /// <summary>Canonicalizes a saved UTF-8 scene or prefab and reports failure separately from a no-op.</summary>
        /// <remarks>Preserves the UTF-8 byte order mark. Compares the read bytes before staged replacement; non-cooperating external writers are not locked.</remarks>
        public static bool TryCanonicalizeFile(string path, out bool changed, out Exception error)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                changed = false;
                error = new ArgumentException("A scene or prefab path is required.", nameof(path));
                return false;
            }
            try
            {
                byte[] originalBytes = File.ReadAllBytes(path);
                bool hasPreamble =
                    3 <= originalBytes.Length
                    && originalBytes[0] == 0xef
                    && originalBytes[1] == 0xbb
                    && originalBytes[2] == 0xbf;
                UTF8Encoding encoding = hasPreamble ? Utf8WithPreamble : Utf8WithoutPreamble;
                int offset = hasPreamble ? 3 : 0;
                string original = encoding.GetString(
                    originalBytes,
                    offset,
                    originalBytes.Length - offset
                );
                if (!TryCanonicalizeYaml(original, out string canonical, out Exception failure))
                {
                    changed = false;
                    error = failure;
                    return false;
                }
                if (string.Equals(original, canonical, StringComparison.Ordinal))
                {
                    changed = false;
                    error = null;
                    return true;
                }
                byte[] body = encoding.GetBytes(canonical);
                byte[] replacement = body;
                if (hasPreamble)
                {
                    replacement = new byte[body.Length + 3];
                    Buffer.BlockCopy(originalBytes, 0, replacement, 0, 3);
                    Buffer.BlockCopy(body, 0, replacement, 3, body.Length);
                }
                bool saved = DurableFile.TryCompareThenReplaceBytes(
                    path,
                    originalBytes,
                    replacement,
                    out Exception writeError
                );
                changed = saved;
                error = writeError;
                return saved;
            }
            catch (Exception failure)
            {
                changed = false;
                error = failure;
                return false;
            }
        }

        /// <summary>Returns canonical YAML, or the original input when it cannot be safely canonicalized.</summary>
        public static string CanonicalizeYaml(string yaml)
        {
            return TryCanonicalizeYaml(yaml, out string canonical, out _) ? canonical : yaml;
        }

        /// <summary>Canonicalizes YAML and reports unsupported or malformed documents without changing them.</summary>
        public static bool TryCanonicalizeYaml(
            string yaml,
            out string canonical,
            out Exception error
        )
        {
            try
            {
                string result = CanonicalizeCore(yaml);
                canonical = result;
                error = null;
                return true;
            }
            catch (Exception failure)
            {
                canonical = yaml;
                error = failure;
                return false;
            }
        }

        private static string CanonicalizeCore(string yaml)
        {
            if (string.IsNullOrEmpty(yaml))
            {
                return yaml;
            }

            int firstStart = FindDocumentStart(yaml, out int documentCount);
            if (firstStart < 0)
            {
                throw new InvalidDataException("The input contains no Unity YAML documents.");
            }

            bool trailingNewline = yaml.EndsWith("\n", StringComparison.Ordinal);
            string newline = yaml.Contains("\r\n") ? "\r\n" : "\n";
            using PooledResource<List<SceneDocument>> documentsLease =
                Buffers<SceneDocument>.GetList(documentCount, out List<SceneDocument> documents);
            using PooledResource<Dictionary<long, SceneDocument>> byIdLease = DictionaryBuffer<
                long,
                SceneDocument
            >.Dictionary.Get(out Dictionary<long, SceneDocument> byId);
            byId.EnsureCapacity(documentCount);
            int start = firstStart;
            while (0 <= start)
            {
                int next = FindNextDocumentStart(yaml, start);
                int end = next < 0 ? yaml.Length : next;
                bool appendNewline = end <= start || yaml[end - 1] != '\n';
                SceneDocument document = ParseDocument(yaml, start, end, appendNewline);
                documents.Add(document);
                if (document._fileId == 0 || !byId.TryAdd(document._fileId, document))
                {
                    throw new InvalidDataException(
                        "Unity document anchors must be unique and nonzero."
                    );
                }
                start = next;
            }

            using PooledResource<Dictionary<long, long>> transformLease = DictionaryBuffer<
                long,
                long
            >.Dictionary.Get(out Dictionary<long, long> transformByGameObject);
            using PooledResource<Dictionary<long, int>> prefabLease = DictionaryBuffer<
                long,
                int
            >.Dictionary.Get(out Dictionary<long, int> prefabSiblingIndex);
            SceneModel model = new SceneModel(
                documents,
                byId,
                transformByGameObject,
                prefabSiblingIndex
            );
            using PooledResource<HashSet<long>> reservedLease = Buffers<long>.HashSet.Get(
                out HashSet<long> reservedReferences
            );
            reservedReferences.EnsureCapacity(documentCount);
            AssignKeys(documents, model, reservedReferences, newline);
            foreach (SceneDocument document in documents)
            {
                reservedReferences.Remove(document._fileId);
            }
            AssignNewFileIds(documents, reservedReferences);

            using PooledResource<Dictionary<long, long>> remapLease = DictionaryBuffer<
                long,
                long
            >.Dictionary.Get(out Dictionary<long, long> remap);
            remap.EnsureCapacity(documents.Count);
            foreach (SceneDocument document in documents)
            {
                remap[document._fileId] = document._newFileId;
            }

            documents.Sort(static (left, right) => CompareByNewFileId(left, right));

            using PooledResource<StringBuilder> builderLease = Buffers.StringBuilder.Get(
                out StringBuilder builder
            );
            builder.EnsureCapacity(yaml.Length + documentCount * 16 + 16);
            builder.Append(yaml, 0, firstStart);
            foreach (SceneDocument document in documents)
            {
                AppendDocumentContent(
                    builder,
                    document,
                    document._newFileId.ToString(CultureInfo.InvariantCulture),
                    false,
                    remap,
                    null,
                    document._appendNewline ? newline : null
                );
            }

            if (!trailingNewline)
            {
                builder.Length -= newline.Length;
            }
            return builder.ToString();
        }

        private static int FindDocumentStart(string yaml, out int count)
        {
            bool startsWithMarker = yaml.StartsWith(DocumentMarker, StringComparison.Ordinal);
            int firstStart = startsWithMarker ? 0 : -1;
            int documentCount = startsWithMarker ? 1 : 0;
            int index = 0;
            while (true)
            {
                int found = yaml.IndexOf(NewlineDocumentMarker, index, StringComparison.Ordinal);
                if (found < 0)
                {
                    break;
                }
                if (firstStart < 0)
                {
                    firstStart = found + 1;
                }
                ++documentCount;
                index = found + 1;
            }
            count = documentCount;
            return firstStart;
        }

        private static int FindNextDocumentStart(string yaml, int searchStart)
        {
            int found = yaml.IndexOf(NewlineDocumentMarker, searchStart, StringComparison.Ordinal);
            return found < 0 ? -1 : found + 1;
        }

        private static SceneDocument ParseDocument(
            string yaml,
            int start,
            int end,
            bool appendNewline
        )
        {
            SceneDocument document = new SceneDocument();
            document._source = yaml;
            document._start = start;
            document._length = end - start;
            document._appendNewline = appendNewline;
            ReadOnlySpan<char> text = yaml.AsSpan(start, end - start);

            int lineEnd = text.IndexOf('\n');
            int firstEnd = lineEnd < 0 ? text.Length : lineEnd;
            while (0 < firstEnd && text[firstEnd - 1] == '\r')
            {
                --firstEnd;
            }
            ReadOnlySpan<char> first = text.Slice(0, firstEnd);

            int pointer = DocumentMarker.Length;
            int classStart = pointer;
            while (pointer < first.Length && IsAsciiDigit(first[pointer]))
            {
                ++pointer;
            }

            document._classId = int.Parse(
                first.Slice(classStart, pointer - classStart),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture
            );

            int ampersand = first.Slice(pointer).IndexOf('&');
            if (ampersand < 0)
            {
                throw new InvalidDataException("A Unity document anchor is required.");
            }
            ampersand += pointer;
            int fileIdStart = ampersand + 1;
            pointer = fileIdStart;
            if (pointer < first.Length && first[pointer] == '-')
            {
                ++pointer;
            }
            while (pointer < first.Length && IsAsciiDigit(first[pointer]))
            {
                ++pointer;
            }

            document._fileId = long.Parse(
                first.Slice(fileIdStart, pointer - fileIdStart),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture
            );
            ReadOnlySpan<char> suffix = first.Slice(pointer);
            if (!suffix.IsEmpty && !suffix.SequenceEqual(StrippedSuffix.AsSpan()))
            {
                throw new InvalidDataException("Unsupported Unity document header.");
            }
            document._stripped = !suffix.IsEmpty;
            document._gameObjectId = ParseFileIdFromRef(FindFieldValue(document, FieldGameObject));
            return document;
        }

        private static void AssignKeys(
            List<SceneDocument> documents,
            SceneModel model,
            HashSet<long> localIds,
            string newline
        )
        {
            using PooledResource<StringBuilder> normalizedLease = Buffers.StringBuilder.Get(
                out StringBuilder normalizedBuilder
            );
            foreach (SceneDocument document in documents)
            {
                document._normalized = NormalizeBody(
                    document,
                    localIds,
                    newline,
                    normalizedBuilder
                );
            }
            using PooledResource<Dictionary<string, int>> prefabCountsLease = DictionaryBuffer<
                string,
                int
            >.Dictionary.Get(out Dictionary<string, int> prefabKeyCounts);
            using PooledResource<Dictionary<string, int>> strippedCountsLease = DictionaryBuffer<
                string,
                int
            >.Dictionary.Get(out Dictionary<string, int> strippedKeyCounts);
            prefabKeyCounts.EnsureCapacity(documents.Count);
            strippedKeyCounts.EnsureCapacity(documents.Count);
            foreach (SceneDocument document in documents)
            {
                document._key = BuildKey(document, model);
                Dictionary<string, int> counts = document._stripped
                    ? strippedKeyCounts
                    : prefabKeyCounts;
                if (document._stripped || document._classId == PrefabInstanceClassId)
                {
                    int count = counts.TryGetValue(document._key, out int previous) ? previous : 0;
                    counts[document._key] = count + 1;
                }
            }
            foreach (SceneDocument document in documents)
            {
                if (
                    !document._stripped
                    && document._classId == PrefabInstanceClassId
                    && prefabKeyCounts.TryGetValue(document._key, out int prefabCount)
                    && 1 < prefabCount
                )
                {
                    document._key +=
                        KeyOrdinalSeparator
                        + model
                            .PrefabSiblingIndex(document._fileId)
                            .ToString(CultureInfo.InvariantCulture);
                }
            }
            foreach (SceneDocument document in documents)
            {
                if (
                    document._stripped
                    && strippedKeyCounts.TryGetValue(document._key, out int strippedCount)
                    && 1 < strippedCount
                )
                {
                    ReadOnlySpan<char> source = FindFieldValue(
                        document,
                        FieldCorrespondingSourceObject
                    );
                    long ownerId = ParseFileIdFromRef(
                        FindFieldValue(document, FieldPrefabInstance)
                    );
                    SceneDocument owner = model.Find(ownerId);
                    document._key +=
                        KeyClassSeparator
                        + ExtractGuid(source)
                        + KeyClassSeparator
                        + (owner == null ? string.Empty : owner._key);
                }
            }
        }

        private static string BuildKey(SceneDocument document, SceneModel model)
        {
            if (document._stripped)
            {
                long source = ParseFileIdFromRef(
                    FindFieldValue(document, FieldCorrespondingSourceObject)
                );
                return KeyStripped + source.ToString(CultureInfo.InvariantCulture);
            }

            switch (document._classId)
            {
                case GameObjectClassId:
                    return KeyGameObject + model.HierarchyPath(document._fileId);
                case TransformClassId:
                case RectTransformClassId:
                    return KeyTransform + model.HierarchyPath(document._gameObjectId);
                case PrefabInstanceClassId:
                    return BuildPrefabInstanceKey(document, model);
            }

            if (document._gameObjectId != 0)
            {
                return KeyComponent
                    + model.HierarchyPath(document._gameObjectId)
                    + KeyClassSeparator
                    + document._classId.ToString(CultureInfo.InvariantCulture)
                    + KeyOrdinalSeparator
                    + document._componentOrdinal.ToString(CultureInfo.InvariantCulture);
            }

            return KeySingleton + document._classId.ToString(CultureInfo.InvariantCulture);
        }

        private static string BuildPrefabInstanceKey(SceneDocument document, SceneModel model)
        {
            long transformParent = ParseFileIdFromRef(
                FindFieldValue(document, FieldTransformParent)
            );
            string parentPath = string.Empty;
            if (transformParent != 0)
            {
                SceneDocument parent = model.Find(transformParent);
                if (parent != null && IsTransform(parent._classId))
                {
                    parentPath = parent._stripped
                        ? model.StrippedHierarchyPath(parent)
                        : model.HierarchyPath(parent._gameObjectId);
                }
            }

            string guid = ExtractGuid(FindFieldValue(document, FieldSourcePrefab));
            string signature = FnvHash(document._normalized)
                .ToString("x", CultureInfo.InvariantCulture);
            return KeyPrefabInstance
                + parentPath
                + KeyClassSeparator
                + guid
                + KeyClassSeparator
                + signature;
        }

        private static void AssignNewFileIds(List<SceneDocument> documents, HashSet<long> reserved)
        {
            documents.Sort(static (left, right) => CompareByKeyThenNormalized(left, right));

            HashSet<long> used = reserved;
            foreach (long identifier in ReservedFileIds)
            {
                used.Add(identifier);
            }
            foreach (SceneDocument document in documents)
            {
                if (document._fileId == SceneRootsSentinelFileId)
                {
                    document._newFileId = document._fileId;
                    used.Add(document._fileId);
                }
            }

            foreach (SceneDocument document in documents)
            {
                if (document._fileId == SceneRootsSentinelFileId)
                {
                    continue;
                }

                long candidate = BaseFileId(document._key);
                while (!used.Add(candidate))
                {
                    ++candidate;
                    if (FileIdMask < candidate)
                    {
                        candidate = 1;
                    }
                }

                document._newFileId = candidate;
            }
        }

        private static string NormalizeBody(
            SceneDocument document,
            HashSet<long> localIds,
            string newline,
            StringBuilder builder
        )
        {
            builder.Clear();
            builder.EnsureCapacity(document._length + AnchorToken.Length + newline.Length + 16);
            AppendDocumentContent(
                builder,
                document,
                AnchorToken,
                true,
                null,
                localIds,
                document._appendNewline ? newline : null
            );
            return builder.ToString();
        }

        private static void AppendDocumentContent(
            StringBuilder builder,
            SceneDocument document,
            string anchorReplacement,
            bool tokenize,
            Dictionary<long, long> remap,
            HashSet<long> localIds,
            string trailingNewline
        )
        {
            string source = document._source;
            int start = document._start;
            int length = document._length;
            int documentEnd = start + length;
            ReadOnlySpan<char> text = source.AsSpan(start, length);
            int anchor = text.IndexOf('&');
            int prefixEnd = -1;
            int suffixStart = -1;
            if (0 <= anchor)
            {
                prefixEnd = start + anchor + 1;
                int pointer = anchor + 1;
                if (pointer < length && text[pointer] == '-')
                {
                    ++pointer;
                }
                while (pointer < length && IsAsciiDigit(text[pointer]))
                {
                    ++pointer;
                }
                suffixStart = start + pointer;
            }

            bool hasLocalRefs =
                0 <= text.IndexOf(LocalRefPrefix.AsSpan(), StringComparison.Ordinal);
            if (!hasLocalRefs)
            {
                if (prefixEnd < 0)
                {
                    builder.Append(source, start, length);
                }
                else
                {
                    builder.Append(source, start, prefixEnd - start);
                    builder.Append(anchorReplacement);
                    builder.Append(source, suffixStart, documentEnd - suffixStart);
                }
                if (trailingNewline != null)
                {
                    builder.Append(trailingNewline);
                }
                return;
            }

            using PooledArray<bool> protectedLease = SystemArrayPool<bool>.Get(
                length,
                true,
                out bool[] protectedText
            );
            FindScalarCharacters(text, protectedText);
            if (prefixEnd < 0)
            {
                AppendTransformedRange(
                    builder,
                    source,
                    start,
                    documentEnd,
                    protectedText,
                    start,
                    remap,
                    tokenize,
                    localIds
                );
            }
            else
            {
                AppendTransformedRange(
                    builder,
                    source,
                    start,
                    prefixEnd,
                    protectedText,
                    start,
                    remap,
                    tokenize,
                    localIds
                );
                builder.Append(anchorReplacement);
                AppendTransformedRange(
                    builder,
                    source,
                    suffixStart,
                    documentEnd,
                    protectedText,
                    start,
                    remap,
                    tokenize,
                    localIds
                );
            }
            if (trailingNewline != null)
            {
                builder.Append(trailingNewline);
            }
        }

        private static void AppendTransformedRange(
            StringBuilder builder,
            string source,
            int start,
            int end,
            bool[] protectedText,
            int protectedBase,
            Dictionary<long, long> remap,
            bool tokenize,
            HashSet<long> localIds
        )
        {
            int cursor = start;
            int index = FindLocalReference(source, cursor, end);
            while (0 <= index)
            {
                builder.Append(source, cursor, index - cursor);
                int numberStart = index + LocalRefPrefix.Length;
                int pointer = numberStart;
                if (pointer < end && source[pointer] == '-')
                {
                    ++pointer;
                }
                int digitsStart = pointer;
                while (pointer < end && IsAsciiDigit(source[pointer]))
                {
                    ++pointer;
                }
                bool hasDigits = digitsStart < pointer;
                bool isLocal =
                    !protectedText[index - protectedBase]
                    && hasDigits
                    && pointer < end
                    && source[pointer] == '}';
                if (isLocal)
                {
                    long original =
                        localIds != null || !tokenize
                            ? long.Parse(
                                source.AsSpan(numberStart, pointer - numberStart),
                                NumberStyles.AllowLeadingSign,
                                CultureInfo.InvariantCulture
                            )
                            : 0;
                    if (localIds != null)
                    {
                        localIds.Add(original);
                    }
                    if (tokenize)
                    {
                        builder.Append(LocalRefToken);
                    }
                    else
                    {
                        long mapped;
                        if (remap != null && remap.TryGetValue(original, out mapped))
                        {
                            builder
                                .Append(LocalRefPrefix)
                                .Append(mapped.ToString(CultureInfo.InvariantCulture))
                                .Append('}');
                        }
                        else
                        {
                            builder
                                .Append(LocalRefPrefix)
                                .Append(source, numberStart, pointer - numberStart)
                                .Append('}');
                        }
                    }
                    cursor = pointer + 1;
                }
                else
                {
                    builder.Append(LocalRefPrefix);
                    cursor = numberStart;
                }
                index = FindLocalReference(source, cursor, end);
            }
            builder.Append(source, cursor, end - cursor);
        }

        private static int FindLocalReference(string source, int start, int end)
        {
            if (end <= start)
            {
                return -1;
            }
            return source.IndexOf(LocalRefPrefix, start, end - start, StringComparison.Ordinal);
        }

        private static int FindLineEnd(ReadOnlySpan<char> text, int lineStart)
        {
            int newline = text.Slice(lineStart).IndexOf('\n');
            return newline < 0 ? text.Length : lineStart + newline;
        }

        private static int TrimLineEnd(ReadOnlySpan<char> text, int lineStart, int lineEnd)
        {
            while (lineStart < lineEnd && text[lineEnd - 1] == '\r')
            {
                --lineEnd;
            }
            return lineEnd;
        }

        private static int SkipLeadingSpaces(ReadOnlySpan<char> text, int lineStart, int lineEnd)
        {
            int start = lineStart;
            while (start < lineEnd && text[start] == ' ')
            {
                ++start;
            }
            return start;
        }

        private static ReadOnlySpan<char> FindFieldValue(SceneDocument document, string name)
        {
            ReadOnlySpan<char> text = document._source.AsSpan(document._start, document._length);
            int lineStart = 0;
            while (lineStart < text.Length)
            {
                int lineEnd = FindLineEnd(text, lineStart);
                int contentEnd = TrimLineEnd(text, lineStart, lineEnd);
                int start = SkipLeadingSpaces(text, lineStart, contentEnd);
                if (MatchesFieldName(text, start, contentEnd, name))
                {
                    int after = start + name.Length + 1;
                    if (contentEnd <= after)
                    {
                        return ReadOnlySpan<char>.Empty;
                    }
                    if (text[after] == ' ')
                    {
                        return text.Slice(after + 1, contentEnd - after - 1);
                    }
                }
                lineStart = lineEnd + 1;
            }
            return ReadOnlySpan<char>.Empty;
        }

        private static bool MatchesFieldName(
            ReadOnlySpan<char> text,
            int start,
            int contentEnd,
            string name
        )
        {
            int length = name.Length;
            if (contentEnd < start + length + 1)
            {
                return false;
            }
            if (!text.Slice(start, length).SequenceEqual(name.AsSpan()))
            {
                return false;
            }
            return text[start + length] == ':';
        }

        private static void ParseRefListItems(
            SceneDocument document,
            string listName,
            string itemPrefix,
            List<long> items
        )
        {
            items.Clear();
            ReadOnlySpan<char> text = document._source.AsSpan(document._start, document._length);
            int lineStart = 0;
            int itemStart = -1;
            while (lineStart < text.Length)
            {
                int lineEnd = FindLineEnd(text, lineStart);
                int contentEnd = TrimLineEnd(text, lineStart, lineEnd);
                int start = SkipLeadingSpaces(text, lineStart, contentEnd);
                if (MatchesFieldName(text, start, contentEnd, listName))
                {
                    int after = start + listName.Length + 1;
                    ReadOnlySpan<char> remainder =
                        after < contentEnd
                            ? text.Slice(after, contentEnd - after).Trim()
                            : ReadOnlySpan<char>.Empty;
                    if (remainder.SequenceEqual(EmptyList.AsSpan()))
                    {
                        return;
                    }
                    itemStart = lineEnd + 1;
                    break;
                }
                lineStart = lineEnd + 1;
            }

            if (itemStart < 0)
            {
                return;
            }

            int itemPrefixLength = itemPrefix.Length;
            lineStart = itemStart;
            while (lineStart < text.Length)
            {
                int lineEnd = FindLineEnd(text, lineStart);
                int contentEnd = TrimLineEnd(text, lineStart, lineEnd);
                int start = SkipLeadingSpaces(text, lineStart, contentEnd);
                if (
                    contentEnd - start < itemPrefixLength
                    || !text.Slice(start, itemPrefixLength).SequenceEqual(itemPrefix.AsSpan())
                )
                {
                    break;
                }
                items.Add(ParseFileIdFromRef(text.Slice(start, contentEnd - start)));
                lineStart = lineEnd + 1;
            }
        }

        private static long ParseFileIdFromRef(ReadOnlySpan<char> value)
        {
            if (value.IsEmpty)
            {
                return 0;
            }

            int label = value.IndexOf(FileIdLabel.AsSpan(), StringComparison.Ordinal);
            if (label < 0)
            {
                return 0;
            }

            int pointer = label + FileIdLabel.Length;
            bool negative = pointer < value.Length && value[pointer] == '-';
            if (negative)
            {
                ++pointer;
            }

            int digitsStart = pointer;
            while (pointer < value.Length && IsAsciiDigit(value[pointer]))
            {
                ++pointer;
            }

            if (pointer == digitsStart)
            {
                return 0;
            }

            int numberStart = negative ? digitsStart - 1 : digitsStart;
            return long.Parse(
                value.Slice(numberStart, pointer - numberStart),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture
            );
        }

        private static string ExtractGuid(ReadOnlySpan<char> value)
        {
            if (value.IsEmpty)
            {
                return string.Empty;
            }

            int label = value.IndexOf(GuidLabel.AsSpan(), StringComparison.Ordinal);
            if (label < 0)
            {
                return string.Empty;
            }

            int start = label + GuidLabel.Length;
            int end = start;
            while (end < value.Length && IsHexDigit(value[end]))
            {
                ++end;
            }

            return value.Slice(start, end - start).ToString();
        }

        private static long BaseFileId(string key)
        {
            long id = (long)(FnvHash(key) & (ulong)FileIdMask);
            return id == 0 ? 1 : id;
        }

        private static ulong FnvHash(string value)
        {
            ulong hash = FnvOffsetBasis;
            int length = value.Length;
            for (int index = 0; index < length; ++index)
            {
                char character = value[index];
                if (character < 0x80)
                {
                    hash = AppendFnvByte(hash, (byte)character);
                }
                else if (character < 0x800)
                {
                    hash = AppendFnvByte(hash, (byte)(0xC0 | (character >> 6)));
                    hash = AppendFnvByte(hash, (byte)(0x80 | (character & 0x3F)));
                }
                else if (
                    char.IsHighSurrogate(character)
                    && index + 1 < length
                    && char.IsLowSurrogate(value[index + 1])
                )
                {
                    int codePoint =
                        0x10000 + ((character - 0xD800) << 10) + (value[index + 1] - 0xDC00);
                    hash = AppendFnvByte(hash, (byte)(0xF0 | (codePoint >> 18)));
                    hash = AppendFnvByte(hash, (byte)(0x80 | ((codePoint >> 12) & 0x3F)));
                    hash = AppendFnvByte(hash, (byte)(0x80 | ((codePoint >> 6) & 0x3F)));
                    hash = AppendFnvByte(hash, (byte)(0x80 | (codePoint & 0x3F)));
                    ++index;
                }
                else if (char.IsSurrogate(character))
                {
                    hash = AppendFnvByte(hash, 0xEF);
                    hash = AppendFnvByte(hash, 0xBF);
                    hash = AppendFnvByte(hash, 0xBD);
                }
                else
                {
                    hash = AppendFnvByte(hash, (byte)(0xE0 | (character >> 12)));
                    hash = AppendFnvByte(hash, (byte)(0x80 | ((character >> 6) & 0x3F)));
                    hash = AppendFnvByte(hash, (byte)(0x80 | (character & 0x3F)));
                }
            }

            return hash;
        }

        private static ulong AppendFnvByte(ulong hash, byte octet)
        {
            hash ^= octet;
            hash *= FnvPrime;
            return hash;
        }

        private static int CompareByNewFileId(SceneDocument left, SceneDocument right)
        {
            return left._newFileId.CompareTo(right._newFileId);
        }

        private static int CompareByKeyThenNormalized(SceneDocument left, SceneDocument right)
        {
            int byKey = string.CompareOrdinal(left._key, right._key);
            if (byKey != 0)
            {
                return byKey;
            }

            return string.CompareOrdinal(left._normalized, right._normalized);
        }

        private static bool IsTransform(int classId)
        {
            return classId == TransformClassId || classId == RectTransformClassId;
        }

        private static bool IsAsciiDigit(char value)
        {
            return '0' <= value && value <= '9';
        }

        private static bool IsHexDigit(char value)
        {
            return ('0' <= value && value <= '9')
                || ('a' <= value && value <= 'f')
                || ('A' <= value && value <= 'F');
        }
    }
#endif
}
