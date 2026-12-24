// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.Validation
{
    using System.Collections.Generic;
    using System.IO;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Editor.Validation;

    /// <summary>
    /// Pins the reader every authored-asset check begins with, against the text Unity writes.
    /// </summary>
    /// <remarks>
    /// The reader is the single place four checks would otherwise each parse a scene, so a defect
    /// here reports clean four times rather than once.
    /// </remarks>
    [TestFixture]
    public sealed class AuthoredAssetYamlTests
    {
        private static readonly string[] MonoBehaviourAsset =
        {
            "%YAML 1.1",
            "%TAG !u! tag:unity3d.com,2011:",
            "--- !u!114 &11400000",
            "MonoBehaviour:",
            "  m_ObjectHideFlags: 0",
            "  m_Script: {fileID: 11500000, guid: 5a04e8d1c9d3a4f2f8c5e9a7b6d4c3e1, type: 3}",
            "  m_Name: Sample",
            "  _shared: outer",
            "  _keys:",
            "  - alpha",
            "  - beta",
            "  _values: []",
            "  _rows:",
            "  - _name: first",
            "    _clip: {fileID: 0}",
            "  - _name: second",
            "    _clip: {fileID: 21300000, guid: 1111, type: 3}",
            "  _nested:",
            "    _inner: 7",
            "    _shared: inner",
            "  _text: |",
            "    notAKey: still text",
            "  _afterBlock: 1",
        };

        private static readonly string[] SceneAsset =
        {
            "%YAML 1.1",
            "--- !u!1 &519420028",
            "GameObject:",
            "  m_Name: Root",
            "--- !u!114 &519420031",
            "MonoBehaviour:",
            "  m_Script: {fileID: 11500000, guid: aaaa, type: 3}",
            "--- !u!1001 &1234567890 stripped",
            "PrefabInstance:",
            "  m_SourcePrefab: {fileID: 100100000, guid: bbbb, type: 3}",
        };

        [Test]
        public void ADocumentCarriesItsClassAnchorAndScript()
        {
            IReadOnlyList<AuthoredAssetDocument> documents = AuthoredAssetYaml.ReadDocuments(
                MonoBehaviourAsset
            );

            Assert.AreEqual(1, documents.Count);
            AuthoredAssetDocument document = documents[0];
            Assert.AreEqual(AuthoredAssetYaml.MonoBehaviourTypeId, document.UnityTypeId);
            Assert.AreEqual(11400000L, document.FileId);
            Assert.AreEqual("MonoBehaviour", document.RootKey);
            Assert.IsFalse(document.IsStripped);
            Assert.AreEqual("5a04e8d1c9d3a4f2f8c5e9a7b6d4c3e1", document.ScriptGuid);
        }

        [Test]
        public void EveryDocumentInASceneIsReturnedInOrder()
        {
            IReadOnlyList<AuthoredAssetDocument> documents = AuthoredAssetYaml.ReadDocuments(
                SceneAsset
            );

            Assert.AreEqual(3, documents.Count);
            Assert.AreEqual(1, documents[0].UnityTypeId);
            Assert.AreEqual(114, documents[1].UnityTypeId);
            Assert.AreEqual(1001, documents[2].UnityTypeId);
            Assert.IsTrue(documents[2].IsStripped);
        }

        [Test]
        public void ANestedKeyIsReadAtItsOwnDepth()
        {
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(MonoBehaviourAsset)[0];

            Assert.IsTrue(document.TryGetEntry("_nested", out AuthoredAssetEntry nested));
            Assert.AreEqual(2, nested.Indent);
            Assert.IsTrue(document.TryGetEntry("_inner", out AuthoredAssetEntry inner));
            Assert.AreEqual(4, inner.Indent);
            Assert.AreEqual("7", inner.InlineValue);
        }

        [Test]
        public void ASequenceItemsKeysAreReadOneLevelIn()
        {
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(MonoBehaviourAsset)[0];

            List<AuthoredAssetEntry> names = new();
            foreach (AuthoredAssetEntry entry in document.Entries.AsValueEnumerableRequired())
            {
                if (string.Equals(entry.Key, "_name", System.StringComparison.Ordinal))
                {
                    names.Add(entry);
                }
            }

            Assert.AreEqual(2, names.Count);
            Assert.AreEqual(4, names[0].Indent);
            Assert.AreEqual("first", names[0].InlineValue);
            Assert.AreEqual("second", names[1].InlineValue);
        }

        [Test]
        public void ASequenceKeySpansTheItemsBeneathIt()
        {
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(MonoBehaviourAsset)[0];

            Assert.IsTrue(document.TryGetEntry("_keys", out AuthoredAssetEntry keys));
            Assert.IsTrue(keys.HasBlockValue);
            Assert.AreEqual(keys.LineNumber + 3, keys.EndLineNumber);
        }

        [Test]
        public void ABlockScalarsContentIsNotReadAsKeys()
        {
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(MonoBehaviourAsset)[0];

            Assert.IsFalse(document.TryGetEntry("notAKey", out AuthoredAssetEntry _));
            Assert.IsTrue(document.TryGetEntry("_afterBlock", out AuthoredAssetEntry after));
            Assert.AreEqual("1", after.InlineValue);
        }

        [Test]
        public void QuotedKeysAreNormalizedAndMalformedQuotesAreIgnored()
        {
            string[] lines =
            {
                "--- !u!114 &11400000",
                "MonoBehaviour:",
                "  'serializationData': {}",
                "  \"_serializationData\": {}",
                "  'serializationData: {}",
            };

            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(lines)[0];

            Assert.AreEqual(2, document.Entries.Count);
            Assert.AreEqual("serializationData", document.Entries[0].Key);
            Assert.AreEqual(3, document.Entries[0].LineNumber);
            Assert.AreEqual("_serializationData", document.Entries[1].Key);
            Assert.AreEqual(4, document.Entries[1].LineNumber);
        }

        [Test]
        public void TheShallowestEntryWinsWhenANestedTypeReusesAKey()
        {
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(MonoBehaviourAsset)[0];

            Assert.IsTrue(document.TryGetEntry("_shared", out AuthoredAssetEntry shared));
            Assert.AreEqual(2, shared.Indent);
            Assert.AreEqual("outer", shared.InlineValue);
        }

        [TestCase("{fileID: 0}", 0L, null)]
        [TestCase("{fileID: 11500000, guid: abc, type: 3}", 11500000L, "abc")]
        [TestCase("{fileID: -8964, guid: def, type: 2}", -8964L, "def")]
        [TestCase("{fileID: 12, guid: a:b}", 12L, "a:b")]
        [TestCase("{fileID: 12, guid: }", 12L, "")]
        [TestCase("  { fileID : 12 , guid : external , type : 3 }  ", 12L, "external")]
        [TestCase("{fileID: 12, GUID: external, type: 3}", 12L, null)]
        [TestCase("\t{ fileID : 12 , guid :\texternal\t }\r\n", 12L, "external")]
        [TestCase("\u00A0{ fileID : 12 , guid : external }\u2003", 12L, "external")]
        public void AnInlineReferenceSplitsIntoItsFileIdAndGuid(
            string value,
            long expectedFileId,
            string expectedGuid
        )
        {
            Assert.IsTrue(
                AuthoredAssetYaml.TryParseObjectReference(value, out long fileId, out string guid)
            );
            Assert.AreEqual(expectedFileId, fileId);
            Assert.AreEqual(expectedGuid, guid);
        }

        [TestCase("{fileID: 4200000}", "owner", 4200000L, "owner")]
        [TestCase("{fileID: 0}", "owner", 0L, null)]
        [TestCase("{fileID: 11500000, guid: external, type: 3}", "owner", 11500000L, "external")]
        public void AReferenceWithoutAGuidResolvesWithinItsOwningAsset(
            string value,
            string owningAssetGuid,
            long expectedFileId,
            string expectedGuid
        )
        {
            Assert.IsTrue(
                AuthoredAssetYaml.TryResolveObjectReference(
                    value,
                    owningAssetGuid,
                    out long fileId,
                    out string guid
                )
            );
            Assert.AreEqual(expectedFileId, fileId);
            Assert.AreEqual(expectedGuid, guid);
        }

        [TestCase("not a reference", "owner")]
        [TestCase("{fileID: 42}", null)]
        [TestCase("{}", "owner")]
        [TestCase("{foo: bar}", "owner")]
        [TestCase("{fileID: nope}", "owner")]
        public void AnInvalidReferenceCannotResolveToItsOwningAsset(
            string value,
            string owningAssetGuid
        )
        {
            Assert.IsFalse(
                AuthoredAssetYaml.TryResolveObjectReference(
                    value,
                    owningAssetGuid,
                    out long fileId,
                    out string guid
                )
            );
            Assert.AreEqual(0L, fileId);
            Assert.AreEqual(null, guid);
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("7")]
        [TestCase("[]")]
        [TestCase("some text")]
        [TestCase("{}")]
        [TestCase("{r: 0.23, g: 0.23, b: 0.19, a: 1}")]
        [TestCase("{x: 0, y: 0}")]
        [TestCase("{guid: abc}")]
        [TestCase("{fileID: nope}")]
        [TestCase("{FILEID: 12}")]
        public void AValueWithoutAValidObjectReferenceIsRefused(string value)
        {
            Assert.IsFalse(
                AuthoredAssetYaml.TryParseObjectReference(value, out long _, out string _)
            );
        }

        [TestCase("{fileID: 0}", true)]
        [TestCase("{fileID: 0, guid: 00000000000000000000000000000000, type: 2}", true)]
        [TestCase("{fileID: 11500000, guid: abc, type: 3}", false)]
        [TestCase("{fileID: 0, guid: abc, type: 3}", false)]
        [TestCase("[]", false)]
        [TestCase("{}", false)]
        [TestCase("{r: 0.23, g: 0.23, b: 0.19, a: 1}", false)]
        [TestCase("{x: 0, y: 0}", false)]
        [TestCase("{guid: 00000000000000000000000000000000}", false)]
        [TestCase("{fileID: nope}", false)]
        [TestCase(null, false)]
        public void AnEmptySlotIsTheReferenceThatNamesNoObject(string value, bool expected)
        {
            Assert.AreEqual(expected, AuthoredAssetYaml.IsNullObjectReference(value));
        }

        [TestCase("[]", true)]
        [TestCase(" [] ", true)]
        [TestCase("[1]", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void AnEmptySequenceIsRecognizedWhereverItIsWritten(string value, bool expected)
        {
            Assert.AreEqual(expected, AuthoredAssetYaml.IsEmptySequence(value));
        }

        [Test]
        public void AFileWithNoUnityDocumentYieldsNothingRatherThanGuessing()
        {
            Assert.AreEqual(
                0,
                AuthoredAssetYaml.ReadDocuments(new[] { "not: yaml", "at: all" }).Count
            );
            Assert.AreEqual(0, AuthoredAssetYaml.ReadDocuments(null).Count);
        }

        [Test]
        public void TheExtensionIsRecheckedAfterTheGlob()
        {
            string root = Path.Combine(
                Path.GetTempPath(),
                $"authored-asset-yaml-{System.Guid.NewGuid():N}"
            );
            Directory.CreateDirectory(root);
            try
            {
                string nested = Path.Combine(root, "nested");
                Directory.CreateDirectory(nested);
                File.WriteAllText(Path.Combine(root, "Level.unity"), "%YAML 1.1");
                File.WriteAllText(Path.Combine(root, "Level.unityproj"), "%YAML 1.1");
                File.WriteAllText(Path.Combine(root, "Settings.ASSET"), "%YAML 1.1");
                File.WriteAllText(Path.Combine(nested, "Player.prefab"), "%YAML 1.1");
                File.WriteAllText(Path.Combine(nested, "Notes.txt"), "hello");

                IReadOnlyList<string> found = AuthoredAssetYaml.EnumerateAuthoredAssets(root);

                Assert.AreEqual(3, found.Count, string.Join(", ", found));
                Assert.IsTrue(
                    found[0].EndsWith("Level.unity", System.StringComparison.Ordinal),
                    found[0]
                );
                Assert.IsTrue(
                    found[1].EndsWith("Settings.ASSET", System.StringComparison.Ordinal),
                    found[1]
                );
                Assert.IsTrue(
                    found[2].EndsWith("Player.prefab", System.StringComparison.Ordinal),
                    found[2]
                );

                CollectionAssert.AreEqual(
                    new[] { found[0], found[2] },
                    AuthoredAssetYaml.EnumerateAuthoredAssets(
                        root,
                        AuthoredAssetYaml.SceneExtensions
                    )
                );
                CollectionAssert.AreEqual(
                    new[] { found[1] },
                    AuthoredAssetYaml.EnumerateAuthoredAssets(
                        root,
                        AuthoredAssetYaml.AssetExtensions
                    )
                );
                CollectionAssert.AreEqual(
                    found,
                    AuthoredAssetYaml.EnumerateAuthoredAssets(root, AuthoredAssetYaml.AllExtensions)
                );
                CollectionAssert.AreEqual(
                    found,
                    AuthoredAssetYaml.EnumerateAuthoredAssets(
                        root,
                        System.Array.AsReadOnly(System.Array.Empty<string>())
                    )
                );
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void AMissingRootIsAnEmptyListRatherThanAThrow()
        {
            Assert.AreEqual(
                0,
                AuthoredAssetYaml
                    .EnumerateAuthoredAssets(
                        Path.Combine(Path.GetTempPath(), $"absent-{System.Guid.NewGuid():N}")
                    )
                    .Count
            );
            Assert.AreEqual(0, AuthoredAssetYaml.EnumerateAuthoredAssets(null).Count);
        }

        [Test]
        public void AnUnreadableAssetIsRefusedRatherThanReportedEmpty()
        {
            Assert.IsFalse(
                AuthoredAssetYaml.TryReadDocuments(
                    Path.Combine(Path.GetTempPath(), $"absent-{System.Guid.NewGuid():N}.asset"),
                    out IReadOnlyList<string> lines,
                    out IReadOnlyList<AuthoredAssetDocument> documents
                )
            );
            Assert.AreEqual(0, lines.Count);
            Assert.AreEqual(0, documents.Count);
        }

        [TestCase(null, false, null, "")]
        [TestCase("", false, null, "")]
        [TestCase("   ", false, null, "")]
        [TestCase("\t\r\n", false, null, "")]
        [TestCase("\u00A0", false, null, "")]
        [TestCase("key", false, null, "")]
        [TestCase("key : value", false, null, "")]
        [TestCase(" key: value", false, null, "")]
        [TestCase("key:value", false, null, "")]
        [TestCase(": value", false, null, "")]
        [TestCase("key:\tvalue", false, null, "")]
        [TestCase("key:\u2003value\u00A0", false, null, "")]
        [TestCase("key:\u00A0", false, null, "")]
        [TestCase("key:: value", false, null, "")]
        [TestCase("'key':value", false, null, "")]
        [TestCase("'key':\tvalue", false, null, "")]
        [TestCase("'key':\u00A0value", false, null, "")]
        [TestCase("'' : value", false, null, "")]
        [TestCase("'k e y': value", false, null, "")]
        [TestCase("key:", true, "key", "")]
        [TestCase("key:   ", true, "key", "")]
        [TestCase("key: \tvalue\t\r\n", true, "key", "value")]
        [TestCase("key: \u2003value\u00A0", true, "key", "value")]
        [TestCase("'key':", true, "key", "")]
        [TestCase("'key': ", true, "key", "")]
        [TestCase("'key':  \tvalue\r\n", true, "key", "value")]
        [TestCase("\"key\": value", true, "key", "value")]
        [TestCase("$allowed_-.<>: value", true, "$allowed_-.<>", "value")]
        [TestCase("-key: value", true, "-key", "value")]
        [TestCase("near clip plane: 0.3", true, "near clip plane", "0.3")]
        [TestCase("near clip plane:", true, "near clip plane", "")]
        [TestCase("near  clip plane: 0.3", true, "near  clip plane", "0.3")]
        [TestCase("near clip plane : 0.3", false, null, "")]
        [TestCase("near clip plane:0.3", false, null, "")]
        [TestCase("near\tclip plane: 0.3", false, null, "")]
        [TestCase("near clip #plane: 0.3", false, null, "")]
        [TestCase("- key: value", false, null, "")]
        [TestCase("- near clip plane: 0.3", false, null, "")]
        public void EntrySplittingPreservesQuotedKeysAndWhitespacePolicies(
            string content,
            bool expected,
            string expectedKey,
            string expectedInlineValue
        )
        {
            Assert.AreEqual(
                expected,
                AuthoredAssetYaml.TrySplitEntry(content, out string key, out string inlineValue),
                content
            );
            Assert.AreEqual(expectedKey, key, content);
            Assert.AreEqual(expectedInlineValue, inlineValue, content);
        }

        [TestCase("{fileID: 7}", "{fileID: 7}")]
        [TestCase("\u00A0{fileID: 7}\u00A0", "{fileID: 7}")]
        [TestCase("\u2003field: {fileID: 7}\u3000", "{fileID: 7}")]
        [TestCase("field: \u2003{fileID: 7}\u00A0", "{fileID: 7}")]
        [TestCase("field: {fileID: 7}\t# comment\r\n", "{fileID: 7}")]
        [TestCase("  \"field\": {fileID: 7} # c", "{fileID: 7}")]
        [TestCase("field: { fileID : 7 , guid : a:b }\t", "{ fileID : 7 , guid : a:b }")]
        [TestCase("field: {fileID: 7,}", "{fileID: 7,}")]
        [TestCase("field: {,fileID: 7,, guid: external,}", "{,fileID: 7,, guid: external,}")]
        [TestCase("{fileID: 7}#comment", "{fileID: 7}")]
        [TestCase("field: {fileID: 7} \t # {fileID: 8}", "{fileID: 7}")]
        [TestCase("field: {fileID: 7, type: 3, guid: }", "{fileID: 7, type: 3, guid: }")]
        [TestCase("field: {fileID: -12, guid: a:b, type: 3}", "{fileID: -12, guid: a:b, type: 3}")]
        [TestCase("-   field: {fileID: 7}", "{fileID: 7}")]
        [TestCase("- \u00A0field: {fileID: 7}", "{fileID: 7}")]
        [TestCase("  'field': {fileID: 0}\r\n", "{fileID: 0}")]
        public void InlineReferencesReadWhitespaceCommentsAndSequenceMarkers(
            string line,
            string expected
        )
        {
            Assert.IsTrue(AuthoredAssetYaml.TryGetInlineReference(line, out string reference));
            Assert.AreEqual(expected, reference);
        }

        [TestCase("field:\u2003{fileID: 7}")]
        [TestCase("field: '{fileID: 7}'")]
        [TestCase("field: \"{fileID: 7}\" # comment")]
        [TestCase("field: {fileID: 7} ; comment")]
        [TestCase("{fileID: 7}{fileID: 8}")]
        [TestCase("field: {fileID: 7, fileID: 8}")]
        [TestCase("field: {fileID: nope}")]
        [TestCase("field: {guid: external, type: 3}")]
        [TestCase("- ")]
        [TestCase("  -")]
        [TestCase("-\t{fileID: 7}")]
        [TestCase("-  - field: {fileID: 7}")]
        [TestCase("field: {fileID: 7")]
        [TestCase("{fileID: 7")]
        public void InlineReferencesRefuseMalformedPartsAndNonCommentSuffixes(string line)
        {
            Assert.IsFalse(AuthoredAssetYaml.TryGetInlineReference(line, out string reference));
            Assert.IsTrue(reference == null);
        }

        [Test]
        public void BlockScalarIndicatorsScanAcrossFoldedLiteralAndQuotedValues()
        {
            string[] lines =
            {
                "--- !u!114 &7",
                "MonoBehaviour:",
                "  values:",
                "  - |",
                "      - hiddenLiteral",
                "  - > # folded",
                "      - hiddenFolded",
                "  - note: | # comment",
                "      - hiddenMapping",
                "  - 'quoted': >-",
                "      - hiddenQuoted",
                "  - key: '|'",
                "    - nestedVisible",
                "  - key: >",
                "      - hiddenTrailing",
                "  trailing: done",
            };
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(lines)[0];

            Assert.IsTrue(document.TryGetEntry("values", out AuthoredAssetEntry values));
            Assert.AreEqual(7, AuthoredAssetYaml.CountBlockItems(lines, values));
            Assert.AreEqual(
                6,
                AuthoredAssetYaml.CountBlockItems(lines, values, includeNested: false)
            );
        }

        [Test]
        public void FoldedAndLiteralBlocksHideTheirContent()
        {
            string[] lines =
            {
                "--- !u!114 &7",
                "MonoBehaviour:",
                "  _folded: >- # comment",
                "    notAFoldedKey: still text",
                "  _afterFolded: 1",
                "  _literal: |+",
                "    notALiteralKey: still text",
                "  _afterLiteral: 2",
            };
            AuthoredAssetDocument document = AuthoredAssetYaml.ReadDocuments(lines)[0];

            Assert.IsFalse(document.TryGetEntry("notAFoldedKey", out AuthoredAssetEntry _));
            Assert.IsFalse(document.TryGetEntry("notALiteralKey", out AuthoredAssetEntry _));
            Assert.IsTrue(document.TryGetEntry("_afterFolded", out AuthoredAssetEntry afterFolded));
            Assert.AreEqual("1", afterFolded.InlineValue);
            Assert.IsTrue(
                document.TryGetEntry("_afterLiteral", out AuthoredAssetEntry afterLiteral)
            );
            Assert.AreEqual("2", afterLiteral.InlineValue);
        }

        [TestCase(null, "")]
        [TestCase("", "")]
        [TestCase("   ", "")]
        [TestCase("-", "")]
        [TestCase("  -  ", "")]
        [TestCase("-\tkey: value", "-\tkey: value")]
        [TestCase("  -key: value", "-key: value")]
        [TestCase("  - key: value", "key: value")]
        [TestCase("  -   key: value", "key: value")]
        [TestCase("key: value\r\n", "key: value")]
        [TestCase("\u00A0- \u2003key: value\u3000", "key: value")]
        public void KeyOfTrimsWhitespaceAndOneSequenceMarker(string line, string expected)
        {
            Assert.AreEqual(expected, AuthoredAssetYaml.KeyOf(line));
        }
    }
}
