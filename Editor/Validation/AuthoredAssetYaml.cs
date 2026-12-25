// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Validation
{
    using WallstopStudios.UnityHelpers.Core.Extension;
#if UNITY_EDITOR
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Reads a committed <c>.unity</c>, <c>.prefab</c> or <c>.asset</c> as the sequence of documents
    /// Unity wrote, without asking Unity to load it.
    /// </summary>
    /// <remarks>
    /// Reading rather than loading, because opening a scene runs every <c>OnValidate</c> in it, so
    /// inspecting dirties it and closing prompts for a save -- and a gate must not mutate what it
    /// measures. <see cref="AssetName"/> uses AssetDatabase metadata and requires Unity's main thread;
    /// parsing reads require no editor APIs. No helper loads assets. See
    /// <see href="https://github.com/Ambiguous-Interactive/unity-helpers/blob/main/docs/features/editor-tools/authored-asset-validation.md">Authored Asset Validation</see>.
    /// </remarks>
    public static partial class AuthoredAssetYaml
    {
        /// <summary>The <c>!u!</c> class id Unity writes for a <c>MonoBehaviour</c> document.</summary>
        public const int MonoBehaviourTypeId = 114;

        /// <summary>The serialized key of a component's owning GameObject reference.</summary>
        public const string GameObjectField = "m_GameObject";

        /// <summary>The serialized key of a behaviour's script reference.</summary>
        public const string ScriptField = AuthoredAssetDocument.ScriptKey;

        /// <summary>The value Unity writes for an object reference nobody assigned.</summary>
        public const string NullObjectReference = "{fileID: 0}";

        /// <summary>The value Unity writes for a sequence with no elements.</summary>
        public const string EmptySequence = "[]";

        /// <summary>The number of spaces Unity uses for one mapping level.</summary>
        public const int ColumnStep = 2;

        private const string FileIdKey = "fileID";
        private const string GuidKey = "guid";
        private const string ScalarStarts = "|>'\"";
        private const string ValueSeparator = ": ";

        /// <summary>The extensions Unity writes authored objects into.</summary>
        public static readonly IReadOnlyList<string> AuthoredExtensions = new[]
        {
            ".unity",
            ".prefab",
            ".asset",
        };

        /// <summary>
        /// Every file under <paramref name="rootDirectory"/> whose extension is one of
        /// <paramref name="extensions"/>, sorted, or an empty list when the root cannot be walked.
        /// </summary>
        /// <param name="rootDirectory">The directory to walk, recursively.</param>
        /// <param name="extensions">The extensions to accept, leading dot included; defaults to <see cref="AuthoredExtensions"/>.</param>
        /// <returns>The matching paths, using forward slashes so they read as asset paths.</returns>
        /// <remarks>
        /// Everything under the root is enumerated and the extension tested here, rather than one
        /// glob per extension. Windows matches a search pattern against a file's 8.3 short name as
        /// well as its long one, so <c>*.unity</c> hands back a <c>.unityproj</c> and a check then
        /// reports findings about a file it cannot parse. There is no pattern to be wrong about.
        /// </remarks>
        public static IReadOnlyList<string> EnumerateAuthoredAssets(
            string rootDirectory,
            params string[] extensions
        )
        {
            return EnumerateAuthoredAssets(rootDirectory, (IReadOnlyList<string>)extensions);
        }

        /// <summary>Enumerates authored files matching a read-only list of extensions.</summary>
        /// <param name="rootDirectory">The directory to walk, recursively.</param>
        /// <param name="extensions">The extensions to accept, leading dot included. A null or empty list uses <see cref="AuthoredExtensions"/>.</param>
        /// <returns>Matching paths in ordinal order, with forward slashes.</returns>
        public static IReadOnlyList<string> EnumerateAuthoredAssets(
            string rootDirectory,
            IReadOnlyList<string> extensions
        )
        {
            List<string> matches = new();
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                return matches;
            }

            IReadOnlyList<string> accepted =
                extensions == null || extensions.Count == 0 ? AuthoredExtensions : extensions;

            try
            {
                if (!Directory.Exists(rootDirectory))
                {
                    return matches;
                }

                foreach (
                    string path in Directory.EnumerateFiles(
                        rootDirectory,
                        "*",
                        SearchOption.AllDirectories
                    )
                )
                {
                    if (HasAcceptedExtension(path, accepted))
                    {
                        matches.Add(path.SanitizePath());
                    }
                }
            }
            catch (Exception)
            {
                return matches;
            }

            matches.Sort(StringComparer.Ordinal);
            return matches;
        }

        /// <summary>Lists every authored asset under a directory, or fails without a partial list.</summary>
        /// <param name="rootDirectory">The directory to walk, recursively.</param>
        /// <param name="assets">Receives the matching paths, or an empty list on failure.</param>
        /// <param name="error">Receives the path that failed and the reason, or null on success.</param>
        /// <returns>Whether the scan read every directory under the root.</returns>
        public static bool TryEnumerateAuthoredAssets(
            string rootDirectory,
            out IReadOnlyList<string> assets,
            out string error
        )
        {
            return TryEnumerateAuthoredAssets(
                rootDirectory,
                AuthoredExtensions,
                out assets,
                out error
            );
        }

        /// <summary>Lists every file with an accepted extension, or fails without a partial list.</summary>
        /// <param name="rootDirectory">The directory to walk, recursively.</param>
        /// <param name="extensions">The extensions to accept, leading dot included. A null or empty list uses <see cref="AuthoredExtensions"/>.</param>
        /// <param name="assets">Receives matching paths in ordinal order with forward slashes, or an empty list on failure.</param>
        /// <param name="error">Receives the path that failed and the reason, or null on success.</param>
        /// <returns>Whether the scan read every directory under the root.</returns>
        /// <remarks>
        /// A missing root, a directory that denies access and an error during the walk are failures.
        /// An empty tree is a success. <see cref="EnumerateAuthoredAssets(string, IReadOnlyList{string})"/>
        /// returns what it found in each of those cases.
        /// </remarks>
        public static bool TryEnumerateAuthoredAssets(
            string rootDirectory,
            IReadOnlyList<string> extensions,
            out IReadOnlyList<string> assets,
            out string error
        )
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                assets = Array.Empty<string>();
                error = "The directory to scan is blank.";
                return false;
            }

            string current = rootDirectory;
            try
            {
                if (!Directory.Exists(rootDirectory))
                {
                    assets = Array.Empty<string>();
                    error =
                        $"'{rootDirectory.SanitizePath()}' is not a directory that can be read.";
                    return false;
                }

                IReadOnlyList<string> accepted =
                    extensions == null || extensions.Count == 0 ? AuthoredExtensions : extensions;
                List<string> matches = new();
                Stack<string> pending = new();
                pending.Push(rootDirectory);
                /*
                    One directory at a time, because SearchOption.AllDirectories skips a nested
                    directory that disappears during the walk and does not say which one failed.
                */
                while (pending.TryPop(out string directory))
                {
                    current = directory;
                    foreach (string child in Directory.EnumerateDirectories(directory))
                    {
                        pending.Push(child);
                    }

                    foreach (string path in Directory.EnumerateFiles(directory))
                    {
                        if (HasAcceptedExtension(path, accepted))
                        {
                            matches.Add(path.SanitizePath());
                        }
                    }
                }

                matches.Sort(StringComparer.Ordinal);
                assets = matches;
                error = null;
                return true;
            }
            catch (Exception exception)
            {
                assets = Array.Empty<string>();
                error = $"Could not read '{current.SanitizePath()}': {exception.Message}";
                return false;
            }
        }

        /// <summary>
        /// Reads <paramref name="filePath"/> and parses the documents Unity wrote into it.
        /// </summary>
        /// <remarks>
        /// A filesystem path, not a Unity asset path: an asset path is project-relative, so passing
        /// one here would depend on the process working directory. Resolve it with
        /// <c>AuthoredAssetPaths.ToFileSystemPath</c> and keep the asset path for the report.
        /// </remarks>
        /// <param name="filePath">The file to read, as a path the filesystem can resolve.</param>
        /// <param name="lines">Receives the file's lines, so a caller can quote the offending one.</param>
        /// <param name="documents">Receives the parsed documents.</param>
        /// <returns><c>false</c> when the file could not be read or holds no Unity document.</returns>
        public static bool TryReadDocuments(
            string filePath,
            out IReadOnlyList<string> lines,
            out IReadOnlyList<AuthoredAssetDocument> documents
        )
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                lines = Array.Empty<string>();
                documents = Array.Empty<AuthoredAssetDocument>();
                return false;
            }

            string[] read;
            try
            {
                read = File.ReadAllLines(filePath);
            }
            catch (Exception)
            {
                lines = Array.Empty<string>();
                documents = Array.Empty<AuthoredAssetDocument>();
                return false;
            }

            IReadOnlyList<AuthoredAssetDocument> parsed = ReadDocuments(read);
            lines = read;
            documents = parsed;
            return 0 < parsed.Count;
        }

        /// <summary>
        /// Parses <paramref name="lines"/> into the <c>--- !u!</c> documents they declare.
        /// </summary>
        /// <param name="lines">The file's lines, in order.</param>
        /// <returns>One entry per document, in the order Unity wrote them.</returns>
        /// <remarks>
        /// A list rather than a map keyed by anchor: two documents in one file sharing an anchor is
        /// corruption, and a map would silently drop the evidence of it.
        /// </remarks>
        public static IReadOnlyList<AuthoredAssetDocument> ReadDocuments(
            IReadOnlyList<string> lines
        )
        {
            List<AuthoredAssetDocument> documents = new();
            if (lines == null)
            {
                return documents;
            }

            int index = 0;
            while (index < lines.Count)
            {
                if (!IsDocumentHeader(lines[index]))
                {
                    ++index;
                    continue;
                }

                int bodyStart = index + 1;
                int bodyEnd = bodyStart;
                while (bodyEnd < lines.Count && !IsDocumentHeader(lines[bodyEnd]))
                {
                    ++bodyEnd;
                }

                documents.Add(ReadDocument(lines, index, bodyEnd));
                index = bodyEnd;
            }

            return documents;
        }

        /// <summary>
        /// Splits an inline object reference such as <c>{fileID: 11500000, guid: ..., type: 3}</c>.
        /// </summary>
        /// <param name="value">The inline value to parse.</param>
        /// <param name="fileId">Receives the <c>fileID</c>, or zero on failure.</param>
        /// <param name="guid">Receives the <c>guid</c>, or <c>null</c> when it declared none.</param>
        /// <returns><c>false</c> unless the mapping declares a valid fileID without repeated fileID or GUID keys.</returns>
        public static bool TryParseObjectReference(string value, out long fileId, out string guid)
        {
            if (
                TryParseObjectReference(value, out fileId, out guid, out bool hasFileId)
                && hasFileId
            )
            {
                return true;
            }

            fileId = 0;
            guid = null;
            return false;
        }

        /// <summary>Resolves an inline object reference, including references within one asset.</summary>
        /// <param name="value">The inline value to parse.</param>
        /// <param name="owningAssetGuid">The GUID of the file that contains the reference.</param>
        /// <param name="fileId">Receives the referenced local file id.</param>
        /// <param name="guid">Receives the referenced asset GUID.</param>
        /// <returns><c>false</c> when the value is invalid or a local reference has no owning GUID.</returns>
        public static bool TryResolveObjectReference(
            string value,
            string owningAssetGuid,
            out long fileId,
            out string guid
        )
        {
            if (
                !TryParseObjectReference(value, out fileId, out guid, out bool hasFileId)
                || !hasFileId
            )
            {
                fileId = 0;
                guid = null;
                return false;
            }

            if (fileId == 0 || !string.IsNullOrWhiteSpace(guid))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(owningAssetGuid))
            {
                fileId = 0;
                guid = null;
                return false;
            }

            guid = owningAssetGuid;
            return true;
        }

        /// <summary>
        /// Whether <paramref name="value"/> is the object reference Unity writes for an empty slot.
        /// </summary>
        /// <param name="value">The inline value to judge.</param>
        /// <returns><c>true</c> when the value names no object.</returns>
        public static bool IsNullObjectReference(string value)
        {
            if (!TryParseObjectReference(value, out long fileId, out string guid))
            {
                return false;
            }

            return fileId == 0 && (string.IsNullOrWhiteSpace(guid) || IsZeroGuid(guid));
        }

        /// <summary>Whether <paramref name="value"/> is the empty inline sequence.</summary>
        /// <param name="value">The inline value to judge.</param>
        /// <returns><c>true</c> when the value is <c>[]</c>.</returns>
        public static bool IsEmptySequence(string value)
        {
            return string.Equals(value?.Trim(), EmptySequence, StringComparison.Ordinal);
        }

        /// <summary>
        /// The block sequence elements <paramref name="entry"/>'s value is written as.
        /// </summary>
        /// <param name="lines">The file's lines, in order.</param>
        /// <param name="entry">The key whose value is a block sequence.</param>
        /// <returns>One entry per element, in the order Unity wrote them.</returns>
        /// <remarks>
        /// Read from the lines rather than from <see cref="AuthoredAssetDocument.Entries"/>, because
        /// a sequence element that is a bare scalar or an inline mapping -- <c>- {fileID: 0}</c>,
        /// which is every element of an array of references -- declares no key and so is no entry.
        /// A check that looked for entries alone would find nothing and report clean.
        /// </remarks>
        public static IEnumerable<AuthoredSequenceElement> EnumerateSequenceElements(
            IReadOnlyList<string> lines,
            AuthoredAssetEntry entry
        )
        {
            if (!CanReadBlock(lines, entry))
            {
                yield break;
            }

            int end = Math.Min(entry.EndLineNumber - 1, lines.Count);
            for (int line = entry.LineNumber; line < end; ++line)
            {
                string text = lines[line];
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }
                int indent = LeadingSpaces(text);
                if (indent != entry.Indent || text.Length <= indent || text[indent] != '-')
                {
                    continue;
                }
                int valueStart = indent + 1;
                if (valueStart < text.Length && text[valueStart] != ' ')
                {
                    continue;
                }
                yield return new AuthoredSequenceElement(
                    line + 1,
                    text.Substring(valueStart).Trim()
                );
            }
        }

        /// <summary>Copies direct block-sequence elements into an independent list.</summary>
        /// <param name="lines">The same source lines used to parse the entry.</param>
        /// <param name="entry">The sequence field, with a one-based source span.</param>
        /// <returns>The direct elements in source order, or an empty list for an invalid span or inline value.</returns>
        public static IReadOnlyList<AuthoredSequenceElement> ReadBlockItems(
            IReadOnlyList<string> lines,
            AuthoredAssetEntry entry
        )
        {
            List<AuthoredSequenceElement> items = new();
            foreach (AuthoredSequenceElement element in EnumerateSequenceElements(lines, entry))
            {
                items.Add(element);
            }
            return items;
        }

        /// <summary>Reads a named direct block sequence of a document.</summary>
        /// <param name="lines">The same source lines used to parse the document.</param>
        /// <param name="document">The document that owns the sequence.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <returns>The direct elements in source order, or an empty list when the field is absent or ambiguous.</returns>
        public static IReadOnlyList<AuthoredSequenceElement> ReadBlockItems(
            IReadOnlyList<string> lines,
            AuthoredAssetDocument document,
            string field
        )
        {
            return TryGetOnlyDirectEntry(document, field, out AuthoredAssetEntry entry)
                ? ReadBlockItems(lines, entry)
                : Array.Empty<AuthoredSequenceElement>();
        }

        /// <summary>Reads the first named direct block sequence matching any candidate, in candidate order.</summary>
        /// <param name="lines">The same source lines used to parse the document.</param>
        /// <param name="document">The document that owns the sequence.</param>
        /// <param name="candidateNames">Serialized keys to try, each with an optional trailing colon.</param>
        /// <returns>The direct elements in source order, or an empty list when no candidate resolves uniquely.</returns>
        public static IReadOnlyList<AuthoredSequenceElement> ReadBlockItemsFromNames(
            IReadOnlyList<string> lines,
            AuthoredAssetDocument document,
            IEnumerable<string> candidateNames
        )
        {
            return TryGetOnlyDirectEntryFromNames(
                document,
                candidateNames,
                out AuthoredAssetEntry entry
            )
                ? ReadBlockItems(lines, entry)
                : Array.Empty<AuthoredSequenceElement>();
        }

        /// <summary>Counts block-sequence markers beneath a field, including nested markers by default.</summary>
        /// <param name="lines">The same source lines used to parse the entry.</param>
        /// <param name="entry">The field whose source span to count.</param>
        /// <param name="includeNested">Whether to include deeper sequences as well as direct elements.</param>
        /// <returns>The marker count, excluding comments and literal block-scalar contents.</returns>
        public static int CountBlockItems(
            IReadOnlyList<string> lines,
            AuthoredAssetEntry entry,
            bool includeNested = true
        )
        {
            if (!CanReadBlock(lines, entry))
            {
                return 0;
            }
            int end = Math.Min(entry.EndLineNumber - 1, lines.Count);
            int count = 0;
            int scalarIndent = -1;
            for (int index = entry.LineNumber; index < end; ++index)
            {
                string line = lines[index];
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                int indent = LeadingSpaces(line);
                if (line[indent] == '#')
                {
                    continue;
                }
                if (0 <= scalarIndent && scalarIndent < indent)
                {
                    continue;
                }
                scalarIndent = -1;
                ReadOnlySpan<char> lineSpan = line.AsSpan();
                bool marker =
                    lineSpan[indent] == '-'
                    && (lineSpan.Length == indent + 1 || lineSpan[indent + 1] == ' ');
                int contentColumn = indent;
                if (marker)
                {
                    if (entry.Indent == indent || (includeNested && entry.Indent < indent))
                    {
                        ++count;
                    }
                    contentColumn = Math.Min(indent + ColumnStep, lineSpan.Length);
                }
                if (
                    TryFindMultilineScalar(
                        lineSpan.Slice(contentColumn).Trim(),
                        contentColumn,
                        marker,
                        out int parentIndent
                    )
                )
                {
                    scalarIndent = parentIndent;
                }
            }
            return count;
        }

        /// <summary>Counts block-sequence markers beneath a named direct field of a document.</summary>
        /// <param name="lines">The same source lines used to parse the document.</param>
        /// <param name="document">The document that owns the field.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <param name="includeNested">Whether to include deeper sequences as well as direct elements.</param>
        /// <returns>The marker count, or zero when the field is absent or ambiguous.</returns>
        public static int CountBlockItems(
            IReadOnlyList<string> lines,
            AuthoredAssetDocument document,
            string field,
            bool includeNested = true
        )
        {
            return TryGetOnlyDirectEntry(document, field, out AuthoredAssetEntry entry)
                ? CountBlockItems(lines, entry, includeNested)
                : 0;
        }

        /// <summary>Counts block-sequence markers beneath the first direct field matching any candidate.</summary>
        /// <param name="lines">The same source lines used to parse the document.</param>
        /// <param name="document">The document that owns the field.</param>
        /// <param name="candidateNames">Serialized keys to try, each with an optional trailing colon.</param>
        /// <param name="includeNested">Whether to include deeper sequences as well as direct elements.</param>
        /// <returns>The marker count, or zero when no candidate resolves uniquely.</returns>
        public static int CountBlockItemsFromNames(
            IReadOnlyList<string> lines,
            AuthoredAssetDocument document,
            IEnumerable<string> candidateNames,
            bool includeNested = true
        )
        {
            return TryGetOnlyDirectEntryFromNames(
                document,
                candidateNames,
                out AuthoredAssetEntry entry
            )
                ? CountBlockItems(lines, entry, includeNested)
                : 0;
        }

        /// <summary>Reads a named direct sequence beneath an owned mapping or each of its sequence elements.</summary>
        /// <param name="lines">The same source lines used to parse the document.</param>
        /// <param name="document">The document that owns the outer sequence.</param>
        /// <param name="sequence">The outer sequence field from that document.</param>
        /// <param name="field">The exact nested field name, with an optional trailing colon.</param>
        /// <returns>The nested elements in source order, or an empty list for an unknown parent or ambiguous nested field.</returns>
        public static IReadOnlyList<AuthoredSequenceElement> NestedBlockItems(
            IReadOnlyList<string> lines,
            AuthoredAssetDocument document,
            AuthoredAssetEntry sequence,
            string field
        )
        {
            if (document == null || string.IsNullOrWhiteSpace(field))
            {
                return Array.Empty<AuthoredSequenceElement>();
            }
            bool owned = false;
            foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
            {
                if (entry.Equals(sequence))
                {
                    sequence = entry;
                    owned = true;
                    break;
                }
            }
            if (!owned)
            {
                return Array.Empty<AuthoredSequenceElement>();
            }
            if (TryDescend(document, sequence, field, out AuthoredAssetEntry nested))
            {
                return ReadBlockItems(lines, nested);
            }
            IReadOnlyList<AuthoredSequenceElement> outer = ReadBlockItems(lines, sequence);
            int outerCount = outer.Count;
            if (outerCount == 0)
            {
                return Array.Empty<AuthoredSequenceElement>();
            }
            AuthoredAssetEntry[] selected = new AuthoredAssetEntry[outerCount];
            foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
            {
                if (
                    entry.LineNumber < outer[0].LineNumber
                    || sequence.EndLineNumber <= entry.LineNumber
                    || entry.Indent != sequence.Indent + ColumnStep
                    || entry.SequenceDepth != sequence.SequenceDepth + 1
                    || !MatchesFieldName(entry.Key, field)
                )
                {
                    continue;
                }
                int lower = 0;
                int upper = outerCount;
                while (lower < upper)
                {
                    int middle = lower + (upper - lower) / 2;
                    if (outer[middle].LineNumber <= entry.LineNumber)
                    {
                        lower = middle + 1;
                    }
                    else
                    {
                        upper = middle;
                    }
                }
                int position = lower - 1;
                if (0 < selected[position].LineNumber)
                {
                    return Array.Empty<AuthoredSequenceElement>();
                }
                selected[position] = entry;
            }
            List<AuthoredSequenceElement> result = new();
            foreach (AuthoredAssetEntry entry in selected)
            {
                foreach (AuthoredSequenceElement item in EnumerateSequenceElements(lines, entry))
                {
                    result.Add(item);
                }
            }
            return result;
        }

        /// <summary>Counts the leading spaces of a source line, returning zero for null.</summary>
        public static int IndentOf(string line)
        {
            return line == null ? 0 : LeadingSpaces(line);
        }

        /// <summary>Returns the zero-based content column after an optional sequence marker.</summary>
        /// <remarks>A bare marker uses the next mapping column; null returns zero.</remarks>
        public static int KeyColumnOf(string line)
        {
            if (line == null)
            {
                return 0;
            }
            int indent = LeadingSpaces(line);
            if (
                indent < line.Length
                && line[indent] == '-'
                && (line.Length == indent + 1 || line[indent + 1] == ' ')
            )
            {
                return indent + ColumnStep;
            }
            return indent;
        }

        /// <summary>Returns a trimmed source entry, removing an optional leading sequence marker.</summary>
        /// <remarks>The returned text retains mapping values and quotes; a bare marker returns an empty string.</remarks>
        public static string KeyOf(string line)
        {
            if (line == null)
            {
                return string.Empty;
            }
            ReadOnlySpan<char> content = KeyOf(line.AsSpan());
            if (content.IsEmpty)
            {
                return string.Empty;
            }
            return content.Length == line.Length ? line : content.ToString();
        }

        /// <summary>Reads the first direct field of a Unity document, without matching nested names.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <param name="value">The inline value, or an empty string when absent.</param>
        /// <returns>Whether the document declares the direct field.</returns>
        public static bool TryGetField(
            AuthoredAssetDocument document,
            string field,
            out string value
        )
        {
            if (document != null && !string.IsNullOrWhiteSpace(field))
            {
                foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
                {
                    if (
                        entry.SequenceDepth == 0
                        && entry.Indent == ColumnStep
                        && MatchesFieldName(entry.Key, field)
                    )
                    {
                        value = entry.InlineValue;
                        return true;
                    }
                }
            }
            value = string.Empty;
            return false;
        }

        /// <summary>Reads a field only when exactly one entry at any depth declares its name.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <param name="value">The unique inline value, or an empty string on absence or ambiguity.</param>
        /// <returns>Whether exactly one entry matches.</returns>
        public static bool TryGetOnlyField(
            AuthoredAssetDocument document,
            string field,
            out string value
        )
        {
            bool found = false;
            string unique = string.Empty;
            if (document != null && !string.IsNullOrWhiteSpace(field))
            {
                foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
                {
                    if (!MatchesFieldName(entry.Key, field))
                    {
                        continue;
                    }
                    if (found)
                    {
                        value = string.Empty;
                        return false;
                    }
                    unique = entry.InlineValue;
                    found = true;
                }
            }
            value = unique;
            return found;
        }

        /// <summary>Finds a uniquely named direct entry in a Unity YAML document.</summary>
        /// <remarks>Nested entries are ignored. Duplicate direct entries return false.</remarks>
        /// <param name="document">The document to inspect.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <param name="entry">The matching entry, or the default entry when the lookup fails.</param>
        /// <returns>Whether exactly one direct entry matches.</returns>
        public static bool TryGetOnlyDirectEntry(
            AuthoredAssetDocument document,
            string field,
            out AuthoredAssetEntry entry
        )
        {
            if (document == null || string.IsNullOrWhiteSpace(field))
            {
                entry = default;
                return false;
            }

            bool found = false;
            AuthoredAssetEntry selected = default;
            IReadOnlyList<AuthoredAssetEntry> entries = document.Entries;
            int count = entries.Count;
            // The parser supplies a list; native measurements favor cached indexing for entries.
            for (int index = 0; index < count; ++index)
            {
                AuthoredAssetEntry candidate = entries[index];
                if (
                    candidate.SequenceDepth != 0
                    || candidate.Indent != ColumnStep
                    || !MatchesFieldName(candidate.Key, field)
                )
                {
                    continue;
                }
                if (found)
                {
                    entry = default;
                    return false;
                }
                selected = candidate;
                found = true;
            }
            entry = selected;
            return found;
        }

        /// <summary>Finds the first uniquely named direct entry matching any candidate, in candidate order.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="candidateNames">Serialized keys to try, each with an optional trailing colon.</param>
        /// <param name="entry">The first matching entry, or the default entry when no candidate resolves uniquely.</param>
        /// <returns>Whether any candidate names exactly one direct entry.</returns>
        public static bool TryGetOnlyDirectEntryFromNames(
            AuthoredAssetDocument document,
            IEnumerable<string> candidateNames,
            out AuthoredAssetEntry entry
        )
        {
            if (candidateNames != null)
            {
                foreach (string candidate in candidateNames)
                {
                    if (TryGetOnlyDirectEntry(document, candidate, out entry))
                    {
                        return true;
                    }
                }
            }
            entry = default;
            return false;
        }

        /// <summary>Reads the first direct field whose name matches any candidate, in candidate order.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="candidateNames">Serialized keys to try, each with an optional trailing colon.</param>
        /// <param name="value">The first matching inline value, or an empty string when none match.</param>
        /// <returns>Whether any candidate names a direct field.</returns>
        public static bool TryGetFieldFromNames(
            AuthoredAssetDocument document,
            IEnumerable<string> candidateNames,
            out string value
        )
        {
            if (candidateNames != null)
            {
                foreach (string candidate in candidateNames)
                {
                    if (TryGetField(document, candidate, out value))
                    {
                        return true;
                    }
                }
            }
            value = string.Empty;
            return false;
        }

        /// <summary>Reads a direct field's inline value, or an empty string when it is absent.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <returns>The first matching direct field's inline value.</returns>
        public static string Field(AuthoredAssetDocument document, string field)
        {
            return TryGetField(document, field, out string value) ? value : string.Empty;
        }

        /// <summary>Reads the first direct field whose name matches any candidate, in candidate order.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="candidateNames">Serialized keys to try, each with an optional trailing colon.</param>
        /// <returns>The first matching inline value, or an empty string when none match.</returns>
        public static string FieldFromNames(
            AuthoredAssetDocument document,
            IEnumerable<string> candidateNames
        )
        {
            return TryGetFieldFromNames(document, candidateNames, out string value)
                ? value
                : string.Empty;
        }

        /// <summary>Tests a MonoBehaviour's direct script GUID for an exact, case-insensitive match.</summary>
        /// <remarks>Empty GUIDs, null references and duplicate direct script fields never match.</remarks>
        public static bool IsScriptedBy(AuthoredAssetDocument document, string scriptGuid)
        {
            if (
                document == null
                || document.UnityTypeId != MonoBehaviourTypeId
                || string.IsNullOrWhiteSpace(scriptGuid)
                || !TryGetOnlyDirectField(document, ScriptField, out string reference)
                || !TryParseObjectReference(reference, out long fileId, out string guid)
                || fileId == 0
                || string.IsNullOrWhiteSpace(guid)
            )
            {
                return false;
            }
            return string.Equals(guid, scriptGuid, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Finds the script GUID Unity writes for a type, when a MonoScript defines it.</summary>
        /// <param name="type">The type to resolve.</param>
        /// <param name="guid">Receives the GUID, or null when no script defines the type.</param>
        /// <returns>Whether a script asset binds the type.</returns>
        /// <remarks>Forwards to <see cref="MonoScriptIndex.TryGetScriptGuid"/>. A lookup that cannot run on the calling thread reports no match instead of throwing. A caller that requires the GUID should fail its own assertion; this API never throws.</remarks>
        public static bool TryGetScriptGuid(Type type, out string guid)
        {
            try
            {
                return MonoScriptIndex.TryGetScriptGuid(type, out guid);
            }
            catch (Exception)
            {
                guid = null;
                return false;
            }
        }

        /// <summary>Finds the script GUID Unity writes for a type, or an empty string when none exists.</summary>
        /// <param name="type">The type to resolve.</param>
        /// <returns>The GUID, or an empty string when no script defines the type.</returns>
        public static string ScriptGuidOf(Type type)
        {
            return TryGetScriptGuid(type, out string guid) ? guid : string.Empty;
        }

        /// <summary>Finds one direct child of an entry, refusing duplicate child names.</summary>
        /// <param name="document">The document that owns the parent entry.</param>
        /// <param name="parent">The parent entry from the same document.</param>
        /// <param name="field">The exact child key, with an optional trailing colon.</param>
        /// <param name="child">The unique direct child, or default on failure.</param>
        /// <returns>Whether exactly one matching direct child exists.</returns>
        public static bool TryDescend(
            AuthoredAssetDocument document,
            AuthoredAssetEntry parent,
            string field,
            out AuthoredAssetEntry child
        )
        {
            if (document == null || string.IsNullOrWhiteSpace(field))
            {
                child = default;
                return false;
            }
            bool ownsParent = false;
            foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
            {
                if (entry.Equals(parent))
                {
                    parent = entry;
                    ownsParent = true;
                    break;
                }
            }
            if (!ownsParent)
            {
                child = default;
                return false;
            }
            bool found = false;
            AuthoredAssetEntry selected = default;
            foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
            {
                if (!IsDirectChild(entry, parent) || !MatchesFieldName(entry.Key, field))
                {
                    continue;
                }
                if (found)
                {
                    child = default;
                    return false;
                }
                selected = entry;
                found = true;
            }
            child = found ? selected : default;
            return found;
        }

        /// <summary>Returns a serialized name and its legacy form without a leading underscore.</summary>
        /// <param name="field">The serialized key to expand.</param>
        /// <returns>The exact name first, then its legacy form when different.</returns>
        /// <remarks>Field reads remain exact; callers choose whether to accept a legacy spelling.</remarks>
        public static IEnumerable<string> SerializedNames(string field)
        {
            if (string.IsNullOrWhiteSpace(field))
            {
                yield break;
            }
            yield return field;
            if (1 < field.Length && field[0] == '_')
            {
                yield return field.Substring(1);
            }
        }

        /// <summary>Joins a direct field's value and direct child values, excluding serializedVersion.</summary>
        /// <param name="document">The document to inspect.</param>
        /// <param name="field">The exact serialized key, with an optional trailing colon.</param>
        /// <returns>Space-separated values, or an empty string when the direct field is absent.</returns>
        /// <remarks>Nested descendants and block-scalar text are not flattened.</remarks>
        public static string ValueWithDirectChildren(AuthoredAssetDocument document, string field)
        {
            if (document == null || string.IsNullOrWhiteSpace(field))
            {
                return string.Empty;
            }
            AuthoredAssetEntry parent = default;
            bool found = false;
            foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
            {
                if (
                    entry.SequenceDepth == 0
                    && entry.Indent == ColumnStep
                    && MatchesFieldName(entry.Key, field)
                )
                {
                    parent = entry;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                return string.Empty;
            }
            return JoinDirectChildValues(document.Entries, parent);
        }

        internal static ReadOnlySpan<char> KeyOf(ReadOnlySpan<char> line)
        {
            ReadOnlySpan<char> content = line.Trim();
            if (content.Length == 1 && content[0] == '-')
            {
                return ReadOnlySpan<char>.Empty;
            }
            return ColumnStep <= content.Length && content[0] == '-' && content[1] == ' '
                ? content.Slice(ColumnStep).Trim()
                : content;
        }

        internal static bool TryGetOnlyDirectField(
            AuthoredAssetDocument document,
            string field,
            out string value
        )
        {
            if (TryGetOnlyDirectEntry(document, field, out AuthoredAssetEntry entry))
            {
                value = entry.InlineValue;
                return true;
            }
            value = string.Empty;
            return false;
        }

        internal static bool TrySplitEntry(string content, out string key, out string inlineValue)
        {
            if (content == null)
            {
                key = null;
                inlineValue = string.Empty;
                return false;
            }

            if (
                !TrySplitEntry(
                    content.AsSpan(),
                    out ReadOnlySpan<char> keySpan,
                    out ReadOnlySpan<char> inlineValueSpan
                )
            )
            {
                key = null;
                inlineValue = string.Empty;
                return false;
            }

            key = keySpan.ToString();
            inlineValue = inlineValueSpan.ToString();
            return true;
        }

        internal static bool TrySplitEntry(
            ReadOnlySpan<char> content,
            out ReadOnlySpan<char> key,
            out ReadOnlySpan<char> inlineValue
        )
        {
            if (content.IsEmpty)
            {
                key = ReadOnlySpan<char>.Empty;
                inlineValue = ReadOnlySpan<char>.Empty;
                return false;
            }

            int contentLength = content.Length;
            char quote = content[0];
            if (quote == '\'' || quote == '"')
            {
                int closingQuote = 1;
                while (closingQuote < contentLength && IsKeyCharacter(content[closingQuote]))
                {
                    ++closingQuote;
                }

                if (
                    closingQuote <= 1
                    || contentLength <= closingQuote + 1
                    || content[closingQuote] != quote
                    || content[closingQuote + 1] != ':'
                    || (closingQuote + 2 < contentLength && content[closingQuote + 2] != ' ')
                )
                {
                    key = ReadOnlySpan<char>.Empty;
                    inlineValue = ReadOnlySpan<char>.Empty;
                    return false;
                }

                key = content.Slice(1, closingQuote - 1);
                inlineValue = content.Slice(closingQuote + 2).Trim();
                return true;
            }

            if (content[0] == ' ' || StartsSequenceItem(content))
            {
                key = ReadOnlySpan<char>.Empty;
                inlineValue = ReadOnlySpan<char>.Empty;
                return false;
            }

            int separator = -1;
            for (int index = 0; index < contentLength; ++index)
            {
                char character = content[index];
                if (character == ':')
                {
                    bool terminated = contentLength <= index + 1 || content[index + 1] == ' ';
                    if (terminated)
                    {
                        separator = index;
                    }

                    break;
                }

                if (character != ' ' && !IsKeyCharacter(character))
                {
                    key = ReadOnlySpan<char>.Empty;
                    inlineValue = ReadOnlySpan<char>.Empty;
                    return false;
                }
            }

            if (separator <= 0 || content[separator - 1] == ' ')
            {
                key = ReadOnlySpan<char>.Empty;
                inlineValue = ReadOnlySpan<char>.Empty;
                return false;
            }

            key = content.Slice(0, separator);
            inlineValue = content.Slice(separator + 1).Trim();
            return true;
        }

        /// <summary>Whether <paramref name="path"/> sits under one of <paramref name="prefixes"/>.</summary>
        /// <param name="path">The asset path to test.</param>
        /// <param name="prefixes">The prefixes to accept.</param>
        /// <returns><c>true</c> when a non-blank path matches a non-blank prefix.</returns>
        /// <remarks>
        /// Shared so two checks cannot drift into two contracts. They had: one returned false for a
        /// null path and the other threw, which is what exposing them for test found.
        /// </remarks>
        internal static bool IsUnderAnyPrefix(string path, IReadOnlyList<string> prefixes)
        {
            if (string.IsNullOrWhiteSpace(path) || prefixes == null)
            {
                return false;
            }

            string normalized = path.SanitizePath();
            for (int index = 0; index < prefixes.Count; ++index)
            {
                string prefix = prefixes[index];
                if (
                    !string.IsNullOrWhiteSpace(prefix)
                    && normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return true;
                }
            }

            return false;
        }

        internal static int LeadingSpaces(string line)
        {
            int lineLength = line.Length;
            int index = 0;
            while (index < lineLength && line[index] == ' ')
            {
                ++index;
            }

            return index;
        }

        private static bool HasAcceptedExtension(string path, IReadOnlyList<string> accepted)
        {
            for (int index = 0; index < accepted.Count; ++index)
            {
                string extension = accepted[index];
                if (
                    !string.IsNullOrWhiteSpace(extension)
                    && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                )
                {
                    return true;
                }
            }

            return false;
        }

        private static bool CanReadBlock(IReadOnlyList<string> lines, AuthoredAssetEntry entry)
        {
            if (
                lines == null
                || entry.LineNumber < 1
                || lines.Count < entry.LineNumber
                || entry.EndLineNumber <= entry.LineNumber
                || entry.Indent < 0
            )
            {
                return false;
            }
            string value = entry.InlineValue;
            if (value == null)
            {
                return true;
            }
            foreach (char character in value)
            {
                if (!char.IsWhiteSpace(character))
                {
                    return character == '#';
                }
            }
            return true;
        }

        private static bool IsDirectChild(AuthoredAssetEntry entry, AuthoredAssetEntry parent)
        {
            return entry.SequenceDepth == parent.SequenceDepth
                && entry.Indent == parent.Indent + ColumnStep
                && parent.LineNumber < entry.LineNumber
                && entry.LineNumber < parent.EndLineNumber;
        }

        private static bool MatchesFieldName(string key, string field)
        {
            if (key == null || string.IsNullOrWhiteSpace(field))
            {
                return false;
            }
            int length = field.Length;
            if (field[length - 1] == ':')
            {
                --length;
            }
            return 0 < length
                && key.Length == length
                && string.CompareOrdinal(key, 0, field, 0, length) == 0;
        }

        private static bool TryParseObjectReference(
            string value,
            out long fileId,
            out string guid,
            out bool hasFileId
        )
        {
            if (value == null)
            {
                fileId = 0;
                guid = null;
                hasFileId = false;
                return false;
            }

            if (
                !TryParseObjectReference(
                    value.AsSpan(),
                    out fileId,
                    out ReadOnlySpan<char> guidSpan,
                    out bool hasGuid,
                    out hasFileId
                )
            )
            {
                fileId = 0;
                guid = null;
                hasFileId = false;
                return false;
            }

            guid = hasGuid ? guidSpan.ToString() : null;
            return true;
        }

        private static bool TryParseObjectReference(
            ReadOnlySpan<char> value,
            out long fileId,
            out ReadOnlySpan<char> guid,
            out bool hasGuid,
            out bool hasFileId
        )
        {
            ReadOnlySpan<char> trimmed = value.Trim();
            int trimmedLength = trimmed.Length;
            if (trimmedLength < 2 || trimmed[0] != '{' || trimmed[trimmedLength - 1] != '}')
            {
                fileId = 0;
                guid = ReadOnlySpan<char>.Empty;
                hasGuid = false;
                hasFileId = false;
                return false;
            }

            long readFileId = 0;
            ReadOnlySpan<char> readGuid = ReadOnlySpan<char>.Empty;
            bool readHasGuid = false;
            bool readHasFileId = false;
            bool sawFileId = false;
            bool sawGuid = false;
            int bodyStart = 1;
            int bodyEnd = trimmedLength - 1;
            int partStart = bodyStart;
            while (partStart < bodyEnd)
            {
                int partEnd = partStart;
                while (partEnd < bodyEnd && trimmed[partEnd] != ',')
                {
                    ++partEnd;
                }

                int separator = partStart;
                while (separator < partEnd && trimmed[separator] != ':')
                {
                    ++separator;
                }

                if (separator < partEnd)
                {
                    int keyStart = partStart;
                    while (keyStart < separator && char.IsWhiteSpace(trimmed[keyStart]))
                    {
                        ++keyStart;
                    }

                    int keyEnd = separator;
                    while (keyStart < keyEnd && char.IsWhiteSpace(trimmed[keyEnd - 1]))
                    {
                        --keyEnd;
                    }

                    int entryStart = separator + 1;
                    while (entryStart < partEnd && char.IsWhiteSpace(trimmed[entryStart]))
                    {
                        ++entryStart;
                    }

                    int entryEnd = partEnd;
                    while (entryStart < entryEnd && char.IsWhiteSpace(trimmed[entryEnd - 1]))
                    {
                        --entryEnd;
                    }

                    ReadOnlySpan<char> key = trimmed.Slice(keyStart, keyEnd - keyStart);
                    if (key.SequenceEqual(FileIdKey.AsSpan()))
                    {
                        if (sawFileId)
                        {
                            fileId = 0;
                            guid = ReadOnlySpan<char>.Empty;
                            hasGuid = false;
                            hasFileId = false;
                            return false;
                        }
                        sawFileId = true;
                        ReadOnlySpan<char> entry = trimmed.Slice(entryStart, entryEnd - entryStart);
                        if (
                            long.TryParse(
                                entry,
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out long parsedFileId
                            )
                        )
                        {
                            readFileId = parsedFileId;
                            readHasFileId = true;
                        }
                    }
                    else if (key.SequenceEqual(GuidKey.AsSpan()))
                    {
                        if (sawGuid)
                        {
                            fileId = 0;
                            guid = ReadOnlySpan<char>.Empty;
                            hasGuid = false;
                            hasFileId = false;
                            return false;
                        }
                        sawGuid = true;
                        readGuid = trimmed.Slice(entryStart, entryEnd - entryStart);
                        readHasGuid = true;
                    }
                }

                partStart = partEnd + 1;
            }

            fileId = readFileId;
            guid = readGuid;
            hasGuid = readHasGuid;
            hasFileId = readHasFileId;
            return true;
        }

        private static bool IsZeroGuid(string guid)
        {
            int guidLength = guid.Length;
            for (int index = 0; index < guidLength; ++index)
            {
                if (guid[index] != '0')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsDocumentHeader(string line)
        {
            return line != null && line.StartsWith("---", StringComparison.Ordinal);
        }

        private static AuthoredAssetDocument ReadDocument(
            IReadOnlyList<string> lines,
            int headerIndex,
            int bodyEnd
        )
        {
            string header = lines[headerIndex];
            int unityTypeId = 0;
            long fileId = 0;

            int tagStart = header.IndexOf("!u!", StringComparison.Ordinal);
            if (
                0 <= tagStart
                && int.TryParse(
                    ReadToken(header, tagStart + 3),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int parsedTypeId
                )
            )
            {
                unityTypeId = parsedTypeId;
            }

            int anchorStart = header.IndexOf('&');
            if (
                0 <= anchorStart
                && long.TryParse(
                    ReadToken(header, anchorStart + 1),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out long parsedFileId
                )
            )
            {
                fileId = parsedFileId;
            }

            bool isStripped = 0 <= header.IndexOf(" stripped", StringComparison.Ordinal);

            string rootKey = null;
            List<AuthoredAssetEntry> entries = new();
            int scalarIndent = -1;
            using PooledResource<List<int>> sequenceLease = Buffers<int>.List.Get(
                out List<int> sequenceIndents
            );

            for (int index = headerIndex + 1; index < bodyEnd; ++index)
            {
                string line = lines[index];
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                int indent = LeadingSpaces(line);
                if (0 <= scalarIndent)
                {
                    if (scalarIndent < indent)
                    {
                        continue;
                    }

                    scalarIndent = -1;
                }

                ReadOnlySpan<char> content = line.AsSpan(indent);
                if (0 < content.Length && content[0] == '#')
                {
                    continue;
                }
                bool compactItem = StartsSequenceItem(content);
                bool sequenceItem = compactItem || (content.Length == 1 && content[0] == '-');
                while (0 < sequenceIndents.Count)
                {
                    int sequenceIndex = sequenceIndents.Count - 1;
                    int sequenceIndent = sequenceIndents[sequenceIndex];
                    if (sequenceIndent < indent || (sequenceIndent == indent && sequenceItem))
                    {
                        break;
                    }
                    sequenceIndents.RemoveAt(sequenceIndex);
                }
                int sequenceDepth = sequenceIndents.Count;
                if (
                    sequenceItem
                    && (sequenceDepth == 0 || sequenceIndents[sequenceDepth - 1] < indent)
                )
                {
                    sequenceIndents.Add(indent);
                    ++sequenceDepth;
                }
                if (compactItem)
                {
                    indent += ColumnStep;
                    content = content.Slice(ColumnStep);
                }
                else if (sequenceItem)
                {
                    continue;
                }

                if (TryFindMultilineScalar(content, indent, compactItem, out int parentIndent))
                {
                    scalarIndent = parentIndent;
                }

                if (
                    !TrySplitEntry(
                        content,
                        out ReadOnlySpan<char> key,
                        out ReadOnlySpan<char> inlineValue
                    )
                )
                {
                    continue;
                }

                if (indent <= 0 && rootKey == null)
                {
                    rootKey = key.ToString();
                    continue;
                }

                entries.Add(
                    new AuthoredAssetEntry(
                        key.ToString(),
                        inlineValue.ToString(),
                        indent,
                        index + 1,
                        FindEntryEnd(lines, index, bodyEnd, indent) + 1,
                        sequenceDepth
                    )
                );
            }

            return new AuthoredAssetDocument(
                fileId,
                unityTypeId,
                rootKey,
                isStripped,
                headerIndex + 1,
                bodyEnd + 1,
                entries
            );
        }

        private static int FindEntryEnd(
            IReadOnlyList<string> lines,
            int keyIndex,
            int bodyEnd,
            int indent
        )
        {
            int index = keyIndex + 1;
            while (index < bodyEnd)
            {
                string line = lines[index];
                if (string.IsNullOrWhiteSpace(line))
                {
                    ++index;
                    continue;
                }

                int lineIndent = LeadingSpaces(line);
                if (line[lineIndent] == '#')
                {
                    ++index;
                    continue;
                }
                bool continues =
                    indent < lineIndent
                    || (
                        lineIndent == indent && lineIndent < line.Length && line[lineIndent] == '-'
                    );

                if (!continues)
                {
                    break;
                }

                ++index;
            }

            return index;
        }

        private static bool StartsSequenceItem(ReadOnlySpan<char> content)
        {
            return ColumnStep <= content.Length && content[0] == '-' && content[1] == ' ';
        }

        /// <summary>Finds a scalar whose text continues on the lines below it.</summary>
        /// <param name="content">The line without its indentation or its first sequence marker.</param>
        /// <param name="column">The zero-based column where the content starts.</param>
        /// <param name="sequenceItem">Whether a sequence marker precedes the content.</param>
        /// <param name="parentIndent">Receives the indentation that every line of the text exceeds.</param>
        /// <returns>Whether deeper lines are scalar text rather than keys.</returns>
        /// <remarks>
        /// Reads past a key that <see cref="TrySplitEntry(ReadOnlySpan{char}, out ReadOnlySpan{char}, out ReadOnlySpan{char})"/>
        /// refuses, because the text below that key is still not a key.
        /// </remarks>
        private static bool TryFindMultilineScalar(
            ReadOnlySpan<char> content,
            int column,
            bool sequenceItem,
            out int parentIndent
        )
        {
            if (content.IndexOfAny(ScalarStarts.AsSpan()) < 0)
            {
                parentIndent = column;
                return false;
            }

            while (StartsSequenceItem(content))
            {
                content = content.Slice(ColumnStep);
                column += ColumnStep;
                sequenceItem = true;
            }

            if (sequenceItem && ContinuesOnNextLine(content))
            {
                parentIndent = column - ColumnStep;
                return true;
            }

            int separator = FindValueSeparator(content);
            parentIndent = column;
            return 0 <= separator && ContinuesOnNextLine(content.Slice(separator + 1).Trim());
        }

        private static int FindValueSeparator(ReadOnlySpan<char> content)
        {
            if (content.IsEmpty || !IsQuote(content[0]))
            {
                return content.IndexOf(ValueSeparator.AsSpan());
            }

            int separator = FindClosingQuote(content) + 1;
            return 0 < separator && separator < content.Length && content[separator] == ':'
                ? separator
                : -1;
        }

        private static bool ContinuesOnNextLine(ReadOnlySpan<char> value)
        {
            if (value.IsEmpty)
            {
                return false;
            }

            char first = value[0];
            return first == '|' || first == '>' || (IsQuote(first) && FindClosingQuote(value) < 0);
        }

        private static int FindClosingQuote(ReadOnlySpan<char> value)
        {
            char quote = value[0];
            int length = value.Length;
            for (int index = 1; index < length; ++index)
            {
                char character = value[index];
                if (quote == '"' && character == '\\')
                {
                    ++index;
                    continue;
                }
                if (character != quote)
                {
                    continue;
                }
                if (quote == '"' || length <= index + 1 || value[index + 1] != quote)
                {
                    return index;
                }
                ++index;
            }

            return -1;
        }

        private static bool IsQuote(char character)
        {
            return character == '\'' || character == '"';
        }

        private static bool IsKeyCharacter(char character)
        {
            return character == '_'
                || character == '-'
                || character == '.'
                || character == '$'
                || character == '<'
                || character == '>'
                || char.IsLetterOrDigit(character);
        }

        private static string ReadToken(string line, int start)
        {
            int lineLength = line.Length;
            int end = start;
            while (end < lineLength && !char.IsWhiteSpace(line[end]))
            {
                ++end;
            }

            return line.Substring(start, end - start);
        }
    }
#endif
}
